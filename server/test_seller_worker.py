"""CPU checks of image preparation, artifact binding and review attachment. No GPU simulation."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest

from registry_store import Registry, Conflict
from seller_worker import MODEL, REVISION, attach, export_job, load, save, sha

try:
    from PIL import Image, ImageDraw
except ImportError:
    Image = None


class DraftClient:
    def __init__(self, store):
        self.store = store

    def api(self, draft, data=None, expected=None):
        if data is None:
            return self.store.draft_info(draft)
        return self.store.put_mesh(draft, data, expected)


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
