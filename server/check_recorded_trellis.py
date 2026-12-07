"""Replay one recorded school GPU result through an isolated Room-AR registry and phone handoff.

Usage: python check_recorded_trellis.py --experiment trellis-commercial-20261119
    --collection photogrammetry-20261119 --output /path/to/new/evidence
Uses the existing CPU conversion dependencies. No GPU inference or public server is started.
"""
import argparse
import base64
from contextlib import closing
import hashlib
import http.client
import io
import json
from pathlib import Path
import secrets
import socket
import struct
import tempfile
import threading
from types import SimpleNamespace
from urllib.parse import urlencode, urlsplit
import zipfile

import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageOps

from phone_ar import Handoffs
from prepare_trellis_mesh import convert
from registry import Handler
from registry_store import Registry
from seller_worker import MODEL, REVISION, RUNNER_HASH, PORTABLE_RUNNER_HASH, load, save, sha, verified

PRODUCT = "DESK-001"
VARIANT = "sam25"
VIEW = "view_01"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def recorded_inputs(experiment, collection):
    product = next(p for p in load(collection / "manifest.json") if p["id"] == PRODUCT)
    photo = next(p for p in load(collection / "highres_manifest.json") if (p["product"], p["view"]) == (PRODUCT, VIEW))
    source_image = next(p for p in product["source"]["images"] if p["view_id"] == VIEW)
    inputs = load(experiment / "inputs.json")
    entry = next(p for p in inputs["records"] if (p["product"], p["view"]) == (PRODUCT, VIEW))
    result_dir = experiment / "clean_results" / VARIANT / PRODUCT
    result = load(result_dir / "result.json")
    require(result["product"] == PRODUCT and result["variant"]["id"] == VARIANT and result["status"] == "completed", "Wrong recorded case")
    require(result["views"] == [VIEW] and result["input_hashes"] == [entry["prepared_sha256"]], "GPU input mismatch")
    require(source_image["url"] == photo["source_url"] and photo["sha256"] == entry["source_photo_sha256"], "Source photo mismatch")
    raw_photo = verified(collection / "inputs_highres" / PRODUCT / (VIEW + ".jpg"), photo["sha256"])
    verified(experiment / entry["image"], entry["prepared_sha256"])
    glb = verified(result_dir / "raw_model.glb", result["mesh_sha256"])
    batch = load(experiment / "clean_results/run_1795079204.json")
    require(batch["model_id"] == MODEL and batch["model_revision"] == REVISION and batch["runner_sha256"] in (RUNNER_HASH, PORTABLE_RUNNER_HASH), "Unrecognized model or GPU runner")
    require(dict(product=PRODUCT, variant=VARIANT, status="completed") in batch["results"], "No completed run in batch record")
    lines = (experiment / "logs/831/stdout.log").read_text().splitlines()
    logged = [json.loads(line[7:]) for line in lines if line.startswith("RESULT ")]
    require(any(row["product"] == PRODUCT and row["variant"] == result["variant"] and row["status"] == "completed"
                and row["faces"] == result["faces"] and row["inference_seconds"] == result["inference_seconds"] for row in logged), "GPU job 831 log mismatch")
    return product, photo, raw_photo, glb, result, batch


class IsolatedRegistry:
    """Use actual HTTP request handling on paired local sockets, without a listening port."""
    def __init__(self, database):
        self.store = Registry(database)
        self.token = secrets.token_hex(24)
        self.server = SimpleNamespace(server_address=("127.0.0.1", 8765), server_port=8765,
                                      allow_usb_only=True, handoffs=Handoffs())

    def request(self, method, path, data=None, *, seller=False, expected=200, extra=None):
        headers = dict(extra or {})
        if seller:
            headers["Authorization"] = "Bearer " + self.token
        if data is not None:
            if isinstance(data, bytes):
                headers["Content-Type"] = "application/octet-stream"
            else:
                data = json.dumps(data).encode()
                headers["Content-Type"] = "application/json"
        left, right = socket.socketpair()
        def serve():
            with right:
                Handler(right, ("127.0.0.1", 0), self.server, store=self.store, seller_token=self.token)
        worker = threading.Thread(target=serve)
        worker.start()
        with closing(http.client.HTTPConnection("127.0.0.1", 8765, timeout=30)) as conn:
            conn.sock = left
            conn.request(method, path, body=data, headers=headers)
            with conn.getresponse() as response:
                body = response.read()
                require(response.status == expected, f"{method} {path}: HTTP {response.status}, expected {expected}")
                result = json.loads(body) if response.headers.get_content_type() == "application/json" else body
                response_headers = response.headers
        worker.join()
        return result, response_headers

    def data(self, *args, **kwargs):
        return self.request(*args, **kwargs)[0]


