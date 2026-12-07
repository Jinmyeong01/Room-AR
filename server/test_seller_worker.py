"""CPU checks of image preparation, artifact binding and review attachment. No GPU simulation."""
import hashlib
from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

from registry_store import Registry, Conflict
from seller_worker import MODEL, REVISION, SellerClient, attach, export_job, load, main, save, sha

try:
    from PIL import Image, ImageDraw
except ImportError:
    Image = None


class DraftClient:
    def __init__(self, store):
        self.store = store

    def api(self, draft=None, data=None, expected=None):
        if draft is None:
            return self.store.drafts()
        if data is None:
            return self.store.draft_info(draft)
        return self.store.put_mesh(draft, data, expected)


class IntakeTests(unittest.TestCase):
    def test_real_client_uses_authenticated_list_detail_and_conditional_upload_routes(self):
        with patch.dict(os.environ, {"ROOM_AR_SELLER_TOKEN": "worker-test"}), \
             patch("http.client.HTTPConnection") as transport:
            client = SellerClient("http://127.0.0.1:8765")
            connection = transport.return_value
            response = connection.getresponse.return_value.__enter__.return_value
            response.status = 200
            response.read.return_value = b'{}'
            auth = {"Authorization": "Bearer worker-test"}
            ident = "a" * 32
            client.api()
            connection.request.assert_called_with("GET", "/api/seller/drafts", headers=auth)
            client.api(ident)
            connection.request.assert_called_with("GET", "/api/seller/drafts/"+ident, headers=auth)
            client.api(ident, b"model", "none")
            connection.request.assert_called_with("PUT", "/api/seller/drafts/"+ident+"/mesh", body=b"model",
                headers={**auth, "Content-Type": "application/octet-stream", "X-Expected-Mesh": "none"})

    def test_cli_lists_unpublished_options_and_shows_selected_photo_indices(self):
        from test_registry import BODY, model
        with tempfile.TemporaryDirectory() as tmp:
            store = Registry(Path(tmp, "registry.sqlite3"))
            photos = ["https://images.example/desk-front.png?private=abc", "https://images.example/desk-back.png"]
            waiting = store.draft({**BODY, "topMm": 22, "photos": photos})["id"]
            reviewing = store.draft({**BODY, "option": "검정"})["id"]
            published = store.draft({**BODY, "option": "나무"})["id"]
            store.put_mesh(reviewing, model())
            digest = store.put_mesh(published, model(2))["visualMeshSha256"]
            store.approve(published, digest)

            def invoke(*args):
                output = StringIO()
                with patch("seller_worker.SellerClient", return_value=DraftClient(store)), \
                     patch.object(sys, "argv", ["seller_worker.py", *args]), redirect_stdout(output):
                    main()
                return json.loads(output.getvalue())

            rows = invoke("list")
            self.assertEqual({r["id"]: r["state"] for r in rows},
                             {waiting: "awaiting-model", reviewing: "awaiting-review"})
            self.assertEqual(set(rows[0]), {"id", "type", "name", "option", "state"})
            for phase, ident in (("awaiting-model", waiting), ("awaiting-review", reviewing), ("published", published)):
                self.assertEqual([r["id"] for r in invoke("list", "--state", phase)], [ident])
            self.assertEqual(len(invoke("list", "--state", "all")), 3)
            info = invoke("show", "--draft", waiting)
            self.assertEqual((info["option"], info["measurementsMm"]["topMm"]), (BODY["option"], 22))
            self.assertEqual(info["photos"], [{"index": i, "url": url} for i, url in enumerate(photos)])
            self.assertEqual(store.draft_info(waiting)["visualMeshSha256"], "")


@unittest.skipIf(Image is None, "Install Pillow for seller image export")
class ExportTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.store = Registry(self.root / "registry.sqlite3")
        self.link = "https://shop.example/bed"
        self.draft = self.store.draft({"source": self.link, "name": "침대", "option": "매트리스 포함",
            "type": "침대", "widthMm": 900, "depthMm": 2100, "heightMm": 270, "visualHeightMm": 435,
            "photos": ["https://shop.example/image.png?private=abc"]})["id"]
        self.client = DraftClient(self.store)
        self.job = self.root / "job"
        self.photo = self.root / "source.png"

    def export(self, alpha=True):
        photo = Image.new("RGBA" if alpha else "RGB", (150, 130), (0,0,0,0) if alpha else "white")
        ImageDraw.Draw(photo).ellipse((20, 25, 120, 95), fill="red")
        photo.save(self.photo)
        export_job(self.client, self.draft, self.photo, 0, self.job)

    def test_export_binds_draft_and_input_without_private_url(self):
        self.export(False)
        job = load(self.job / "job.json")
        self.assertNotIn("shop.example", json.dumps(job))
        self.assertEqual((job["model"],job["revision"],job["inputSha256"]), (MODEL,REVISION,sha(self.job/"input.png")))
        with Image.open(self.job / "input.png") as img:
            self.assertEqual(img.size, (518,518))
            self.assertEqual(img.getpixel((1,1)), (0,0,0))
            self.assertEqual(img.getpixel((259,259)), (255,0,0))
        with self.assertRaises(ValueError):
            export_job(self.client, self.draft, self.photo, 0, self.job)

    def test_developer_receives_the_selected_options_measurements(self):
        self.draft = self.store.draft({"source": self.link, "name": "식탁 의자", "option": "블랙",
            "type": "의자", "widthMm": 500, "depthMm": 525, "heightMm": 810, "seatMm": 440,
            "photos": ["https://shop.example/photo.png"]})["id"]
        self.export()
        job = load(self.job / "job.json")
        values = job["measurementsMm"]
        self.assertEqual({k: values[k] for k in ("widthMm", "depthMm", "heightMm", "seatMm")},
                         {"widthMm": 500, "depthMm": 525, "heightMm": 810, "seatMm": 440})
        self.assertNotIn("seatDepthMm", values)
        self.assertNotIn("shop.example", json.dumps(job))

    def test_unusable_photo_leaves_no_job(self):
        Image.new("RGB", (25,25), "white").save(self.photo)
        with self.assertRaises(ValueError):
            export_job(self.client, self.draft, self.photo, 0, self.job)
        self.assertFalse(self.job.exists())

    def test_returned_glb_attaches_dimensional_review_asset(self):
        try:
            import fast_simplification
            import trimesh
            import numpy as np
        except ImportError:
            self.skipTest("Install the CPU mesh conversion dependencies")
        from registry_store import checked_mesh
        import struct
        self.export()
        # A known synthetic GLB exercises CPU conversion and the registry write path.
        glb = self.job / "raw_model.glb"
        trimesh.creation.box(extents=(1.4,0.8,0.4)).export(glb)
        save(self.job / "result.json", {"jobSha256":sha(self.job/"job.json"), "glbSha256":sha(glb)})
        attach(self.client, self.job)
        raw = self.store.draft_mesh(self.draft)
        count = struct.unpack_from("<I",raw,4)[0]
        verts = np.frombuffer(raw,dtype="<f4",count=3*count,offset=12).reshape(-1,3)
        self.assertTrue(np.allclose(np.ptp(verts,axis=0),[.9,.435,2.1],rtol=.0001))
        self.assertEqual(checked_mesh(raw), load(self.job/"attachment.json")["sha256"])
        self.assertEqual(self.store.resolve(self.link)["status"],"unregistered")
        # Retry does not change the asset, but a seller's intervening replacement wins.
        attach(self.client, self.job)
        from test_registry import model
        self.store.put_mesh(self.draft,model(2))
        with self.assertRaises(Conflict):
            attach(self.client,self.job)
