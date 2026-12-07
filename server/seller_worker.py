"""List private seller drafts, prepare an offline GPU job and attach its model for review."""
import argparse
import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import tempfile
from urllib.parse import urlsplit


MODEL = "microsoft/TRELLIS-image-large"
REVISION = "25e0d31ffbebe4b5a97464dd851910efc3002d96"
# Existing campus jobs and receipts use this byte-for-byte November runner and lock.
RUNNER_HASH = "95d507cdcba8ec8433b6538f9349ee27ac1a46488bd11b3be20874190676b3ef"
MANIFEST_HASH = "841b30f91f4f32c55b0ddf435052a2cdf27a2c9aaf170f5212de65f37bc1bcdc"
LOCK_HASH = "6fe257daa8d9ac260bb3dcfab236a30bfb36421a693f3796c5cc3a16908610f6"
PORTABLE_RUNNER_HASH = "5836f97ca433c790dbdb3c34cbee637d61d7e115f03f4f5ce9d9da967f3f4094"
PORTABLE_LOCK_HASH = "aba553789118856f88d9d9852a91086674594849cb44c49a236bd16f63d9e9d8"


def sha(path):
    h = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(8 * 1024**2), b""):
            h.update(chunk)
    return h.hexdigest()


def verified(path, expected, *alternatives):
    if sha(path) not in (expected, *alternatives):
        raise ValueError("File checksum mismatch: " + path.name)
    return path


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def save(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


class SellerClient:
    def __init__(self, url):
        addr = urlsplit(url)
        if (addr.scheme not in ("https", "http") or not addr.hostname or addr.username or addr.password
                or addr.query or addr.fragment or addr.path not in ("", "/")):
            raise ValueError("Supply the registry base URL")
        if addr.scheme == "http" and addr.hostname not in ("localhost", "127.0.0.1", "::1"):
            raise ValueError("Use HTTPS or a loopback tunnel for the seller connection")
        self.address = addr
        self.token = os.environ.get("ROOM_AR_SELLER_TOKEN")
        if not self.token:
            raise ValueError("Set ROOM_AR_SELLER_TOKEN locally")

    def api(self, draft_id=None, data=None, expected=None):
        if draft_id is None and data is not None:
            raise ValueError("Choose a draft before uploading a model")
        if draft_id is not None and not re.fullmatch(r"[a-f0-9]{32}", draft_id):
            raise ValueError("Invalid draft ID")
        connection_type = http.client.HTTPSConnection if self.address.scheme == "https" else http.client.HTTPConnection
        conn = connection_type(self.address.hostname, self.address.port, timeout=30)
        path = "/api/seller/drafts" + ("/" + draft_id if draft_id is not None else "")
        headers = {"Authorization": "Bearer " + self.token}
        try:
            if data is None:
                conn.request("GET", path, headers=headers)
            else:
                headers.update({"Content-Type": "application/octet-stream", "X-Expected-Mesh": expected})
                conn.request("PUT", path + "/mesh", body=data, headers=headers)
            with conn.getresponse() as resp:
                if resp.status != 200:
                    raise ValueError(f"Registry rejected the draft operation (HTTP {resp.status})")
                return json.loads(resp.read())
        finally:
            conn.close()


def prepare_photo(path, output):
    from PIL import Image, ImageChops, ImageDraw, ImageOps

    with Image.open(path) as source:
        if max(source.size) > 10000 or source.width * source.height > 20_000_000:
            raise ValueError("Photo is too large")
        image = ImageOps.exif_transpose(source).convert("RGBA")
    image.thumbnail((1600, 1600), Image.Resampling.LANCZOS)
    rgb = image.convert("RGB")
    alpha = image.getchannel("A")
    if alpha.getextrema()[0] == 255:
        # Opaque input must be on a clean white backdrop. Flood-fill only
        # connected outer whites to preserve white surfaces on the product.
        channels = rgb.split()
        low = ImageChops.darker(channels[0], ImageChops.darker(channels[1], channels[2]))
        whites = low.point(lambda v: 255 if v >= 242 else 0)
        exterior = ImageOps.expand(whites, 1, fill=255)
        ImageDraw.floodfill(exterior, (0, 0), 128)
        mask = exterior.crop((1, 1, image.width + 1, image.height + 1))
        if mask.histogram()[128] < image.width * image.height * .08:
            raise ValueError("Use a cutout with transparency or a clean white-background photo")
        alpha = mask.point(lambda v: 0 if v == 128 else 255)
    bbox = alpha.point(lambda v: 255 if v > 12 else 0).getbbox()
    if not bbox or min(bbox[2] - bbox[0], bbox[3] - bbox[1]) < 8:
        raise ValueError("No usable foreground in photo")
    cx, cy = (bbox[0] + bbox[2]) / 2, (bbox[1] + bbox[3]) / 2
    side = max(bbox[2] - bbox[0], bbox[3] - bbox[1]) * 1.2
    crop = tuple(round(v) for v in (cx-side/2, cy-side/2, cx+side/2, cy+side/2))
    composite = Image.new("RGB", image.size)
    composite.paste(rgb, mask=alpha)
    composite.crop(crop).resize((518, 518), Image.Resampling.LANCZOS).save(output, format="PNG")


def job_measurements(draft):
    # Imported on the registry side only; the offline GPU needs just this script.
    from registry_store import PART_DIMENSIONS

    values = {key: draft[key] for key in ("widthMm", "depthMm", "heightMm")}
    for key in ("visualHeightMm", *PART_DIMENSIONS):
        if draft.get(key):
            values[key] = draft[key]
    return values


def summary(draft):
    if draft["state"] == "approved":
        state = "published"
    elif draft["visualMeshSha256"]:
        state = "awaiting-review"
    else:
        state = "awaiting-model"
    return {"id": draft["id"], "state": state, "type": draft["type"],
            "name": draft["name"], "option": draft["option"]}


def list_drafts(client, state):
    result = []
    for draft in client.api()["drafts"]:
        row = summary(draft)
        if state == "all" or row["state"] == state or (state == "open" and row["state"] != "published"):
            result.append(row)
    return result


def describe_draft(client, draft_id):
    draft = client.api(draft_id)
    return {**summary(draft), "source": draft["source"],
            "measurementSource": draft.get("measurementSource"), "measurementsMm": job_measurements(draft),
            "photos": [{"index": i, "url": url} for i, url in enumerate(draft["photos"])]}


def snapshot(draft, index):
    if draft["state"] != "draft" or not 0 <= index < len(draft["photos"]):
        raise ValueError("Choose a photo from an unpublished draft")
    fields = ("id", "productId", "source", "name", "option", "type", "widthMm", "depthMm", "heightMm", "visualHeightMm")
    snapshot = {k: draft[k] for k in fields}
    # Updating with only the measured values preserves fingerprints of existing
    # work orders that were exported before optional component fields existed.
    snapshot.update(job_measurements(draft))
    # Keep seller product and image URLs (including any signed queries) off the cluster.
    snapshot["photo"] = draft["photos"][index]
    encoded = json.dumps(snapshot, ensure_ascii=False, sort_keys=True).encode()
    return hashlib.sha256(encoded).hexdigest()


def prepare_image_job(image, directory, fields=None):
    prepared = directory / "input.png"
    prepare_photo(image, prepared)
    save(directory / "job.json", {**(fields or {}), "schema": 1,
         "photoSha256": sha(image), "inputSha256": sha(prepared),
         "model": MODEL, "revision": REVISION})


def export_job(client, draft_id, image, index, dest):
    draft = client.api(draft_id)
    fingerprint = snapshot(draft, index)
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.exists():
        raise ValueError("Choose a new job directory")
    with tempfile.TemporaryDirectory(dir=dest.parent) as temp:
        stage = Path(temp, "job")
        stage.mkdir()
        prepare_image_job(image, stage, {"draft": draft_id, "photoIndex": index,
             "draftFingerprint": fingerprint, "previousMesh": draft["visualMeshSha256"] or "none",
             "measurementsMm": job_measurements(draft)})
        stage.rename(dest)


def generate(job_dir, runtime, weights):
    """Run exactly the hashed November clean runner on a private one-product manifest."""
    import subprocess
    import sys
    from time import monotonic
    job_dir, runtime, weights = job_dir.resolve(), runtime.resolve(), weights.resolve()
    job = load(job_dir / "job.json")
    if (job["schema"], job["model"], job["revision"]) != (1, MODEL, REVISION):
        raise ValueError("Unknown job format or model")
    prepared = verified(job_dir / "input.png", job["inputSha256"])
    runner = verified(runtime / "run_clean.py", RUNNER_HASH, PORTABLE_RUNNER_HASH)
    manifest = verified(runtime / "runtime_manifest_clean.json", MANIFEST_HASH)
    lock = load(verified(weights / "weights_lock.json", LOCK_HASH, PORTABLE_LOCK_HASH))
    pipeline = load(verified(weights / "pipeline.json", lock["pipeline_config"]["sha256"]))
    # The campus pipeline points to a sibling HF snapshot cache using relative model
    # prefixes; the actual checkpoints are not copied into weights/ckpts.
    hashes = {entry["name"]: entry["sha256"] for entry in lock["files"]}
    dino = weights / "auxiliary" / Path(lock["dino_checkpoint"]).name
    if not dino.is_file():
        dino = Path(lock["dino_checkpoint"])
    verified(dino, hashes["DINOv2"])
    if (job_dir / "result.json").exists():
        raise ValueError("Job already has a generated result")
    with tempfile.TemporaryDirectory(dir=job_dir) as temp:
        work = Path(temp)
        os.symlink(runtime / "mesh_runtime_clean", work / "mesh_runtime_clean")
        os.symlink(manifest, work / manifest.name)
        os.symlink(prepared, work / "input.png")
        # The original lock records absolute campus paths. Bind these same verified
        # checkpoints into a private, relocatable pipeline without editing the install.
        bound_weights = work / "weights"
        (bound_weights / "ckpts").mkdir(parents=True)
        for name, prefix in pipeline["args"]["models"].items():
            filename = Path(prefix).name
            for suffix in (".json", ".safetensors"):
                checkpoint = verified(weights / (prefix + suffix), hashes["ckpts/" + filename + suffix])
                (bound_weights / "ckpts" / (filename + suffix)).symlink_to(checkpoint)
            pipeline["args"]["models"][name] = "ckpts/" + filename
        save(bound_weights / "pipeline.json", pipeline)
        save(bound_weights / "weights_lock.json", {**lock, "dino_checkpoint": str(dino)})
        variant = {"id": "seller25", "steps": 25, "cfg": 5.0, "seed": 42, "input": "single"}
        save(work / "experiment.json", {"variants": [variant]})
        save(work / "experiment_followup.json", {"variants": []})
        save(work / "clean_cases.json", {"product": ["seller25"]})
        save(work / "inputs.json", {"products": [{"id": "product", "primary": "front", "multi_views": ["front"]}],
             "records": [{"product": "product", "view": "front", "image": "input.png", "prepared_sha256": job["inputSha256"]}]})
        # The audited runner initialises process-wide import guards; keep that work isolated.
        launcher = """import importlib.util,sys
from pathlib import Path
from types import SimpleNamespace
spec=importlib.util.spec_from_file_location('roomar_pinned_runner',sys.argv[1])
runner=importlib.util.module_from_spec(spec)
spec.loader.exec_module(runner)
runner.ROOT=runner.PREVIOUS=Path(sys.argv[2])
runner.main(SimpleNamespace(products='product',variants='seller25',parity=False,continue_on_error=False))"""
        env = {k: v for k, v in os.environ.items() if k != "ROOM_AR_SELLER_TOKEN"}
        started = monotonic()
        subprocess.run([sys.executable, "-c", launcher, str(runner), str(work)], check=True, env=env)
        produced = work / "clean_results/seller25/product"
        evidence = load(produced / "result.json")
        if evidence["status"] != "completed" or evidence.get("excluded_modules_loaded") != []:
            raise ValueError("Clean runner did not complete")
        source = verified(produced / "raw_model.glb", evidence["mesh_sha256"])
        source.replace(job_dir / "raw_model.glb")
        save(job_dir / "result.json", {"jobSha256": sha(job_dir / "job.json"), "glbSha256": evidence["mesh_sha256"],
             "runtimeManifestSha256": MANIFEST_HASH, "model": MODEL, "revision": REVISION, "settings": variant,
             "inputSha256": job["inputSha256"], "elapsedSeconds": round(monotonic()-started, 3),
             "inferenceSeconds": evidence["inference_seconds"], "triangles": evidence["faces"]})


def attach(client, job_dir):
    from prepare_trellis_mesh import convert
    from registry_store import checked_mesh

    job = load(job_dir / "job.json")
    evidence = load(job_dir / "result.json")
    verified(job_dir / "job.json", evidence["jobSha256"])
    glb = verified(job_dir / "raw_model.glb", evidence["glbSha256"])
    draft = client.api(job["draft"])
    if snapshot(draft, job["photoIndex"]) != job["draftFingerprint"]:
        raise ValueError("Draft selection or dimensions changed. Export a fresh job.")
    dims = [draft["widthMm"], draft["depthMm"], draft["visualHeightMm"] or draft["heightMm"]]
    with tempfile.TemporaryDirectory(dir=job_dir) as temp:
        path = Path(temp, "review.bytes")
        original, final = convert(glb, path, dims)
        raw = path.read_bytes()
        digest = checked_mesh(raw)
        response = client.api(job["draft"], raw, job["previousMesh"])
        if response["visualMeshSha256"] != digest:
            raise ValueError("Uploaded mesh checksum mismatch")
        path.replace(job_dir / "review.bytes")
    save(job_dir / "attachment.json", {"draft": job["draft"], "sha256": digest, "dimensionsMm": dims,
                                       "trianglesBefore": original, "trianglesAfter": final, "state": "draft"})


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--registry", default="http://127.0.0.1:8765")
    commands = p.add_subparsers(dest="cmd", required=True)
    listing = commands.add_parser("list", help="List submitted options without product or photo URLs")
    listing.add_argument("--state", choices=("open", "awaiting-model", "awaiting-review", "published", "all"),
                         default="open", help="Default: unpublished options waiting for modeling or review")
    show = commands.add_parser("show", help="Show one draft's measurements and numbered private photo URLs")
    show.add_argument("--draft", required=True)
    exp = commands.add_parser("export")
    exp.add_argument("--draft", required=True)
    exp.add_argument("--image", type=Path, required=True)
    exp.add_argument("--photo-index", type=int, default=0)
    exp.add_argument("--job", type=Path, required=True)
    gpu = commands.add_parser("generate")
    gpu.add_argument("--runtime", type=Path, required=True)
    gpu.add_argument("--weights", type=Path, required=True)
    gpu.add_argument("--job", type=Path, required=True)
    attach_parser = commands.add_parser("attach")
    attach_parser.add_argument("--job", type=Path, required=True)
    args = p.parse_args()
    if args.cmd == "generate":
        client = None
    else:
        client = SellerClient(args.registry)
    if args.cmd in ("list", "show"):
        result = list_drafts(client, args.state) if args.cmd == "list" else describe_draft(client, args.draft)
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return
    job = args.job.resolve()
    if args.cmd == "generate":
        generate(job, args.runtime.resolve(), args.weights.resolve())
    elif args.cmd == "export":
        export_job(client, args.draft, args.image, args.photo_index, job)
    else:
        attach(client, job)
    print(f"Completed {args.cmd}: {job}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, http.client.HTTPException) as exc:
        raise SystemExit(str(exc)) from None
