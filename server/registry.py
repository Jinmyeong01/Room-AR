#!/usr/bin/env python3
"""Local Room-AR seller registry and buyer lookup HTTP service."""
import argparse
from functools import partial
import hashlib
import hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import ipaddress
import json
import logging
import os
from pathlib import Path
import re
import secrets
import threading

import buyer_models
import seller_inquiries
from urllib.parse import parse_qs, urlsplit

from registry_store import Conflict, MAX_MESH, NotFound, Registry
from phone_ar import Handoffs, PhoneError, handle_ar, loopback_request, phone_origin, serve_model
from trellis_jobs import GenerationQueue, MAX_PHOTO, PHOTO_TYPES, configuration


class HttpError(Exception):
    def __init__(self, status, message):
        super().__init__(message)
        self.status = status


class Handler(BaseHTTPRequestHandler):
    server_version = "RoomAR/1"
    timeout = 20

    def __init__(self, *args, store, seller_token, **kwargs):
        self.store = store
        self.seller_token = seller_token.encode()
        super().__init__(*args, **kwargs)

    def log_request(self, code="-", size="-"):
        # Incoming links can contain query parameters private to the buyer.
        route = self.path.partition("?")[0]
        logging.info("%s %s %s", self.command, "/ar/<link>" if route.startswith("/ar/") else route, code)

    def _send(self, status, content_type, body, extra_headers=None):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        for name, value in (extra_headers or {}).items():
            self.send_header(name, value)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def _json(self, obj, status=200):
        self._send(status, "application/json; charset=utf-8",
                   json.dumps(obj, ensure_ascii=False, allow_nan=False).encode())

    def _body(self, limit, types):
        if self.headers.get_content_type() not in types:
            raise HttpError(415, "Unsupported content type")
        value = self.headers.get("Content-Length", "")
        if not re.fullmatch(r"[0-9]{1,12}", value):
            raise HttpError(411, "Content-Length required")
        length = int(value)
        if length > limit:
            raise HttpError(413, "The file is too large")
        data = self.rfile.read(length)
        if len(data) != length:
            raise ValueError("Incomplete request body")
        return data

    def _data(self):
        try:
            value = json.loads(self._body(128 * 1024, {"application/json"}))
        except (UnicodeDecodeError, json.JSONDecodeError, RecursionError):
            raise ValueError("Invalid JSON") from None
        if not isinstance(value, dict):
            raise ValueError("Expected a JSON object")
        return value

    def _auth(self):
        auth = self.headers.get("Authorization", "")
        if not auth.startswith("Bearer ") or not hmac.compare_digest(auth[7:].encode(), self.seller_token):
            raise HttpError(401, "Seller token required")

    def _quicklook(self, product_id, query):
        versions = parse_qs(query, keep_blank_values=True, max_num_fields=8).get("v", [None])
        if len(versions) != 1 or (versions[0] is not None and not re.fullmatch(r"[1-9][0-9]{0,9}", versions[0])):
            raise ValueError("Invalid product version")
        archive = self.store.quicklook(product_id, versions[0])
        return serve_model(self, archive)

    def _route(self):
        parts = urlsplit(self.path)
        route = parts.path
        if getattr(self.server, "developer_only", False) and route not in ("/developer", "/buyer/mesh-preview.js") and not route.startswith("/api/developer/"):
            raise NotFound("Unknown route")
        if (route.startswith("/api/ar/") or route.startswith("/ar/")) and handle_ar(self, route):
            return
        if buyer_models.handle(self, route, parts.query):
            return
        if route.startswith("/api/developer/seller-inquiries"):
            buyer_models.require_developer(self)
            return seller_inquiries.developer(self, route)
        quicklook = re.fullmatch(r"/api/products/(reg-[a-f0-9]{32})/model\.usdz", route)
        if quicklook and self.command in ("GET", "HEAD"):
            return self._quicklook(quicklook[1], parts.query)
        if getattr(self.server, "loopback_seller_only", False) and (
                route == "/seller" or route.startswith("/api/seller/")) and not loopback_request(self):
            raise HttpError(403, "판매자 화면은 Mac에서 127.0.0.1 주소로 열어 주세요.")
        if self.command == "GET":
            if route == "/":
                return self._send(200, "text/html; charset=utf-8", Path(__file__).with_name("roles.html").read_bytes())
            if route == "/buyer":
                from seller_source import SAMPLES
                samples = [{"name":row["snapshot"]["name"],"source":row["source"]} for row in json.loads(SAMPLES.read_text())["products"]]
                page = Path(__file__).with_name("buyer.html").read_text().replace("__ROOM_AR_EXAMPLES__", json.dumps(samples,ensure_ascii=True).replace("<",'\\u003c'))
                return self._send(200, "text/html; charset=utf-8", page.encode())
            if route == "/seller":
                from seller_web import HTML
                return self._send(200, "text/html; charset=utf-8", HTML.encode())
            if route == "/api/products":
                query = parse_qs(parts.query, max_num_fields=2)
                return self._json(self.store.catalog_page(query.get("type", [""])[0], query.get("after", [""])[0]))
            if route == "/api/products/resolve":
                urls = parse_qs(parts.query, max_num_fields=16).get("url")
                if not urls or len(urls) != 1:
                    raise ValueError("One product URL is required")
                return self._json(self.store.resolve(urls[0]))
            mesh = re.fullmatch(r"/api/meshes/([a-f0-9]{64})", route)
            if mesh:
                return self._send(200, "application/octet-stream", self.store.mesh(mesh[1]))

        if self.command == "POST":
            if route == "/api/requests":
                return self._json(self.store.request(self._data()))
            if route == "/api/floorplans/analyze":
                from floorplan_service import analyze_image
                image = self._body(8 * 1024**2, {"image/png", "image/jpeg", "application/octet-stream"})
                return self._json(analyze_image(image))

        if route.startswith("/api/seller/"):
            self._auth()
            private_route = re.match(r"/api/seller/(?:drafts|demo-mesh)/([a-f0-9]{32})(?:/|$)",route)
            if private_route:
                self.store.ensure_seller_draft(private_route[1])
            inquiry = re.fullmatch(r"/api/seller/drafts/([a-f0-9]{32})/inquiries", route)
            if inquiry:
                return seller_inquiries.seller(self, inquiry[1])
            if self.command == "GET" and route == "/api/seller/requests":
                return self._json(self.store.requests())
            if self.command == "GET" and route == "/api/seller/drafts":
                return self._json(self.store.drafts())
            if self.command == "POST" and route == "/api/seller/inspect":
                from seller_source import inspect_product
                return self._json(inspect_product(self._data().get("url")))
            if self.command == "POST" and route == "/api/seller/drafts":
                return self._json(self.store.draft(self._data()), 201)
            if self.command == "GET" and route == "/api/seller/generation/config":
                try:
                    configuration()
                except (ValueError, RuntimeError) as exc:
                    return self._json({"configured": False, "message": str(exc)})
                return self._json({"configured": True, "message": "사진을 등록하면 TRELLIS로 모델을 생성합니다."})
            generation = re.fullmatch(r"/api/seller/drafts/([a-f0-9]{32})/generation(/photo)?", route)
            if generation:
                draft_id, photo_route = generation.groups()
                queue = self.server.generations
                if self.command == "GET":
                    if photo_route:
                        content_type, photo, digest = queue.photo(draft_id)
                        return self._send(200, content_type, photo, {"ETag": f'"{digest}"'})
                    return self._json(queue.status(draft_id))
                if self.command == "POST" and not photo_route:
                    mime = self.headers.get_content_type()
                    if mime == "application/json":
                        from seller_source import download_product_photo
                        draft = self.store.draft_info(draft_id)
                        if draft["state"] == "approved":
                            raise Conflict("공개한 상품은 새 초안을 만들어 주세요.")
                        data, mime = download_product_photo(draft, self._data().get("photoUrl"), MAX_PHOTO, PHOTO_TYPES)
                    else:
                        data = self._body(MAX_PHOTO, PHOTO_TYPES)
                    return self._json(queue.submit(draft_id, data, mime), 202)
            demo = re.fullmatch(r"/api/seller/demo-mesh/([a-f0-9]{32})", route)
            if demo and self.command == "POST":
                from demo_mesh import mesh_for_draft
                raw = mesh_for_draft(self.store.draft_info(demo[1]))
                return self._json(self.store.put_mesh(demo[1], raw))
            info = re.fullmatch(r"/api/seller/drafts/([a-f0-9]{32})", route)
            if info and self.command == "GET":
                return self._json(self.store.draft_info(info[1]))
            draft = re.fullmatch(r"/api/seller/drafts/([a-f0-9]{32})/(mesh|approve|presentation)", route)
            if draft:
                draft_id, action = draft.groups()
                if self.command == "GET" and action == "mesh":
                    mesh = self.store.draft_mesh(draft_id)
                    digest = hashlib.sha256(mesh).hexdigest()
                    return self._send(200, "application/octet-stream", mesh, {"ETag": f'"{digest}"'})
                if self.command == "PUT" and action == "mesh":
                    data = self._body(MAX_MESH, {"application/octet-stream"})
                    return self._json(self.store.put_mesh(draft_id, data, self.headers.get("X-Expected-Mesh")))
                if self.command == "POST" and action in ("approve", "presentation"):
                    data = self._data()
                    digest = data.get("visualMeshSha256")
                    if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-f]{64}", digest):
                        raise ValueError("검토한 모델을 다시 열고 수락해 주세요.")
                    if action == "presentation":
                        return self._json(self.store.update_presentation(draft_id, digest, data.get("version"), data))
                    return self._json(self.store.approve(draft_id, digest, data))

        raise NotFound("Unknown route")

    def handle_request(self):
        try:
            # Local-only default. Reject cross-origin writes from untrusted web pages.
            origin = self.headers.get("Origin")
            if origin and urlsplit(origin).netloc.lower() != self.headers.get("Host", "").lower():
                raise HttpError(403, "Cross-origin requests are not allowed")
            if self.server.server_address[0] in ("127.0.0.1", "::1"):
                host = urlsplit("//" + self.headers.get("Host", "")).hostname
                if host not in ("127.0.0.1", "::1", "localhost"):
                    raise HttpError(403, "Invalid local Host header")
            self._route()
        except (BrokenPipeError, ConnectionResetError):
            return
        except (ValueError, HttpError, RuntimeError) as e:
            if isinstance(e, (HttpError, PhoneError)):
                status = e.status
            elif isinstance(e, NotFound):
                status = 404
            elif isinstance(e, Conflict):
                status = 409
            elif isinstance(e, RuntimeError):
                status = 503
            else:
                status = 400
            self._json({"error": str(e)}, status)
        except Exception:
            logging.exception("Registry request failed")
            self._json({"error": "Registry operation failed"}, 500)

    do_HEAD = do_GET = do_POST = do_PUT = handle_request


