"""Share a furniture model or room layout with phones on the local network for one hour."""
import argparse
import base64
import binascii
from collections import OrderedDict
from dataclasses import dataclass
import hmac
import html
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import ipaddress
import json
import os
from pathlib import Path
import re
import secrets
import socket
import subprocess
import sys
import threading
import time
from urllib.parse import quote, urlsplit

from phone_layout import MAX_DETAILS, checked_handoff_layout
from phone_qr import qr_png
from quicklook import package_mesh
from rmv1 import MAX_MESH, checked_mesh

LIFETIME = 3600
CAPACITY = 128 * 1024**2
ANDROID_APK = Path(__file__).with_name('Room-AR-Android.apk')
ANDROID_DEMO_APK = Path(__file__).with_name('Room-AR-Camera-Demo.apk')
MAX_JSON = 4 * ((MAX_MESH + 2) // 3) + MAX_DETAILS


def usable_ip(value):
    try:
        ip = ipaddress.IPv4Address(value)
    except (ipaddress.AddressValueError, TypeError):
        return False
    return not (ip.is_loopback or ip.is_unspecified or ip.is_multicast or ip.is_reserved)


def mac_output(command):
    try:
        p = subprocess.run(command, capture_output=True, text=True, timeout=2)
        return p.stdout.strip() if p.returncode == 0 else ''
    except (OSError, subprocess.TimeoutExpired):
        return ''


def lan_ip():
    # Prefer Wi-Fi (including Macs with a VPN or tethering route). No external network probe.
    if sys.platform == 'darwin':
        ports = mac_output(['/usr/sbin/networksetup', '-listallhardwareports'])
        wifi = re.findall(r'Hardware Port: (?:Wi-Fi|AirPort)\s+Device: (\w+)', ports)
        for interface in dict.fromkeys(wifi + ['en0', 'en1', 'en2']):
            ip = mac_output(['/usr/sbin/ipconfig', 'getifaddr', interface])
            if usable_ip(ip):
                return ip
            # Some noninteractive launches cannot access SystemConfiguration.
            interface_info = mac_output(['/sbin/ifconfig', interface])
            match = re.search(r'\binet (\d+\.\d+\.\d+\.\d+)', interface_info)
            if match and usable_ip(match[1]):
                return match[1]
    # Ask the kernel which source IP it would use on the local network. No datagram is sent.
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
            probe.connect(('224.0.0.251', 5353))
            ip = probe.getsockname()[0]
            if usable_ip(ip):
                return ip
    except OSError:
        pass
    try:
        candidates = socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET, socket.SOCK_STREAM)
    except OSError:
        candidates = []
    return next((record[4][0] for record in candidates if usable_ip(record[4][0])), None)


def phone_origin(bound_host, port, public_base_url=None):
    if bound_host in ('127.0.0.1', '::1', 'localhost'):
        return ''
    if public_base_url:
        parsed = urlsplit(public_base_url)
        if (parsed.scheme != 'http' or not usable_ip(parsed.hostname) or parsed.port != port
                or parsed.username or parsed.password or parsed.path not in ('', '/') or parsed.query or parsed.fragment):
            raise ValueError('휴대폰 주소는 Mac의 Wi-Fi IPv4 주소와 서버 포트로 지정해 주세요.')
        if bound_host not in ('0.0.0.0', parsed.hostname):
            raise ValueError('휴대폰 주소와 서버 수신 주소가 다릅니다.')
        return f'http://{parsed.hostname}:{port}'
    ip = bound_host if usable_ip(bound_host) else lan_ip()
    return f'http://{ip}:{port}' if ip else ''


def current_phone_origin(server, connection=None):
    """Resolve the advertised origin when issuing links so Wi-Fi changes take effect."""
    override = getattr(server, 'phone_base_url', None)
    if override is not None:
        return override
    host, port = server.server_address[:2]
    if host == '0.0.0.0' and connection is not None:
        # A phone may have reached the Mac via another local interface. Use the
        # accepted socket's address, never the client-supplied HTTP Host header.
        local = connection.getsockname()
        if isinstance(local, tuple) and usable_ip(local[0]):
            return phone_origin(local[0], port)
    return phone_origin(host, port)


class PhoneError(ValueError):
    def __init__(self, status, message):
        self.status = status
        super().__init__(message)