def comparison(photo, vertices, triangles, target):
    image = Image.new("RGB", (1100, 520), "white")
    with Image.open(photo) as src:
        image.paste(ImageOps.contain(src.convert("RGB"), (510, 430)), (22, 64))
    painter = ImageDraw.Draw(image)
    painter.line([(550, 32), (550, 493)], fill="#deddda")
    font_path = next((p for p in ("/System/Library/Fonts/Supplemental/Arial.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf") if Path(p).is_file()), None)
    font = ImageFont.truetype(font_path, 24) if font_path else ImageFont.load_default()
    painter.text((30, 25), "IKEA  /  LINNMON + ADILS", font=font, fill="#22221f")
    painter.text((579, 25), f"TRELLIS  /  {len(triangles):,} triangles", font=font, fill="#22221f")
    # Project the actual buyer download, then paint triangles from far to near.
    eye = np.array([.27, .245, .932])
    eye /= np.linalg.norm(eye)
    right = np.cross([0, 1, 0], eye)
    right /= np.linalg.norm(right)
    up = np.cross(eye, right)
    screen = vertices @ np.array([right, -up, eye]).T
    uv = screen[:, :2]
    scale = min(490 / np.ptp(uv[:, 0]), 390 / np.ptp(uv[:, 1]))
    points = (uv - (uv.max(0) + uv.min(0)) / 2) * scale + [825, 276]
    corners = vertices[triangles]
    normals = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
    normals /= np.maximum(np.linalg.norm(normals, axis=1)[:, None], 1e-12)
    normals[normals @ eye < 0] *= -1
    light = np.array([-.25, .85, .45])
    shades = .55 + .45 * np.maximum(normals @ (light / np.linalg.norm(light)), 0)
    for index in np.argsort(screen[triangles, 2].mean(1)):
        color = tuple((np.array([139, 159, 159]) * shades[index]).astype(int))
        painter.polygon([tuple(p) for p in points[triangles[index]]], fill=color)
    image.save(target, quality=90)


