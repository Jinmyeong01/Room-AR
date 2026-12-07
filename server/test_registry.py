import concurrent.futures
import hashlib
import http.client
import json
from pathlib import Path
import socket
import struct
import tempfile
import threading
import unittest
from types import SimpleNamespace
from io import BytesIO
import urllib.error
import urllib.parse

from registry import Handler, make_server
from registry_store import Conflict, NotFound, Registry, product_link
from seller_source import parse_page


LINK = "https://www.ikea.com/kr/ko/p/example-test-12345678/"
BODY = dict(source=LINK, name="시험 책상", type="책상", option="화이트", widthMm=800,
            depthMm=440, heightMm=720, photos=["https://shop.example/desk.jpg"])


def model(scale=1):
    return (struct.pack("<4sII", b"RMV1", 4, 4)
            + struct.pack("<12f", 0, 0, 0, scale, 0, 0, 0, scale, 0, 0, 0, scale)
            + struct.pack("<12I", 0, 1, 2, 0, 2, 3, 0, 3, 1, 1, 2, 3))


class RegistryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name, "registry.db")
        self.store = Registry(self.path)

    def create(self, **fields):
        return self.store.draft({**BODY, **fields})["id"]

    def test_seller_reads_nested_measurements_but_leaves_conflicting_width_unset(self):
        page = '<script type="application/ld+json">{"@type":"Product","sku":"12345678"}</script>'
        def measurement(name, value):
            return (f'<span class="pipf-measurements-tab__measurement-name">{name}:</span>'
                    f'<span class="pipf-measurements-tab__measurement-value">{value}</span>')
        page += measurement("폭", "4<span>5</span> cm") + measurement("높이", "<strong>80</strong> cm")
        product = parse_page(LINK, page)
        self.assertEqual((product["widthMm"], product["heightMm"]), (450, 800))
        self.assertIsNone(parse_page(LINK, page + measurement("폭", "80 cm"))["widthMm"])

    def test_seller_review_is_not_visible_to_buyer_until_approved(self):
        draft = self.create()
        first = self.store.put_mesh(draft, model())["visualMeshSha256"]
        self.assertEqual(self.store.draft_mesh(draft), model())
        self.assertEqual(self.store.resolve(LINK)["status"], "unregistered")
        with self.assertRaises(NotFound):
            self.store.mesh(first)
        self.store.approve(draft, first)
        self.assertEqual(self.store.resolve(LINK)["products"][0]["widthMm"], BODY["widthMm"])
        self.assertEqual(self.store.mesh(first), model())
        self.assertNotIn("photos", self.store.resolve(LINK)["products"][0])
        with self.assertRaises(Conflict):
            self.store.put_mesh(draft, model(2))

    def test_review_color_and_category_follow_published_version_and_ar_material(self):
        draft = self.create(type="침대", underBedClearanceMm=100)
        sha = self.store.put_mesh(draft, model())["visualMeshSha256"]
        with self.assertRaises(ValueError):
            self.store.approve(draft, sha, {"modelColor": "red"})
        initial = self.store.approve(draft, sha, {"modelColor": "#FF0000", "type": "의자"})
        info = self.store.resolve(LINK)["products"][0]
        self.assertEqual((info["type"], info["modelColor"]), ("의자", "#ff0000"))
        self.assertNotIn("underBedClearanceMm", info)
        product = initial["id"]
        self.assertIn(b"inputs:diffuseColor = (1, 0, 0)", self.store.quicklook(product, "1"))
        with self.assertRaises(Conflict):
            self.store.update_presentation(draft, "x"*64, 1, {"modelColor": "#ffffff"})
        edit = {"type": "침대", "modelColor": "#00FF00"}
        self.assertEqual(self.store.update_presentation(draft, sha, 1, edit)["version"], 2)
        self.assertEqual(self.store.update_presentation(draft, sha, 1, edit)["version"], 2)
        with self.assertRaises(Conflict):
            self.store.update_presentation(draft, sha, 1, {"modelColor": "#ffffff"})
        reopened = Registry(self.path)
        self.assertIn(b"inputs:diffuseColor = (0, 1, 0)", reopened.quicklook(product, "2"))
        self.assertEqual(reopened.draft_info(draft)["modelColor"], "#00ff00")
        self.assertEqual(reopened.resolve(LINK)["products"][0]["visualMeshSha256"], sha)
        with self.assertRaises(Conflict):
            reopened.quicklook(product, "1")
        reopened.update_presentation(draft, sha, 2, {"modelColor": None})
        self.assertNotIn("modelColor", reopened.draft_info(draft))

    def test_optional_dimensions_persist_across_review_and_new_versions(self):
        ident = self.create(type="의자", seatMm=430, seatWidthMm=420, seatDepthMm=410)
        reopened = Registry(self.path)
        self.assertEqual(reopened.draft_info(ident)["seatMm"], 430)
        listed = reopened.drafts()["drafts"][0]
        self.assertEqual((listed["seatWidthMm"], listed["seatDepthMm"]), (420, 410))
        first = reopened.put_mesh(ident, model())["visualMeshSha256"]
        self.assertEqual(reopened.resolve(LINK)["status"], "unregistered")
        reopened.approve(ident, first)
        self.assertEqual(reopened.resolve(LINK)["products"][0]["seatMm"], 430)

        update = self.create(type="의자", seatMm=460)  # Other optional dimensions are unknown this time.
        second = self.store.put_mesh(update, model(2))["visualMeshSha256"]
        self.assertEqual(self.store.resolve(LINK)["products"][0]["seatMm"], 430)
        self.store.approve(update, second)
        product = Registry(self.path).resolve(LINK)["products"][0]
        self.assertEqual((product["seatMm"], product["visualMeshVersion"], product["visualMeshSha256"]),
                         (460, "2", second))
        self.assertNotIn("seatWidthMm", product)
        self.assertNotIn("seatDepthMm", product)

    def test_optional_measurements_accept_exact_envelope_and_omit_unknown(self):
        cases = {
            "의자": {"seatMm": 720, "seatWidthMm": 800, "seatDepthMm": 440},
            "책상": {"topMm": 720, "legMm": 440, "clearanceHeightMm": 720},
            "침대": {"underBedClearanceMm": 720, "drawerWidthMm": 800, "drawerDepthMm": 440, "drawerHeightMm": 720},
            "옷장": {"interiorWidthMm": 800},
        }
        for category, values in cases.items():
            for key, limit in values.items():
                with self.subTest(category=category, key=key):
                    info = self.store.draft_info(self.create(type=category, **{key: limit}))
                    self.assertEqual(info[key], limit)
                    with self.assertRaises(ValueError):
                        self.create(type=category, **{key: limit + 1})
        for unknown in (0, None):
            draft = self.store.draft_info(self.create(type="의자", seatMm=unknown))
            self.assertNotIn("seatMm", draft)
        for value in (-1, "430", 430.5, True):
            with self.subTest(value=value), self.assertRaises(ValueError):
                self.create(type="의자", seatMm=value)
        with self.assertRaises(ValueError):
            self.create(type="침대", seatMm=430)

    def test_multiple_options_and_marketplace_urls_preserve_identity(self):
        for opt in ("화이트", "블랙"):
            ident = self.create(option=opt)
            self.store.put_mesh(ident, model())
            self.store.approve(ident)
        result = self.store.resolve(LINK.replace("www.ikea.com", "ikea.com") + "?utm_source=app")["products"]
        self.assertEqual({p["option"] for p in result}, {"화이트", "블랙"})
        self.assertEqual(len({p["id"] for p in result}), 2)
        self.assertEqual(self.store.resolve(LINK + "?variant=walnut")["products"], [])
        self.assertEqual(self.store.resolve(LINK.replace("/kr/", "/se/"))["products"], [])
        self.assertNotEqual(product_link("https://shop.example/item/1?color=1")[0],
                            product_link("https://shop.example/item/1?color=2")[0])

    def test_public_catalog_pages_all_options_and_moves_updated_category(self):
        ids = set()
        for number in range(51):
            draft = self.create(option=str(number))
            self.store.put_mesh(draft, model())
            ids.add(self.store.approve(draft)["id"])
        first = self.store.catalog_page("책상")
        second = self.store.catalog_page("책상", first["nextCursor"])
        self.assertEqual((len(first["products"]), len(second["products"]), second["nextCursor"]), (50, 1, ""))
        self.assertEqual({p["id"] for p in first["products"] + second["products"]}, ids)
        replacement = self.create(option="0", type="의자")
        self.store.put_mesh(replacement, model())
        self.assertEqual(self.store.catalog_page("의자")["products"], [])
        self.store.approve(replacement)
        moved = self.store.catalog_page("의자")["products"]
        self.assertEqual([(p["option"], p["visualMeshVersion"]) for p in moved], [("0", "2")])
        self.assertEqual(len(self.store.catalog_page("책상")["products"]), 50)

    def test_reapproval_and_concurrent_seller_edits(self):
        a = self.create()
        b = self.create()
        self.store.put_mesh(a, model())
        self.store.put_mesh(b, model(2))
        published = self.store.approve(a)
        self.assertEqual(self.store.approve(a), published)
        with self.assertRaises(Conflict):
            self.store.approve(b)
        c = self.create(name="수정 후")
        self.store.put_mesh(c, model(2))
        self.assertEqual(self.store.resolve(LINK)["products"][0]["name"], BODY["name"])
        with self.assertRaises(Conflict):
            self.store.approve(c, hashlib.sha256(model()).hexdigest())
        self.store.approve(c)
        p = Registry(self.path).resolve(LINK)["products"][0]
        self.assertEqual((p["id"], p["name"], p["visualMeshVersion"]), (published["id"], "수정 후", "2"))
        self.assertEqual(self.store.mesh(hashlib.sha256(model()).hexdigest()), model())

    def test_duplicate_requests_and_clear_at_publication(self):
        def request(i):
            return self.store.request({"url": LINK, "requesterId": f"device_0{i % 2}"})
        with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
            list(pool.map(request, range(8)))
        self.assertEqual(self.store.requests()["requests"], [{"source": LINK, "count": 2}])
        draft = self.create()
        self.store.put_mesh(draft, model())
        self.store.approve(draft)
        self.assertEqual(self.store.requests()["requests"], [])
        with self.assertRaises(Conflict):
            request(0)

    def test_no_publication_before_valid_geometry_and_dimensions(self):
        with self.assertRaises(ValueError):
            self.create(heightMm=0)
        d = self.create()
        with self.assertRaises(Conflict):
            self.store.approve(d)
        for bad in (model()[:-1], model()[:-4] + struct.pack("<I", 600),
                    model()[:12] + struct.pack("<f", float("nan")) + model()[16:]):
            with self.assertRaises(ValueError):
                self.store.put_mesh(d, bad)
        self.assertEqual(self.store.draft_info(d)["visualMeshSha256"], "")


