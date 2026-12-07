"""Private, persistent photo-to-TRELLIS queue for the seller registry."""
from hashlib import sha256
from importlib.util import find_spec
from io import BytesIO
import json
import logging
from pathlib import Path
import sqlite3
import tempfile
import threading

from registry_store import Conflict, NotFound
from seller_worker import MODEL, REVISION, MANIFEST_HASH, job_measurements, load, prepare_image_job, sha, verified
from trellis_backend import backend_config, run


MAX_PHOTO = 8 * 1024**2
PHOTO_TYPES = {"image/png", "image/jpeg", "image/webp", "image/avif"}
LABELS = {
    "idle": "아직 이 초안에 접수된 사진이 없습니다.",
    "queued": "사진이 접수되었습니다. GPU 작업을 기다리고 있습니다.",
    "running": "사진으로 3D 모델을 만들고 있습니다.",
    "ready": "모델을 만들었습니다. 사진과 비교해 확인해 주세요.",
}


def configuration():
    backend = backend_config()
    packages = ("PIL", "numpy", "trimesh", "scipy", "fast_simplification")
    if any(find_spec(p) is None for p in packages):
        raise ValueError("등록 서버용 Python에 Pillow, numpy, trimesh, scipy, fast-simplification을 설치해 주세요.")
    return backend


def validate_photo(raw, mime):
    from PIL import Image, UnidentifiedImageError
    Image.init()
    formats = tuple(name for name in ("PNG", "JPEG", "WEBP", "AVIF") if name in Image.OPEN)
    try:
        with Image.open(BytesIO(raw), formats=formats) as image:
            actual = image.get_format_mimetype()
            # Retail sites can deliver AVIF bytes under a .jpg filename.
            if actual != mime and (actual, mime) != ("image/avif", "image/jpeg"):
                raise ValueError("파일의 형식과 사진 형식이 다릅니다.")
            if max(image.size) > 10000 or image.width * image.height > 20_000_000:
                raise ValueError("사진은 2천만 화소 이하로 줄여 주세요.")
            if image.format == "AVIF":
                image.load()
            else:
                image.verify()
            return actual
    except (Image.DecompressionBombError, UnidentifiedImageError, OSError, SyntaxError) as exc:
        raise ValueError("사진을 해독할 수 없습니다. PNG 또는 JPEG로 내보낸 파일을 선택해 주세요.") from exc