class RegistryServer(ThreadingHTTPServer):
    generations = None
    buyer_phone_relay = None

    def server_close(self):
        if self.buyer_phone_relay is not None:
            self.buyer_phone_relay.shutdown()
            self.buyer_phone_relay.server_close()
            self.buyer_phone_relay = None
        if self.generations is not None:
            self.generations.close()
        super().server_close()


def make_server(host, port, db, token, public_base_url=None, *, developer_only=False, authorize_inference=None):
    store = Registry(db)
    factory = partial(Handler, store=store, seller_token=token)
    server = RegistryServer((host, port), factory)
    try:
        server.developer_token = os.environ.get("ROOM_AR_DEVELOPER_TOKEN", "")
        server.developer_only = developer_only
        server.generations = GenerationQueue(store, start_worker=not developer_only, authorize_inference=authorize_inference)
        server.handoffs = Handoffs()
        server.phone_lock = threading.Lock()
        if public_base_url:
            server.phone_base_url = phone_origin(host, server.server_port, public_base_url)
        return server
    except Exception:
        server.server_close()
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--db", type=Path, default=Path(__file__).resolve().parent / ".local/registry.sqlite3")
    args = parser.parse_args()
    token = os.environ.get("ROOM_AR_SELLER_TOKEN") or secrets.token_urlsafe(32)
    if len(token) < 16:
        parser.error("ROOM_AR_SELLER_TOKEN must contain at least 16 characters")
    if not ipaddress.ip_address(args.host).is_loopback and "ROOM_AR_SELLER_TOKEN" not in os.environ:
        parser.error("Set ROOM_AR_SELLER_TOKEN before binding to a LAN address")
    server = make_server(args.host, args.port, args.db, token)
    print(f"Room-AR registry: http://{args.host}:{server.server_port}/seller", flush=True)
    if "ROOM_AR_SELLER_TOKEN" not in os.environ:
        print(f"Local seller token: {token}", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
