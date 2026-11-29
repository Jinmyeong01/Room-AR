"""Choose a model from the Unity furniture catalog and open it on a phone."""
import argparse
from base64 import b64encode
import hashlib
from html import escape
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import re
from secrets import token_urlsafe
import sys
import threading
import webbrowser
from urllib.parse import quote, unquote, urlsplit
from urllib.request import ProxyHandler, build_opener

ROOT = Path(__file__).resolve().parents[1]
HELPERS = ROOT / "app/Tools/phone-ar"
sys.path.insert(0, str(ROOT / "server"))
sys.path.insert(0, str(HELPERS))
from android_usb import connect
from phone_ar import Handoffs, PhoneError, StandaloneHandler, credit_disclosure, current_phone_origin
from phone_qr import qr_png

PORT = 8766
CATALOG_VERSION = 3
# Previously printed links used the position of each item in the four-item demo.
LEGACY_SAMPLE_IDS = {"0": "CHAIR-003", "1": "DESK-001", "2": "BED-003", "3": "WARDROBE-001"}
STYLE = """*{box-sizing:border-box}body{margin:0;background:#f8f8f5;color:#163328;font:17px/1.55 system-ui,sans-serif}main{max-width:680px;margin:3vh auto;padding:16px 22px 48px}h1{font-size:1.7rem}h2{font-size:1.2rem;margin:0 0 6px}section{background:white;padding:18px;border:1px solid #d2d9d1;border-radius:12px;margin-top:14px}a{color:#16583e;text-underline-offset:3px;overflow-wrap:anywhere}a.action{display:inline-flex;align-items:center;padding:10px 15px;background:#196148;color:white;border-radius:8px;text-decoration:none;margin-top:8px}p{margin:8px 0}.code{width:180px;height:180px;display:block}code{overflow-wrap:anywhere}"""


def page(title, content):
    return ('<!doctype html><html lang="ko"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
            + '<title>' + title + '</title><style>' + STYLE + '</style><main><h1>' + title + '</h1>' + content + '</main></html>').encode()


class SampleSessions:
    def __init__(self, handoffs):
        self.handoffs = handoffs
        resources = ROOT / "app/Assets/Resources"
        rows = json.loads((resources / "FurnitureCatalog.json").read_text(encoding="utf-8"))["products"]
        self.records = {}
        self.tokens = {}
        self.lock = threading.Lock()
        for row in rows:
            mesh = row.get("visualMesh")
            if not mesh:
                continue
            product_id = row["id"]
            if product_id in self.records:
                raise ValueError(f"중복된 가구 ID입니다: {product_id}")
            raw = (resources / (mesh + ".bytes")).read_bytes()
            if hashlib.sha256(raw).hexdigest() != row["visualMeshSha256"]:
                raise ValueError(f"{product_id}의 메시가 Unity 카탈로그와 일치하지 않습니다.")
            record = {k: row[k] for k in ("id", "name", "type", "widthMm", "depthMm", "heightMm")}
            if row.get("visualHeightMm", 0) > 0:
                record["heightMm"] = row["visualHeightMm"]
            record["modelCredit"] = row.get("modelCredit", "")
            record["meshBase64"] = b64encode(raw).decode("ascii")
            self.records[product_id] = record

    def token(self, product_id):
        with self.lock:
            token = self.tokens.get(product_id)
            if token:
                try:
                    self.handoffs.get(token)
                    return token
                except PhoneError:
                    pass
            token = self.handoffs.create(self.records[product_id])
            self.tokens[product_id] = token
            return token


def mobile(samples):
    categories = {}
    for sample in samples.records.values():
        categories.setdefault(sample["type"], []).append(sample)
    links, sections = [], []
    for i, (category, products) in enumerate(categories.items()):
        label = f"{escape(category)} {len(products)}종"
        links.append(f'<a href="#category-{i}">{label}</a>')
        cards = []
        for product in products:
            name = escape(product["name"])
            href = "/sample/" + quote(product["id"], safe="")
            cards.append(f'<article><h3>{name}</h3><p>폭 {product["widthMm"]} × 깊이 {product["depthMm"]} × 높이 {product["heightMm"]} mm</p>'
                         f'<a class="action" href="{href}" aria-label="{name} AR로 보기">AR로 보기</a>{credit_disclosure(product["modelCredit"])}</article>')
        sections.append(f'<section id="category-{i}"><h2>{label}</h2>{"".join(cards)}</section>')
    content = (f'<p>총 {len(samples.records)}종 중 한 개를 선택해 실제 공간에 놓아 보세요.</p>'
               + '<nav aria-label="가구 종류">' + " · ".join(links) + "</nav>" + "".join(sections))
    return page("카메라로 배치할 가구 선택", content)