class HttpTests(unittest.TestCase):
    def test_seller_and_buyer_through_http(self):
        token = "local-authorized-demo-token"
        with tempfile.TemporaryDirectory() as tmp:
            db_path = Path(tmp, "test.sqlite3")
            try:
                server = make_server("127.0.0.1", 0, db_path, token)
            except PermissionError:
                # The desktop automation environment may prohibit TCP listen(). Exercise
                # the same stdlib HTTP parser, real socket streams and real handler.
                server = None
            store = Registry(db_path)
            workers = []
            if server:
                listener = threading.Thread(target=server.serve_forever, daemon=True)
                listener.start()
            def api(method, path, data=None, seller=False, extra_headers=None, raw_response=False):
                headers = {"Authorization": "Bearer " + token} if seller else {}
                if isinstance(data, dict):
                    data = json.dumps(data).encode()
                    headers["Content-Type"] = "application/json"
                elif isinstance(data, bytes):
                    headers["Content-Type"] = "application/octet-stream"
                headers.update(extra_headers or {})
                if server:
                    connection = http.client.HTTPConnection("127.0.0.1", server.server_port, timeout=5)
                else:
                    left, right = socket.socketpair()
                    def serve():
                        with right:
                            Handler(right, ("127.0.0.1", 0), SimpleNamespace(server_address=("127.0.0.1", 0)),
                                    store=store, seller_token=token)
                    worker = threading.Thread(target=serve)
                    worker.start()
                    workers.append(worker)
                    connection = http.client.HTTPConnection("127.0.0.1", timeout=5)
                    left.settimeout(5)
                    connection.sock = left
                try:
                    connection.request(method, path, body=data, headers=headers)
                    with connection.getresponse() as response:
                        payload = response.read()
                        if response.status >= 400:
                            raise urllib.error.HTTPError(path, response.status, response.reason, response.headers, BytesIO(payload))
                        if raw_response:
                            return response.status, response.headers, payload
                        return json.loads(payload) if response.headers.get_content_type() == "application/json" else payload
                finally:
                    connection.close()
            try:
                with self.assertRaises(urllib.error.HTTPError) as error:
                    api("POST", "/api/seller/drafts", BODY)
                self.assertEqual(error.exception.code, 401)
                query = "/api/products/resolve?" + urllib.parse.urlencode({"url": LINK})
                category = "/api/products?" + urllib.parse.urlencode({"type": "의자"})
                self.assertEqual(api("GET", query)["status"], "unregistered")
                self.assertEqual(api("POST", "/api/requests", {"url": LINK, "requesterId": "device_xyz"})["count"], 1)
                chair = {**BODY, "type": "의자", "seatMm": 450}
                d = api("POST", "/api/seller/drafts", chair, True)["id"]
                url = "/api/seller/drafts/" + d
                digest = api("PUT", url + "/mesh", model(), True)["visualMeshSha256"]
                _, headers, reviewed = api("GET", url + "/mesh", seller=True, raw_response=True)
                self.assertEqual(reviewed, model())
                self.assertEqual(headers["ETag"], '"' + hashlib.sha256(reviewed).hexdigest() + '"')
                self.assertEqual(api("GET", url, seller=True)["seatMm"], 450)
                self.assertEqual(api("GET", query)["status"], "unregistered")
                self.assertEqual(api("GET", category)["products"], [])
                with self.assertRaises(urllib.error.HTTPError) as error:
                    api("POST", url + "/approve", {}, True)
                self.assertEqual(error.exception.code, 400)
                with self.assertRaises(urllib.error.HTTPError) as error:
                    api("GET", "/api/meshes/" + digest)
                self.assertEqual(error.exception.code, 404)
                # A developer updates the model after the seller viewed the first one.
                replacement = api("PUT", url + "/mesh", model(2), True,
                                  {"X-Expected-Mesh": digest})["visualMeshSha256"]
                with self.assertRaises(urllib.error.HTTPError) as error:
                    api("POST", url + "/approve", {"visualMeshSha256": digest}, True)
                self.assertEqual(error.exception.code, 409)
                self.assertEqual(api("GET", query)["status"], "unregistered")
                _, headers, reviewed = api("GET", url + "/mesh", seller=True, raw_response=True)
                self.assertEqual(headers["ETag"], '"' + hashlib.sha256(reviewed).hexdigest() + '"')
                publish = {"visualMeshSha256": replacement}
                receipt = api("POST", url + "/approve", publish, True)
                self.assertEqual(api("POST", url + "/approve", publish, True), receipt)
                p = api("GET", query)["products"][0]
                self.assertEqual(api("GET", category), {"products": [p], "nextCursor": ""})
                self.assertEqual(api("GET", "/api/products?" + urllib.parse.urlencode({"type": "침대"}))["products"], [])
                self.assertEqual((p["seatMm"], p["visualMeshVersion"]), (450, "1"))
                self.assertEqual(api("GET", p["meshUrl"]), model(2))
                ar = "/api/products/" + p["id"] + "/model.usdz?v=" + p["visualMeshVersion"]
                status, headers, package = api("GET", ar, raw_response=True)
                self.assertEqual((status, headers.get_content_type()), (200, "model/vnd.usdz+zip"))
                self.assertEqual(api("GET", ar, extra_headers={"Range":"bytes=0-3"}, raw_response=True)[0::2],
                                 (206, b"PK\x03\x04"))
                status, hdr, empty = api("HEAD", ar, raw_response=True)
                self.assertEqual((status, int(hdr.get("Content-Length")), empty), (200, len(package), b""))
                with self.assertRaises(urllib.error.HTTPError) as error:
                    api("GET", ar + "0")
                self.assertEqual(error.exception.code, 409)
                self.assertEqual(api("GET", "/api/seller/requests", seller=True)["requests"], [])
            finally:
                if server:
                    server.shutdown()
                    server.server_close()
                    listener.join(timeout=2)
                for worker in workers:
                    worker.join(timeout=2)


if __name__ == "__main__":
    unittest.main()