class GenerationQueue:
    def __init__(self, store, *, start_worker=True, authorize_inference=None):
        self.store = store
        self.authorize_inference = authorize_inference
        self.wake = threading.Event()
        self.closed = threading.Event()
        self.thread = threading.Thread(target=self._serve, name="seller-trellis", daemon=True)
        if start_worker:
            self.thread.start()
            self.wake.set()  # Recover pending rows on restart.

    def close(self):
        self.closed.set()
        self.wake.set()

    def status(self, draft_id):
        with self.store.connection() as db:
            job = db.execute("""SELECT j.state,j.error,j.photo_hash,d.mesh,r.report FROM drafts d
                                LEFT JOIN trellis_jobs j ON j.draft=d.id
                                LEFT JOIN trellis_receipts r ON r.draft=d.id WHERE d.id=?""", (draft_id,)).fetchone()
        if not job:
            raise NotFound("등록 초안을 찾을 수 없습니다.")
        state = job["state"] or "idle"
        return {"state": state, "message": job["error"] or LABELS.get(state, ""),
                "photoSha256": job["photo_hash"] or "", "visualMeshSha256": job["mesh"] if state == "ready" else "",
                "receipt": json.loads(job["report"]) if state == "ready" and job["report"] else None}

    def photo(self, draft_id):
        with self.store.connection() as db:
            job = db.execute("SELECT mime,photo,photo_hash FROM trellis_jobs WHERE draft=?", (draft_id,)).fetchone()
        if not job:
            raise NotFound("등록된 생성 사진이 없습니다.")
        return job["mime"], job["photo"], job["photo_hash"]

    def submit(self, draft_id, raw, mime):
        if len(raw) > MAX_PHOTO or mime not in PHOTO_TYPES:
            raise ValueError("8 MB 이하의 PNG, JPEG, WebP 또는 AVIF 사진을 선택해 주세요.")
        try:
            configuration()
        except ValueError as exc:
            raise RuntimeError(str(exc)) from exc
        mime = validate_photo(raw, mime)
        digest = sha256(raw).hexdigest()
        with self.store.writing() as db:
            draft = self.store._draft_row(db, draft_id)
            if draft["published_version"] is not None:
                raise Conflict("공개한 상품은 새 초안을 만들어 주세요.")
            old = db.execute("SELECT state,photo_hash FROM trellis_jobs WHERE draft=?", (draft_id,)).fetchone()
            buyer = db.execute("SELECT state FROM buyer_models WHERE draft=?", (draft_id,)).fetchone()
            if buyer and old and old["photo_hash"] != digest and buyer["state"] != "generating":
                raise Conflict("다른 사진을 사용하려면 새 모델을 만들어 주세요.")
            if old and old["state"] in ("queued", "running") and old["photo_hash"] != digest:
                raise Conflict("다른 사진으로 생성 중입니다. 현재 작업을 마친 뒤 다시 시도해 주세요.")
            if not old or old["state"] == "failed" or old["photo_hash"] != digest:
                db.execute("""INSERT OR REPLACE INTO trellis_jobs(draft,state,photo_hash,mime,photo,expected_mesh)
                              VALUES(?,'queued',?,?,?,?)""", (draft_id, digest, mime, raw, draft["mesh"] or "none"))
        self.wake.set()
        return self.status(draft_id)

    def _serve(self):
        # Separate SQLite lock file: only one worker for a registry, also when two
        # Mac app instances serve it. OS releases the lock if the process dies.
        while not self.closed.is_set():
            self.wake.wait()
            self.wake.clear()
            if self.closed.is_set():
                return
            try:
                with self.store.connection() as db:
                    if not db.execute("SELECT 1 FROM trellis_jobs WHERE state IN ('queued','running') LIMIT 1").fetchone():
                        continue
                lock = sqlite3.connect(str(self.store.path) + ".trellis-lock", timeout=1)
                try:
                    lock.execute("BEGIN IMMEDIATE")
                    self._drain()
                finally:
                    lock.close()
            except sqlite3.OperationalError:
                if not self.closed.wait(1):
                    self.wake.set()

    def _drain(self):
        with self.store.writing() as db:
            db.execute("""UPDATE trellis_jobs SET state='failed',error=? WHERE state='running'""",
                       ("등록 서버가 작업 도중 종료되었습니다. 같은 사진으로 다시 시도해 주세요.",))
        while not self.closed.is_set():
            with self.store.writing() as db:
                job = db.execute("SELECT * FROM trellis_jobs WHERE state='queued' ORDER BY rowid LIMIT 1").fetchone()
                if job is None:
                    return
                db.execute("UPDATE trellis_jobs SET state='running' WHERE draft=?", (job["draft"],))
            try:
                self._generate(job)
            except Exception as exc:
                logging.exception("Failed to generate the seller's TRELLIS model")
                if isinstance(exc, (ValueError, RuntimeError, Conflict)):
                    message = str(exc)[:600]
                else:
                    message = "GPU 작업 또는 모델 변환에 실패했습니다. 서버 실행 기록을 확인한 뒤 다시 시도해 주세요."
                with self.store.writing() as db:
                    db.execute("""UPDATE trellis_jobs SET state='failed',error=?
                                  WHERE draft=? AND state='running' AND photo_hash=?""",
                               (message, job["draft"], job["photo_hash"]))

    def _generate(self, job):
        from prepare_trellis_mesh import convert

        config = configuration()
        draft = self.store.draft_info(job["draft"])
        with tempfile.TemporaryDirectory(prefix="roomar-photo-") as folder:
            work = Path(folder)
            source = work / "upload"
            source.write_bytes(job["photo"])
            try:
                prepare_image_job(source, work, {"measurementsMm": job_measurements(draft)} if draft.get("scaleMeasured", True) else {})
            except (ValueError, OSError) as exc:
                raise ValueError("사진에서 가구를 분리할 수 없습니다. 밝은 흰 배경 또는 투명 배경의 가구 사진을 올려 주세요.") from exc
            source.unlink()
            input_hash = sha(work / "input.png")
            if self.authorize_inference:
                def progress(message):
                    with self.store.writing() as db:
                        db.execute("UPDATE trellis_jobs SET error=? WHERE draft=? AND state='running' AND photo_hash=?",
                                   (message, job["draft"], job["photo_hash"]))
                config = self.authorize_inference(config, progress)
            try:
                run(work, config)
            except RuntimeError as exc:
                log = work / "generation.log"
                if log.exists():
                    with log.open("rb") as stream:
                        stream.seek(max(0, log.stat().st_size - 8192))
                        logging.error("TRELLIS backend: %s", stream.read().decode("utf-8", "replace"))
                raise RuntimeError("GPU에서 TRELLIS 실행에 실패했습니다. 개발자는 등록 서버 실행 기록을 확인해 주세요.") from exc
            report = load(work / "result.json")
            if (report.get("model"), report.get("revision"), report.get("inputSha256"),
                report.get("runtimeManifestSha256")) != (MODEL, REVISION, input_hash, MANIFEST_HASH):
                raise ValueError("생성 결과와 요청한 사진 또는 TRELLIS 버전이 일치하지 않습니다.")
            verified(work / "job.json", report["jobSha256"])
            glb = verified(work / "raw_model.glb", report["glbSha256"])
            target = work / "review.bytes"
            dims = [draft["widthMm"], draft["depthMm"], draft["visualHeightMm"] or draft["heightMm"]]
            auto_size = not draft.get("scaleMeasured", True)
            original, final = convert(glb, target, None if auto_size else dims)
            if auto_size:
                from rmv1 import bounds_mm
                dims = bounds_mm(target.read_bytes())
            receipt = {key: report[key] for key in ("model", "revision", "jobSha256", "runtimeManifestSha256",
                       "inputSha256", "glbSha256", "inferenceSeconds", "settings") if key in report}
            receipt.update({"photoSha256": job["photo_hash"], "trianglesBefore": original,
                            "trianglesAfter": final, "dimensionsMm": dims})
            self.store.put_mesh(draft["id"], target.read_bytes(), job["expected_mesh"],
                                generation=job["photo_hash"], report=receipt)