def local_instructions(origin, port):
    usb = f"http://127.0.0.1:{port}/samples"
    if origin:
        url = origin + "/samples"
        wifi = f'<img class="code" src="/qr/wifi" alt="휴대폰 Wi-Fi 연결 QR"><a href="{url}">{url}</a>'
    else:
        wifi = "<p>Mac을 Wi-Fi에 연결한 뒤 이 페이지를 새로고침해 주세요.</p>"
    has_android_app = any((ROOT / "server" / name).is_file() for name in ("Room-AR-Camera-Demo.apk", "Room-AR-Android.apk"))
    wifi_title = "iPhone · Android Wi-Fi" if has_android_app else "iPhone · Wi-Fi"
    android_help = "<p><b>Android</b> · 같은 QR을 Chrome으로 열고 가구를 선택하세요. 첫 실행은 안내에 따라 전용 앱을 설치하고 가구 화면으로 돌아와 Android 카메라 AR을 여세요.</p>" if has_android_app else ""
    return page("휴대폰 카메라 AR", f"""
<section><h2>{wifi_title}</h2><p>Mac과 휴대폰을 같은 Wi-Fi에 연결하고 기본 카메라로 아래 QR을 읽으세요. Wi-Fi가 바뀌었거나 연결이 끊겼다면 <a href="/">현재 주소로 QR 새로고침</a>을 누른 뒤 다시 스캔하세요.</p>
<p><b>iPhone</b> · Safari에서 가구를 선택하고 ‘iPhone에서 실제 공간에 놓기’를 누른 뒤 실내 바닥을 천천히 비춥니다.</p>{android_help}{wifi}</section>
<section><h2>Android · USB</h2><p>ARCore 지원 기기에서 Google Play AR 서비스와 Chrome을 준비하세요. USB 디버깅을 켜고 Mac 연결을 허용합니다.</p>
<p>Mac에서 <b>Android_USB_AR_실행.command</b>를 열면 설치된 adb로 Chrome을 실행합니다.</p>
<p>직접 연결하려면 Mac Chrome에서 <code>chrome://inspect/#devices</code>를 열고 <b>Port forwarding</b>에 기기 포트 <b>{port}</b>와 <b>localhost:{port}</b>를 추가한 뒤 <b>Enable port forwarding</b>을 선택하세요.</p>
<p>USB 연결 후 휴대폰 Chrome에 주소를 입력하거나 아래 QR을 스캔하세요. 가구를 선택하고 Android 카메라 AR을 누르세요.</p><img class="code" src="/qr/usb" alt="Android USB 연결 QR"><code>{usb}</code></section>""")


class SampleHandler(StandaloneHandler):
    def dispatch(self):
        path = urlsplit(self.path).path
        if self.command in ("GET","HEAD"):
            if path == "/api/samples/status":
                self._json({"service":"room-ar-samples-v1", "dynamicWifi":True,
                            "catalogVersion":CATALOG_VERSION, "modelCount":len(self.server.samples.records)})
                return
            if path == "/":
                self._send(200, "text/html; charset=utf-8", local_instructions(current_phone_origin(self.server), self.server.server_port))
                return
            if path == "/samples":
                self._send(200, "text/html; charset=utf-8", mobile(self.server.samples))
                return
            match = re.fullmatch(r"/sample/([^/]+)", path)
            if match:
                key = unquote(match[1])
                product_id = LEGACY_SAMPLE_IDS.get(key, key)
                if product_id not in self.server.samples.records:
                    self._json({"error":"카탈로그에 없는 가구입니다."}, 404)
                    return
                try:
                    token = self.server.samples.token(product_id)
                except PhoneError as error:
                    self._json({"error":str(error)},error.status)
                    return
                self._send(303, "text/plain", b"", {"Location":"/ar/"+token})
                return
            if path in ("/qr/wifi","/qr/usb"):
                origin = current_phone_origin(self.server) if path == "/qr/wifi" else f"http://127.0.0.1:{self.server.server_port}"
                raw = qr_png(origin + "/samples") if origin else None
                self._send(200 if raw else 404, "image/png", raw or b"")
                return
        super().dispatch()

    do_GET = do_HEAD = dispatch


def existing(port):
    try:
        opener = build_opener(ProxyHandler({}))
        with opener.open(f"http://127.0.0.1:{port}/api/samples/status", timeout=1) as response:
            info = json.load(response)
            if info.get("service") == "room-ar-samples-v1":
                return "current" if info.get("catalogVersion") == CATALOG_VERSION else "legacy"
            return None
    except (OSError,ValueError):
        return False


def open_links(port, usb, launch_browser):
    if launch_browser:
        webbrowser.open(f"http://127.0.0.1:{port}/")
    if usb:
        try:
            connect(f"http://127.0.0.1:{port}/samples")
            print("Android Chrome에서 가구를 선택해 주세요.",flush=True)
        except (RuntimeError, ValueError) as error:
            print(str(error),flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port",type=int,default=PORT)
    parser.add_argument("--usb",action="store_true")
    parser.add_argument("--no-open",action="store_true")
    args = parser.parse_args()
    if not 0 < args.port <= 65535: parser.error("서버 포트를 확인해 주세요.")
    port = args.port
    active = existing(port)
    if active == "legacy" and port < 65535:
        port += 1
        active = existing(port)
    if active == "current":
        open_links(port, args.usb, not args.no_open)
        return
    try:
        server = ThreadingHTTPServer(("0.0.0.0",0 if active == "legacy" else port),SampleHandler)
    except OSError:
        parser.exit(1, "서버 포트를 사용할 수 없습니다. 다른 데모 창이 열려 있는지 확인하고 --port로 다른 포트를 지정하세요.\n")
    with server:
        server.handoffs = Handoffs()
        server.handoff_key = token_urlsafe(32)  # Embedded samples only; no unauthenticated arbitrary uploads.
        server.samples = SampleSessions(server.handoffs)
        origin = current_phone_origin(server)
        print(f"Mac 연결 안내와 QR  http://127.0.0.1:{server.server_port}/",flush=True)
        if origin:
            print(f"휴대폰 Wi-Fi  {origin}/samples",flush=True)
        print(f"Android USB Chrome  http://127.0.0.1:{server.server_port}/samples\n이 창을 열어 두세요. 종료하려면 Control+C를 누르세요.",flush=True)
        open_links(server.server_port,args.usb,not args.no_open)
        try: server.serve_forever()
        except KeyboardInterrupt: pass


if __name__ == "__main__":
    main()
