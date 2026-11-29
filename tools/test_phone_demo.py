"""Check the QR chooser against the same furniture resources that Unity ships."""
import ast
from collections import Counter
from hashlib import sha256
from html.parser import HTMLParser
from http.client import HTTPConnection
from io import BytesIO
import json
import re
import socket
import threading
from types import SimpleNamespace
import unittest
from zipfile import ZipFile

from phone_demo import ROOT, SampleHandler, SampleSessions
from phone_ar import Handoffs, LIFETIME


class SampleLinks(HTMLParser):
    def __init__(self):
        super().__init__()
        self.links = []

    def handle_starttag(self, tag, attributes):
        href = dict(attributes).get("href", "")
        if tag == "a" and href.startswith("/sample/"):
            self.links.append(href)


class PhoneCatalogTests(unittest.TestCase):
    def setUp(self):
        resources = ROOT / "app/Assets/Resources"
        rows = json.loads((resources / "FurnitureCatalog.json").read_text())["products"]
        self.catalog = {row["id"]: row for row in rows if row.get("visualMesh")}
        self.now = 0
        handoffs = Handoffs(clock=lambda: self.now)
        self.server = SimpleNamespace(handoffs=handoffs, samples=SampleSessions(handoffs),
                                      phone_base_url="http://192.168.1.2:8766", server_port=8766)

    def get(self, path):
        # Use the real HTTP handler on a connected pair without binding a LAN port.
        client_socket, server_socket = socket.socketpair()
        def receive():
            with server_socket:
                SampleHandler(server_socket, ("127.0.0.1", 1), self.server)
        worker = threading.Thread(target=receive)
        worker.start()
        with client_socket:
            client_socket.settimeout(10)
            client = HTTPConnection("localhost")
            client.sock = client_socket
            client.request("GET", path)
            response = client.getresponse()
            result = response.status, response.headers, response.read()
            client.close()
        worker.join(10)
        return result

    def open_sample(self, path):
        status, headers, _ = self.get(path)
        self.assertEqual(status, 303, path)
        return headers["Location"]

    def body(self, path):
        status, _, body = self.get(path)
        self.assertEqual(status, 200, path)
        return body

    def test_catalog_picker_and_platform_models(self):
        counts = Counter(row["type"] for row in self.catalog.values())
        self.assertTrue(all(counts[kind] >= 15 for kind in ("의자", "책상", "침대", "옷장")))
        self.assertEqual(len({row["visualMeshSha256"] for row in self.catalog.values()}), len(self.catalog))
        chooser = SampleLinks()
        chooser.feed(self.body("/samples").decode())
        self.assertEqual(Counter(chooser.links), Counter("/sample/" + sku for sku in self.catalog))
        for sku, product in self.catalog.items():
            with self.subTest(sku=sku):
                handoff = self.open_sample("/sample/" + sku)
                landing = self.body(handoff).decode()
                self.assertIn(handoff + "/model.usdz", landing)
                self.assertIn(handoff + "/android", landing)
                self.body(handoff + "/android")

                w = product["widthMm"]
                d = product["depthMm"]
                h = product.get("visualHeightMm") or product["heightMm"]
                details = json.loads(self.body(handoff + "/details.json"))
                self.assertEqual([details[k] for k in ("widthMm", "depthMm", "heightMm")], [w, d, h])
                raw = self.body(handoff + "/mesh.rmv")
                self.assertEqual(sha256(raw).hexdigest(), product["visualMeshSha256"])
                with ZipFile(BytesIO(self.body(handoff + "/model.usdz"))) as bundle:
                    layer = bundle.read("model.usda").decode()
                credit = product.get("modelCredit")
                if credit:
                    self.assertEqual(details["modelCredit"], credit)
                    self.assertIn(json.dumps(credit, ensure_ascii=False), layer)
                    self.assertIn("공개 디자인 출처", landing)
                extent = re.search(r"float3\[\] extent = (.+)", layer)
                self.assertIsNotNone(extent)
                self.assertEqual(ast.literal_eval(extent[1]),
                                 [(-w / 2000, 0, -d / 2000), (w / 2000, h / 1000, d / 2000)])

    def test_legacy_links_and_expired_selections(self):
        for index, sku in enumerate(("CHAIR-003", "DESK-001", "BED-003", "WARDROBE-001")):
            with self.subTest(index=index):
                self.assertEqual(self.open_sample(f"/sample/{index}"), self.open_sample("/sample/" + sku))
        old = self.open_sample("/sample/CHAIR-001")
        self.now += LIFETIME + 1
        self.assertEqual(self.get(old)[0], 404)
        replacement = self.open_sample("/sample/CHAIR-001")
        self.assertNotEqual(old, replacement)
        self.body(replacement)
        self.assertEqual(self.get("/sample/CHAIR-999")[0], 404)


if __name__ == "__main__":
    unittest.main()