def run(experiment, collection, output, tmp):
    source, photo, original, glb, gpu, batch = recorded_inputs(experiment, collection)
    link = source["source"]["product_url"]
    check = IsolatedRegistry(tmp / "registration.sqlite3")
    inspected = check.data("POST", "/api/seller/inspect", {"url": link}, seller=True)
    keys = ["widthMm", "depthMm", "heightMm"]
    dims = [inspected[key] for key in keys]
    require(dims == [source["public_dimensions_mm"][k] for k in ("width", "depth", "height")] and photo["source_url"] in inspected["photos"], "Seller option differs from the recorded input")
    inspected["measurementSource"] = "snapshot"
    draft = check.data("POST", "/api/seller/drafts", inspected, seller=True, expected=201)
    draft_url = "/api/seller/drafts/" + draft["id"]
    raw_path = tmp / "review.rmv"
    before, after = convert(glb, raw_path, dims)
    require(before == gpu["faces"], "Wrong GPU geometry")
    raw = raw_path.read_bytes()
    digest = hashlib.sha256(raw).hexdigest()
    reply = check.data("PUT", draft_url + "/mesh", raw, seller=True, extra={"X-Expected-Mesh": "none"})
    require(reply["visualMeshSha256"] == digest, "Private developer attachment changed")
    resolve = "/api/products/resolve?" + urlencode({"url": link})
    require(check.data("GET", resolve)["status"] == "unregistered", "Unreviewed draft is visible")
    check.data("GET", "/api/meshes/" + digest, expected=404)
    reviewed, headers = check.request("GET", draft_url + "/mesh", seller=True)
    require(reviewed == raw and headers.get("ETag") == f'"{digest}"', "Review revision mismatch")
    check.data("POST", draft_url + "/approve", {"visualMeshSha256": digest}, seller=True)
    product, = check.data("GET", resolve)["products"]
    require(product["option"] == inspected["option"] and product["visualMeshSha256"] == digest, "Published option mismatch")
    downloaded = check.data("GET", product["meshUrl"])
    require(downloaded == reviewed, "Buyer download differs from review")
    _, count, faces = struct.unpack_from("<4sII", downloaded)
    vertices = np.frombuffer(downloaded, "<f4", count * 3, 12).reshape(-1, 3).astype(float)
    triangles = np.frombuffer(downloaded, "<u4", faces * 3, 12 + 12 * count).reshape(-1, 3)
    extents = np.ptp(vertices, axis=0)[[0, 2, 1]] * 1000
    require(np.allclose(extents, dims, atol=.01) and abs(vertices[:, 1].min()) < .00001, "Wrong metre scale or floor")
    ar, headers = check.request("GET", f"/api/products/{product['id']}/model.usdz?v={product['visualMeshVersion']}")
    require(headers.get_content_type() == "model/vnd.usdz+zip", "Wrong iOS export")
    with zipfile.ZipFile(io.BytesIO(ar)) as package:
        layer = package.read("model.usda")
        require(package.testzip() is None and b"metersPerUnit = 1" in layer, "Invalid USDZ stage")
    body = {**dict(zip(keys, dims)), "name": product["name"], "meshBase64": base64.b64encode(downloaded).decode()}
    handoff = check.data("POST", "/api/ar/handoff", body, expected=201)
    page = urlsplit(handoff["url"]).path
    require(check.data("GET", page + "/qr.png").startswith(b"\x89PNG"), "Missing QR image")
    require(check.data("GET", page + "/mesh.rmv") == downloaded and check.data("GET", page + "/model.usdz") == ar, "Phone handoff geometry mismatch")
    details = check.data("GET", page + "/details.json")
    require([details[key] for key in keys] == dims, "Phone dimensions mismatch")
    output.mkdir(parents=True, exist_ok=True)
    (output / "DESK-001.rmv").write_bytes(downloaded)
    (output / "DESK-001.usdz").write_bytes(ar)
    comparison(original, vertices, triangles, output / "DESK-001-comparison.jpg")
    report = dict(product=PRODUCT, name=product["name"], option=product["option"], sellerDimensionsMm=dims,
                  productUrl=link, photoUrl=photo["source_url"], photoSha256=sha(original), preparedInputSha256=gpu["input_hashes"][0],
                  priorGpu={"date": "2026-11-19", "job": "831", "device": batch["gpu"], "model": MODEL, "revision": REVISION,
                            "variant": gpu["variant"], "inferenceSeconds": gpu["inference_seconds"], "glbSha256": sha(glb),
                            "triangles": before}, review={"triangles": after, "vertices": count, "sha256": digest,
                            "extentsWidthDepthHeightMm": extents.round(3).tolist(), "bytes": len(downloaded)},
                  ar={"usdzSha256": hashlib.sha256(ar).hexdigest(), "usdzBytes": len(ar), "retrievedQrPng": True,
                      "androidHandoffMatchesReviewedMesh": True, "iosHandoffMatchesBuyerUSDZ": True},
                  passed=["private attachment", "buyer blocked before approval", "seller reviewed exact ETag",
                          "approved option resolved", "byte-identical buyer download", "metric size and floor",
                          "iOS USDZ package", "private QR", "phone handoff size and files"],
                  scope="Replayed a previously recorded GPU output through an ephemeral registry. No new inference, public link or physical phone test.")
    save(output / "DESK-001-evidence.json", report)
    print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("experiment", "collection", "output"):
        parser.add_argument("--" + arg, required=True, type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as temp:
        run(args.experiment, args.collection, args.output, Path(temp))
