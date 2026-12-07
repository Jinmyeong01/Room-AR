"""Test photo upload, asynchronous handoff, and approval without requiring a GPU."""
from hashlib import sha256
from email.message import Message
import http.client
import json
import socket
from types import SimpleNamespace
from io import BytesIO
from pathlib import Path
import tempfile
import threading
import time
import unittest
from unittest.mock import patch

from registry_store import Conflict, Registry
from seller_worker import MANIFEST_HASH, MODEL, REVISION, save, sha
from trellis_jobs import GenerationQueue, MAX_PHOTO

try:
    from PIL import Image, ImageDraw
    import trimesh
    import fast_simplification
    import scipy
except ImportError:
    Image = None


@unittest.skipIf(Image is None, "Requires the registry's photo and mesh conversion packages")
class PhotoJobTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.store = Registry(Path(self.tmp.name, 'registry.sqlite3'))
        self.url = "https://shop.example/desk"
        self.ident = self.store.draft({"source": self.url, "name": "책상", "option": "녹색", "type": "책상",
                        "widthMm": 1000, "depthMm": 500, "heightMm": 700, "photos": [], "photoInput": "upload"})["id"]
        self.config = patch("trellis_jobs.backend_config", return_value="configured test backend")
        self.config.start()
        self.addCleanup(self.config.stop)

    def queue(self):
        queue = GenerationQueue(self.store)
        def close():
            queue.close()
            queue.thread.join(3)
            self.assertFalse(queue.thread.is_alive())
        self.addCleanup(close)
        return queue

    def image(self, color="forestgreen"):
        buf = BytesIO()
        pic = Image.new("RGB", (64, 64), "white")
        ImageDraw.Draw(pic).rectangle((12, 8, 42, 55), fill=color)
        pic.save(buf, format="PNG")
        return buf.getvalue()

    def until(self, queue, state):
        end = time.monotonic() + 8
        while time.monotonic() < end:
            current = queue.status(self.ident)
            if current["state"] == state:
                return current
            if current["state"] == "failed":
                break
            time.sleep(.015)
        self.fail(f"Expected {state}, got {queue.status(self.ident)}")

    def test_new_photo_reaches_review_duplicate_upload_does_not_regenerate(self):
        entered, resume = threading.Event(), threading.Event()

        def fixture_output(path, config):
            entered.set()
            self.assertTrue(resume.wait(4))
            glb = path / "raw_model.glb"
            trimesh.creation.box(extents=(1.3, .7, .6)).export(glb)
            save(path / "result.json", {"jobSha256": sha(path/"job.json"), "glbSha256": sha(glb),
                 "inputSha256": sha(path/"input.png"), "model": MODEL, "revision": REVISION,
                 "runtimeManifestSha256": MANIFEST_HASH})

        queue = self.queue()
        raw = self.image()
        with patch("trellis_jobs.run", side_effect=fixture_output) as runner:
            queue.submit(self.ident, raw, "image/png")
            try:
                self.assertTrue(entered.wait(3))
                self.assertEqual(queue.submit(self.ident, raw, "image/png")["state"], "running")
                with self.assertRaises(Conflict):
                    queue.submit(self.ident, self.image("blue"), "image/png")
                with self.assertRaises(Conflict):
                    self.store.approve(self.ident)
            finally:
                resume.set()
            receipt = self.until(queue, "ready")
            self.assertEqual(queue.submit(self.ident, raw, "image/png"), receipt)
            self.assertEqual(runner.call_count, 1)

        self.assertEqual(queue.photo(self.ident), ("image/png", raw, sha256(raw).hexdigest()))
        self.assertEqual(self.store.resolve(self.url)["status"], "unregistered")
        mesh = self.store.draft_mesh(self.ident)
        self.assertEqual(receipt["visualMeshSha256"], sha256(mesh).hexdigest())
        self.assertEqual(receipt["receipt"]["model"], MODEL)
        self.assertEqual(receipt["receipt"]["photoSha256"], sha256(raw).hexdigest())
        self.assertEqual(receipt["receipt"]["dimensionsMm"], [1000, 500, 700])
        self.store.approve(self.ident, receipt["visualMeshSha256"])
        self.assertEqual(self.store.resolve(self.url)["status"], "registered")
        with self.assertRaises(Conflict):
            queue.submit(self.ident, raw, "image/png")

    def test_photo_and_generation_http_routes_require_seller_key(self):
        from registry import Handler

        queue = self.queue()
        server = SimpleNamespace(server_address=("127.0.0.1", 0), generations=queue)
        path = f"/api/seller/drafts/{self.ident}/generation"
        token = "test-seller-key"
        image = self.image()

        def request(method, target, authorized=True, data=None, mime="image/png"):
            left, right = socket.socketpair()
            def serve():
                with right:
                    Handler(right, ("127.0.0.1", 0), server, store=self.store, seller_token=token)
            worker = threading.Thread(target=serve)
            worker.start()
            connection = http.client.HTTPConnection("127.0.0.1", timeout=3)
            connection.sock = left
            headers = {"Authorization": "Bearer " + token} if authorized else {}
            try:
                connection.request(method, target, data, {**headers, "Content-Type": mime})
                with connection.getresponse() as response:
                    return response.status, response.getheader("ETag"), response.read()
            finally:
                connection.close()
                worker.join(3)

        self.assertEqual(request("GET", path, False)[0], 401)
        self.assertEqual(request("POST", path, False, image)[0], 401)
        self.assertEqual(request("GET", path + "/photo", False)[0], 401)
        self.assertEqual(json.loads(request("GET", path)[2])["state"], "idle")
        with patch("trellis_jobs.run", side_effect=RuntimeError("GPU test boundary")), self.assertLogs(level="ERROR"):
            code, _, body = request("POST", path, data=image)
            self.assertEqual(code, 202)
            self.assertEqual(json.loads(body)["photoSha256"], sha256(image).hexdigest())
            self.until(queue, "failed")
        self.assertEqual(request("GET", path + "/photo"), (200, '"' + sha256(image).hexdigest() + '"', image))
        self.assertEqual(json.loads(request("GET", path)[2])["state"], "failed")

        photos = ["https://www.ikea.com/kr/ko/images/products/desk__front_s5.jpg",
                  "https://www.ikea.com/kr/ko/images/products/desk__side_s5.jpg"]
        other = "https://shop.example/desk.jpg"
        self.ident = self.store.draft({"source": self.url, "name": "가져온 사진", "option": "선택", "type": "책상",
                                "widthMm": 1000, "depthMm": 500, "heightMm": 700, "photos": [*photos, other]})["id"]
        path = f"/api/seller/drafts/{self.ident}/generation"
        def select(url, authorized=True):
            return request("POST", path, authorized, json.dumps({"photoUrl": url}), "application/json")
        with patch("seller_source.build_opener") as build:
            self.assertEqual(select(photos[0], False)[0], 401)
            self.assertEqual(select(photos[0].replace("front", "absent"))[0], 400)
            self.assertEqual(select(other)[0], 400)
            build.assert_not_called()
            remote = BytesIO(self.image("blue"))
            remote.headers = Message()
            remote.headers["Content-Type"] = "image/png"
            original = remote.getvalue()
            build.return_value.open.return_value = remote
            with patch("trellis_jobs.run", side_effect=RuntimeError("test end")), self.assertLogs(level="ERROR"):
                code, _, body = select(photos[1])
                self.assertEqual(code, 202)
                self.assertEqual(json.loads(body)["photoSha256"], sha256(original).hexdigest())
                self.until(queue, "failed")
            self.assertEqual(build.return_value.open.call_args.args[0].full_url, photos[1])
            self.assertEqual(request("GET", path + "/photo")[2], original)

    def test_missing_config_and_bad_uploads_do_not_start_jobs(self):
        queue = self.queue()
        with patch("trellis_jobs.backend_config", side_effect=ValueError("GPU 미설정")):
            with self.assertRaisesRegex(RuntimeError, "GPU"):
                queue.submit(self.ident, self.image(), "image/png")
        for raw, mime in ((b"x", "image/png"), (self.image(), "image/jpeg"), (b"\0"*(MAX_PHOTO+1), "image/png")):
            with self.assertRaises(ValueError):
                queue.submit(self.ident, raw, mime)
        self.assertEqual(queue.status(self.ident)["state"], "idle")

    def test_avif_keeps_original_bytes_and_uses_detected_mime(self):
        Image.init()
        if "AVIF" not in Image.SAVE:
            self.skipTest("Requires Pillow's AVIF codec")
        output = BytesIO()
        Image.new("RGB", (24, 24), "green").save(output, format="AVIF")
        raw = output.getvalue()
        digest = sha256(raw).hexdigest()
        queue = GenerationQueue(self.store, start_worker=False)
        self.addCleanup(queue.close)
        for mime in ("image/jpeg", "image/avif"):
            self.assertEqual(queue.submit(self.ident, raw, mime)["photoSha256"], digest)
            self.assertEqual(queue.photo(self.ident), ("image/avif", raw, digest))
        with self.assertRaises(ValueError):
            queue.submit(self.ident, raw[:40], "image/avif")
        with patch.dict(Image.OPEN):
            del Image.OPEN["AVIF"]
            with self.assertRaisesRegex(ValueError, "PNG 또는 JPEG"):
                queue.submit(self.ident, raw, "image/jpeg")

    def test_failure_and_interruption_are_retryable_and_never_substitute_a_demo(self):
        queue = self.queue()
        raw = self.image()
        with patch("trellis_jobs.run", side_effect=RuntimeError("GPU 실행 실패")) as backend:
            with self.assertLogs(level="ERROR"):
                queue.submit(self.ident, raw, "image/png")
                self.assertIn("GPU", self.until(queue, "failed")["message"])
            self.assertEqual(backend.call_count, 1)
        self.assertFalse(self.store.draft_info(self.ident)["visualMeshSha256"])
        queue.close()
        queue.thread.join(3)
        with self.store.writing() as db:
            db.execute("UPDATE trellis_jobs SET state='running' WHERE draft=?", (self.ident,))
        recovered = self.queue()
        self.assertIn("종료", self.until(recovered, "failed")["message"])
        with patch("trellis_jobs.run", side_effect=RuntimeError("재시도 실패")) as retry:
            with self.assertLogs(level="ERROR"):
                recovered.submit(self.ident, raw, "image/png")
                self.assertIn("GPU", self.until(recovered, "failed")["message"])
            self.assertEqual(retry.call_count, 1)
