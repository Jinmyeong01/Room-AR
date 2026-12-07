"""Export the Unity QR catalog as a standalone HTTPS-ready AR gallery."""
import argparse
from html import escape
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import re
from tempfile import TemporaryDirectory
from urllib.parse import urlsplit

from phone_demo import ROOT, STYLE, SampleSessions
from phone_ar import Handoffs, StandaloneHandler, credit_disclosure, serve_model


def gallery_page(records):
    groups = {}
    for product in records:
        groups.setdefault(product["type"], []).append(product)
    navigation = []
    sections = []
    for i, (category, products) in enumerate(groups.items()):
        label = f'{escape(category)} {len(products)}종'
        navigation.append(f'<a href="#group-{i}">{label}</a>')
        cards = []
        for product in products:
            folder = product["id"]
            name = escape(product["name"])
            width, depth, height = (product[k] for k in ("widthMm", "depthMm", "heightMm"))
            # Safari recognizes an AR Quick Look link by its first child image.
            quicklook_icon = ('<img alt="" width="16" height="16" '
                              'src="data:image/svg+xml,%3Csvg xmlns=%27http://www.w3.org/2000/svg%27 '
                              'viewBox=%270 0 16 16%27%3E%3Cpath fill=%27none%27 stroke=%27white%27 '
                              'd=%27m1 4 7-3 7 3v8l-7 3-7-3z M1 4l7 4 7-4 M8 8v7%27/%3E%3C/svg%3E">')
            cards.append(f'<article><h3>{name}</h3><p>폭 {width} × 깊이 {depth} × 높이 {height} mm</p>'
                         f'<a class="action" rel="ar" href="{folder}/model.usdz#allowsContentScaling=0">'
                         f'{quicklook_icon}iPhone에서 배치</a> '
                         f'<a class="action android" href="{folder}/android.html">Android에서 배치</a>{credit_disclosure(product["modelCredit"])}</article>')
        sections.append(f'<section id="group-{i}"><h2>{label}</h2>{"".join(cards)}</section>')
    return ('<!doctype html><html lang="ko"><meta charset="utf-8">'
            '<meta name="viewport" content="width=device-width,initial-scale=1"><meta name="robots" content="noindex,nofollow">'
            '<title>Room-AR · 내 방에 가구 놓기</title><style>' + STYLE +
            'article+article{border-top:1px solid #d2d9d1;margin-top:16px;padding-top:12px}h3{margin:6px 0}'
            'a.action{gap:7px}.action.android{background:#dfece4;color:#16583e}nav{line-height:2.3}</style>'
            f'<main><h1>내 방에 가구 놓기</h1><p>가구 {len(records)}종 중 한 개를 선택하세요. '
            'iPhone은 Safari에서 열고 방향 고정을 해제한 뒤 휴대폰을 돌려 보세요. Android는 Chrome에서 카메라 화면 방향을 선택하세요.</p>'
            '<nav aria-label="가구 종류">' + ' · '.join(navigation) + '</nav>' + ''.join(sections) + '<footer><a href="FurnitureDesignNotices.txt">공개 디자인 원작자와 라이선스 전문</a></footer></main></html>')


def export_gallery(destination):
    if destination.exists():
        raise ValueError(f'이미 존재하는 경로입니다. 새 폴더 이름을 지정하세요: {destination}')
    destination.parent.mkdir(parents=True, exist_ok=True)
    sessions = SampleSessions(Handoffs())
    android_page = (ROOT / "server/android_ar.html").read_bytes()
    with TemporaryDirectory(dir=destination.parent) as staging:
        root = Path(staging) / "gallery"
        root.mkdir()
        for product_id, record in sessions.records.items():
            if not re.fullmatch(r'[A-Za-z0-9_-]+', product_id):
                raise ValueError(f'지원하지 않는 가구 ID: {product_id}')
            session = sessions.handoffs.get(sessions.token(product_id))
            folder = root / product_id
            folder.mkdir()
            (folder / "model.usdz").write_bytes(session.package)
            (folder / "mesh.rmv").write_bytes(session.mesh)
            (folder / "model.glb").write_bytes(session.glb)
            (folder / "android.html").write_bytes(android_page)
            details = {key: record[key] for key in ("name", "widthMm", "depthMm", "heightMm", "modelCredit")}
            if session.colors:
                details["appearance"] = session.colors
            (folder / "details.json").write_text(json.dumps(details, ensure_ascii=False), encoding="utf-8")
        notices = ROOT / "app/Assets/StreamingAssets/FurnitureDesignNotices.txt"
        (root / notices.name).write_bytes(notices.read_bytes())
        (root / "index.html").write_text(gallery_page(sessions.records.values()), encoding="utf-8")
        root.rename(destination)
    return len(sessions.records)


class GalleryHandler(StandaloneHandler):
    def do_GET(self):
        path = urlsplit(self.path).path
        file = self.server.pages.get('/index.html' if path == '/' else path)
        if file is None:
            self.send_error(404)
            return
        content = file.read_bytes()
        if file.suffix == ".usdz":
            serve_model(self, content)
        else:
            mime = {".html": "text/html; charset=utf-8", ".json": "application/json", ".rmv": "application/octet-stream",
                    ".glb": "model/gltf-binary", ".txt": "text/plain; charset=utf-8"}
            self._send(200, mime[file.suffix], content)

    do_HEAD = do_GET

    def do_POST(self):
        self.send_error(405)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("destination", type=Path, help="새 정적 갤러리 폴더")
    parser.add_argument("--serve", action="store_true", help="생성한 가구 파일만 로컬에서 제공")
    parser.add_argument("--port", type=int, default=0)
    args = parser.parse_args()
    try:
        total = export_gallery(args.destination)
    except (OSError, ValueError) as exc:
        parser.exit(1, f'{exc}\n')
    print(f'{total}종 갤러리 생성: {args.destination}', flush=True)
    if args.serve:
        with ThreadingHTTPServer(("127.0.0.1", args.port), GalleryHandler) as server:
            server.pages = {'/' + file.relative_to(args.destination).as_posix(): file
                            for file in args.destination.rglob("*") if file.is_file()}
            print(f'http://127.0.0.1:{server.server_port}/', flush=True)
            try:
                server.serve_forever()
            except KeyboardInterrupt:
                pass


if __name__ == "__main__":
    main()