@dataclass
class Session:
    name: str
    dims: tuple
    package: bytes
    mesh: bytes
    expires: float
    model_credit: str = ""
    layout: dict = None
    metadata_bytes: int = 0


class Handoffs:
    def __init__(self, clock=time.monotonic):
        self.clock = clock
        self.entries = OrderedDict()
        self.lock = threading.Lock()
        self.converter = threading.BoundedSemaphore(1)
        self.used = 0

    def _remove_first(self):
        _, old = self.entries.popitem(last=False)
        self.used -= len(old.package) + len(old.mesh) + old.metadata_bytes

    def _purge(self):
        while self.entries and next(iter(self.entries.values())).expires <= self.clock():
            self._remove_first()

    def create(self, data):
        if not isinstance(data, dict):
            raise PhoneError(400, '가구 정보를 확인해 주세요.')
        name = data.get('name')
        if not isinstance(name, str) or not 1 <= len(name.strip()) <= 240 or any(ord(c) < 32 for c in name):
            raise PhoneError(400, '가구 이름을 확인해 주세요.')
        dims = tuple(data.get(field) for field in ('widthMm', 'depthMm', 'heightMm'))
        if not all(type(d) is int and 1 <= d <= 100000 for d in dims):
            raise PhoneError(400, '가구의 폭·깊이·높이(mm)를 확인해 주세요.')
        credit = data.get('modelCredit') or ''
        if not isinstance(credit, str) or len(credit) > 32768 or any(ord(c) < 32 for c in credit):
            raise PhoneError(400, '모델 출처 정보를 확인해 주세요.')
        encoded = data.get('meshBase64')
        if not isinstance(encoded,str) or len(encoded) > 4 * ((MAX_MESH + 2) // 3):
            raise PhoneError(400, '선택한 가구의 메시를 확인해 주세요.')
        if not self.converter.acquire(blocking=False):
            raise PhoneError(503, '다른 가구를 준비하고 있습니다. 잠시 후 다시 눌러 주세요.')
        try:
            try:
                raw = base64.b64decode(encoded, validate=True)
            except (ValueError, binascii.Error):
                raise PhoneError(400, '가구 메시를 읽지 못했습니다.') from None
            checked_mesh(raw)
            layout = checked_handoff_layout(data.get('layout'), raw)
            # Track metadata in the same bounded, expiring local session as the mesh.
            metadata_bytes = len(json.dumps(layout, ensure_ascii=False).encode()) if layout else 0
            if metadata_bytes + len(credit.encode()) + len(name.encode()) + 256 > MAX_DETAILS:
                raise PhoneError(413, '개별 가구 편집 정보가 너무 큽니다.')
            package = package_mesh(raw, *dims, model_credit=credit)
        finally:
            self.converter.release()
        storage_size = len(raw) + len(package) + metadata_bytes
        if storage_size > CAPACITY:
            raise PhoneError(413, 'AR로 전송할 가구 모델이 너무 큽니다.')
        with self.lock:
            self._purge()
            while self.entries and (self.used + storage_size > CAPACITY or len(self.entries) >= 128):
                self._remove_first()
            token = secrets.token_urlsafe(24)
            self.entries[token] = Session(name.strip(), dims, package, raw, self.clock() + LIFETIME, credit, layout, metadata_bytes)
            self.used += storage_size
        return token

    def get(self, token):
        with self.lock:
            self._purge()
            if token not in self.entries:
                raise PhoneError(404, '연결이 만료되었습니다. Mac에서 가구를 다시 선택해 주세요.')
            return self.entries[token]


def android_links(token, origin):
    landing = '/ar/'+token
    viewer = f'<a class="secondary" href="{landing}/android">Chrome에서 AR 실행</a>'
    if ANDROID_DEMO_APK.is_file():
        package, download, name = 'kr.roomar.camera.demo', 'camera-demo.apk', ANDROID_DEMO_APK.name
    elif ANDROID_APK.is_file():
        package, download, name = 'kr.roomar.camera', 'android.apk', ANDROID_APK.name
    else:
        return viewer
    if not origin:
        return viewer
    trusted_link = origin + landing
    intent = ('intent://open?url=' + quote(trusted_link, safe='')
              + f'#Intent;scheme=roomar;package={package};action=android.intent.action.VIEW;'
              + 'S.browser_fallback_url=' + quote(trusted_link+'#install',safe='') + ';end')
    return (f'<a href="{html.escape(intent, quote=True)}">Room-AR 앱으로 카메라 열기</a>'
            f'<details id="install"><summary>Android 앱 설치 또는 업데이트</summary>'
            f'<p>처음 사용하거나 배치에서 가구 선택 메뉴가 보이지 않으면 아래 APK를 설치하고 이 페이지로 돌아오세요.</p>'
            f'<a class="secondary" download="{name}" href="{landing}/{download}">데모 APK 받기</a>'
            f'<p>앱에서 주소 입력을 요청하면 아래 주소를 복사하세요.</p>'
            f'<code id="link">{html.escape(trusted_link)}</code></details>'
            f'<details><summary>USB로 연결한 Android</summary>{viewer}</details>')


def credit_disclosure(credit):
    if not credit:
        return ''
    return ('<details><summary>공개 디자인 출처와 이용 조건</summary>'
            f'<small style="overflow-wrap:anywhere">{html.escape(credit)}</small></details>')


def ar_page(session, token, origin):
    name = html.escape(session.name)
    w,d,h = session.dims
    ios_app = ''
    ios_label = 'iPhone에서 실제 공간에 놓기'
    iphone_hint = 'iPhone에서는 Safari에서 버튼을 누르고 <b>AR</b>을 선택하세요. 가로·세로 보기는 세로 방향 고정을 해제한 뒤 휴대폰을 돌려 주세요.'
    android_help = ''
    edit_note = ''
    if session.layout:
        ios_label = 'Safari에서 배치 전체 보기'
        iphone_hint = 'Safari 미리보기에서는 배치 전체를 함께 움직일 수 있습니다.'
        if origin:
            address = origin + '/ar/' + token
            deep_link = 'roomar-layout://open?url=' + quote(address, safe='')
            ios_app = (f'<a href="{html.escape(deep_link, quote=True)}">iPhone 앱에서 가구 옮기기</a>'
                       '<p>실제 바닥에 배치를 놓고 가구 하나를 선택해 옮기세요.</p>'
                       '<details><summary>처음 사용하는 iPhone</summary>'
                       '<p>Mac의 Xcode에서 프로젝트에 포함된 iPhone용 Room-AR 배치 앱을 한 번 설치하세요. '
                       '이 페이지로 돌아와 위 버튼을 누르거나 앱에 아래 주소를 붙여 넣으세요.</p>'
                       f'<code>{html.escape(address)}</code></details>')
        android_help = '<p>배치를 바닥에 놓은 뒤 <b>편집 대상</b>에서 가구를 고르세요. <b>위치 옮기기</b>를 누르고 바닥을 비춘 뒤 <b>여기에 놓기</b>로 확정하세요.</p>'
        edit_note = '<p><small>휴대폰에서 옮긴 위치는 이번 AR 보기에만 적용됩니다.</small></p>'
    return f'''<!doctype html><html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>{name} · Room-AR</title><style>
*{{box-sizing:border-box}}body{{margin:0;color:#15372d;background:#f3f6ef;font:17px/1.6 system-ui,sans-serif}}main{{max-width:32rem;margin:12vh auto;padding:24px}}h1{{font-size:2.2rem;line-height:1.17;overflow-wrap:anywhere}}p{{margin:15px 0}}a{{display:flex;align-items:center;justify-content:center;gap:12px;padding:16px;border-radius:12px;background:#185842;color:white;text-decoration:none;font-weight:700}}#start::after{{content:attr(aria-label)}}#android{{margin-top:10px}}a.secondary{{background:#e0eae1;color:#15372d}}details{{margin:14px 0}}summary{{cursor:pointer}}code{{user-select:all;overflow-wrap:anywhere}}a img{{width:32px;height:32px}}small{{color:#476353}}[hidden]{{display:none!important}}</style></head>
<body><main><strong>Room-AR</strong><h1>{name}</h1><p>폭 {w} × 깊이 {d} × 높이 {h} mm</p>
<div id="ios-app">{ios_app}</div>
<a id="start" rel="ar" aria-label="{ios_label}" href="/ar/{token}/model.usdz#allowsContentScaling=0"><img alt="" src="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Cpath fill='none' stroke='white' stroke-width='2' d='m3 9 13-6 13 6v14l-13 6-13-6zm0 0 13 6 13-6m-13 6v14'/%3E%3C/svg%3E"></a>
<section id="android">{android_links(token, origin)}{android_help}</section>{edit_note}
<p id="hint">{iphone_hint}</p>
{credit_disclosure(session.model_credit)}<small>Mac의 데모를 열어 둔 상태에서 이용해 주세요.</small></main><script>
const button=document.getElementById('start');
function openInstall(){{const section=document.getElementById('install');if(location.hash==='#install'&&section){{section.open=true;section.scrollIntoView();}}}}
openInstall();window.addEventListener('hashchange',openInstall);
if(/Android/i.test(navigator.userAgent)){{button.hidden=true;document.getElementById('ios-app').hidden=true;document.getElementById('hint').textContent=document.getElementById('install')?'앱에서 ‘선택한 가구 열기’를 누른 뒤 Chrome에서 카메라를 켜세요. 화면 방향 메뉴가 없으면 기기의 자동 회전을 켜고 휴대폰을 돌려 주세요.':'Chrome에서 카메라를 켜고 바닥을 천천히 비춘 뒤 가구를 놓을 위치를 누르세요.';}}
else if(/iPad|iPhone|iPod/i.test(navigator.userAgent)||button.relList.supports('ar')){{document.getElementById('android').hidden=true;}}
else{{document.getElementById('hint').textContent='휴대폰 카메라에서 같은 가구를 보려면 Mac에 표시된 QR을 스캔해 주세요.';}}
</script></body></html>'''.encode()


def serve_model(handler, archive):
    size = len(archive)
    headers = {'Accept-Ranges':'bytes', 'Content-Disposition':'inline; filename="furniture.usdz"'}
    mime = 'model/vnd.usdz+zip'
    ranges = handler.headers.get('Range')
    if not ranges or handler.command == 'HEAD':
        return handler._send(200, mime, archive, headers)
    match = re.fullmatch(r'bytes=([0-9]{0,15})-([0-9]{0,15})', ranges)
    if match and (match[1] or match[2]):
        first = int(match[1]) if match[1] else max(0, size-int(match[2]))
        last = min(int(match[2]), size-1) if match[1] and match[2] else size-1
        if first <= last:
            headers['Content-Range'] = f'bytes {first}-{last}/{size}'
            return handler._send(206, mime, archive[first:last+1], headers)
    headers['Content-Range'] = f'bytes */{size}'
    return handler._send(416, mime, b'', headers)


def loopback_request(handler):
    remote = ipaddress.ip_address(handler.client_address[0])
    host = urlsplit('//' + handler.headers.get('Host','')).hostname
    return remote.is_loopback and host in ('127.0.0.1','::1','localhost')


def handle_ar(handler, path):
    if path == '/api/ar/status' and handler.command == 'GET':
        origin = current_phone_origin(handler.server, handler.connection)
        usb_only = not origin and getattr(handler.server, 'allow_usb_only', False)
        handler._json({'ready': bool(origin) or usb_only, 'service':'room-ar-handoff-v1',
                       'phoneBaseUrl':origin, 'usbOnly':usb_only})
    elif path == '/api/ar/handoff' and handler.command == 'POST':
        if not loopback_request(handler) or handler.headers.get('Origin'):
            raise PhoneError(403, '이 기능은 Mac 앱에서 사용할 수 있습니다.')
        key = getattr(handler.server, 'handoff_key', None)
        if key and not hmac.compare_digest(handler.headers.get('Authorization','').encode(), ('Bearer '+key).encode()):
            raise PhoneError(401, 'Mac AR 연결을 다시 열어 주세요.')
        origin = current_phone_origin(handler.server, handler.connection)
        usb_only = not origin and getattr(handler.server, 'allow_usb_only', False)
        if not origin and not usb_only:
            raise PhoneError(409, 'Mac과 휴대폰을 같은 Wi-Fi에 연결하고 휴대폰 AR 데모를 실행해 주세요.')
        if handler.headers.get_content_type() != 'application/json':
            raise PhoneError(415, 'JSON 가구 정보가 필요합니다.')
        length = handler.headers.get('Content-Length','')
        if not re.fullmatch(r'[0-9]{1,12}',length):
            raise PhoneError(411, 'Content-Length required')
        length = int(length)
        if length > MAX_JSON:
            raise PhoneError(413, '선택한 메시의 용량이 너무 큽니다.')
        data = json.loads(handler.rfile.read(length))
        token = handler.server.handoffs.create(data)
        local_origin = f'http://127.0.0.1:{handler.server.server_port}'
        handler._json({'url':(origin or local_origin)+'/ar/'+token,
                       'androidUsbUrl':local_origin+'/ar/'+token+'/android', 'usbOnly':usb_only,
                       'expiresInSeconds':LIFETIME}, 201)
    else:
        match = re.fullmatch(r'/ar/([A-Za-z0-9_-]{32})(/model\.usdz|/mesh\.rmv|/details\.json|/android|/android\.apk|/camera-demo\.apk|/qr\.png|/usb-qr\.png)?', path)
        if not match or handler.command not in ('GET','HEAD'):
            return False
        session = handler.server.handoffs.get(match[1])
        if match[2] in ('/qr.png','/usb-qr.png'):
            origin = current_phone_origin(handler.server, handler.connection) if match[2] == '/qr.png' else ''
            link = (origin+'/ar/'+match[1] if origin
                    else f'http://127.0.0.1:{handler.server.server_port}/ar/{match[1]}/android')
            handler._send(200, 'image/png', qr_png(link))
        elif match[2] == '/model.usdz':
            serve_model(handler, session.package)
        elif match[2] == '/mesh.rmv':
            handler._send(200, 'application/octet-stream', session.mesh)
        elif match[2] == '/details.json':
            w,d,h = session.dims
            details = {'name':session.name, 'widthMm':w, 'depthMm':d, 'heightMm':h}
            if session.layout:
                details['layout'] = session.layout
            if session.model_credit:
                details['modelCredit'] = session.model_credit
            handler._json(details)
        elif match[2] in ('/android.apk', '/camera-demo.apk'):
            apk = ANDROID_DEMO_APK if match[2] == '/camera-demo.apk' else ANDROID_APK
            if not apk.is_file():
                raise PhoneError(404, '이 데모에 Android 설치 파일이 포함되어 있지 않습니다.')
            handler._send(200, 'application/vnd.android.package-archive', apk.read_bytes(),
                          {'Content-Disposition':f'attachment; filename="{apk.name}"'})
        elif match[2] == '/android':
            handler._send(200, 'text/html; charset=utf-8', Path(__file__).with_name('android_ar.html').read_bytes())
        else:
            origin = current_phone_origin(handler.server, handler.connection)
            handler._send(200,'text/html; charset=utf-8',ar_page(session,match[1],origin))
    return True


class StandaloneHandler(BaseHTTPRequestHandler):
    timeout = 20

    def log_message(self, format, *args):
        pass  # Never print capability links or Authorization to the Unity process.

    def _send(self, status, content_type, body, extra_headers=None):
        self.send_response(status)
        self.send_header('Content-Type',content_type)
        self.send_header('Content-Length',str(len(body)))
        self.send_header('Cache-Control','no-store')
        self.send_header('Referrer-Policy','no-referrer')
        self.send_header('X-Content-Type-Options','nosniff')
        for k,v in (extra_headers or {}).items():
            self.send_header(k,v)
        self.end_headers()
        if self.command != 'HEAD':
            self.wfile.write(body)

    def _json(self, value, status=200):
        self._send(status,'application/json; charset=utf-8',json.dumps(value,ensure_ascii=False).encode())

    def dispatch(self):
        try:
            if not handle_ar(self, urlsplit(self.path).path):
                raise PhoneError(404,'존재하지 않는 AR 주소입니다.')
        except (BrokenPipeError,ConnectionResetError):
            pass
        except (PhoneError,ValueError,RecursionError) as e:
            self._json({'error':str(e)},getattr(e,'status',400))

    do_GET = do_HEAD = do_POST = dispatch


def standalone():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--standalone', action='store_true', required=True)
    parser.add_argument('--public-base-url')
    args = parser.parse_args()
    key = os.environ.get('ROOM_AR_HANDOFF_KEY')
    if not key or len(key) < 16:
        parser.error('ROOM_AR_HANDOFF_KEY required')
    parent_pid = os.getppid()
    with ThreadingHTTPServer(('0.0.0.0',0),StandaloneHandler) as server:
        server.handoff_key = key
        server.allow_usb_only = True
        server.handoffs = Handoffs()
        if args.public_base_url:
            server.phone_base_url = phone_origin('0.0.0.0',server.server_port,args.public_base_url)
        server.timeout = 1
        print(f'ROOM_AR_PORT={server.server_port}',flush=True)
        while os.getppid() == parent_pid:
            server.handle_request()


if __name__ == '__main__':
    standalone()
