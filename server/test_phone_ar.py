"""End-to-end, temporary handoff regression checks, including unregistered Unity assets."""
import base64
import hashlib
from http.client import HTTPConnection
from io import BytesIO
import json
import socket
from types import SimpleNamespace
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch
from urllib.parse import quote, urlsplit
from zipfile import ZipFile

from phone_ar import Handoffs, LIFETIME, PhoneError, phone_origin
from registry import Handler, make_server
from registry_store import Registry

APP = Path(__file__).resolve().parents[1] / 'app'


def selected():
    # A bundled chair outside the four precomputed Quick Look products.
    mesh = (APP/'Assets/Resources/FurnitureMeshes/CHAIR-001.bytes').read_bytes()
    return {'name':'SANDSBERG <시험>', 'widthMm':390,'depthMm':470,'heightMm':770,
            'meshBase64':base64.b64encode(mesh).decode()}, mesh


class PhoneTests(unittest.TestCase):
    def test_handoff_expiry(self):
        now = [0.0]
        store = Handoffs(clock=lambda:now[0])
        data, raw = selected()
        token = store.create(data)
        self.assertEqual(store.get(token).mesh, raw)
        now[0] += LIFETIME
        with self.assertRaises(PhoneError):
            store.get(token)
        self.assertEqual(store.used, 0)

    def test_lan_address(self):
        self.assertFalse(phone_origin('127.0.0.1',8765))
        self.assertEqual(phone_origin('192.168.1.4',8765),'http://192.168.1.4:8765')
        with self.assertRaises(ValueError):
            phone_origin('0.0.0.0',8765,'http://127.0.0.1:8765')
        with self.assertRaises(ValueError):
            phone_origin('0.0.0.0',8765,'http://192.168.1.4:9000')

    def test_real_handoff_http(self):
        with tempfile.TemporaryDirectory() as d:
            try:
                server = make_server('0.0.0.0',0,Path(d)/'test.db','unused-test-secret')
                real_tcp = True
            except PermissionError:
                # Exercise BaseHTTPRequestHandler with actual bytes even when the test
                # runner denies TCP listening. The same test uses TCP on a normal host.
                server = SimpleNamespace(server_port=8765,server_address=('0.0.0.0',8765),handoffs=Handoffs())
                store = Registry(Path(d)/'test.db')
                real_tcp = False
            # The CAAS host may have no usable Wi-Fi. The requests traverse the actual
            # loopback listener; the advertised address must be a routable IPv4.
            server.phone_base_url = f'http://192.168.1.8:{server.server_port}'
            server.handoff_key = 'local-application-only-key'
            server.loopback_seller_only = True
            if real_tcp:
                t = threading.Thread(target=server.serve_forever,daemon=True)
                t.start()
            try:
                def req(method, path, data=None, hdr=None):
                    c = HTTPConnection('127.0.0.1', server.server_port,timeout=5)
                    if not real_tcp:
                        a,b = socket.socketpair()
                        a.settimeout(5)
                        c.sock = a
                        def receive():
                            with b:
                                Handler(b,('127.0.0.1',1),server,store=store,seller_token='unused-test-secret')
                        worker = threading.Thread(target=receive)
                        worker.start()
                    c.request(method,path,body=json.dumps(data) if data else None,
                              headers={'Content-Type':'application/json', **(hdr or {})})
                    r = c.getresponse()
                    result = r.status,r.headers,r.read()
                    c.close()
                    if not real_tcp:
                        worker.join(5)
                    return result
                data, raw = selected()
                key = {'Authorization':'Bearer '+server.handoff_key}
                for extra, expected in (({},401), ({**key,'Host':'example.com'},403),
                                        ({**key,'Origin':'http://example.com'},403)):
                    self.assertEqual(req('POST','/api/ar/handoff',{'probe':True},extra)[0],expected)
                self.assertEqual(req('GET','/seller',hdr={'Host':'192.168.1.8'})[0],403)
                status,_,b = req('POST','/api/ar/handoff',data,key)
                self.assertEqual(status,201)
                j = json.loads(b)
                target = urlsplit(j['url'])
                path = target.path
                self.assertEqual(target.hostname,'192.168.1.8')
                self.assertEqual(urlsplit(j['androidUsbUrl']).path, path+'/android')
                self.assertEqual(req('GET',path)[0],200)
                html = req('GET',path)[2].decode()
                self.assertIn('SANDSBERG &lt;시험&gt;',html)
                self.assertIn('rel="ar"',html)
                self.assertIn('model.usdz#allowsContentScaling=0"><img',html)
                self.assertNotIn(server.handoff_key,html)
                self.assertEqual(req('GET',path+'/qr.png')[1].get_content_type(),'image/png')
                self.assertTrue(req('GET',path+'/usb-qr.png')[2].startswith(b'\x89PNG'))
                fake_apk = Path(d)/'demo.apk'
                oriented_apk = Path(d)/'Room-AR-Camera-Demo.apk'
                with patch('phone_ar.ANDROID_APK',fake_apk), patch('phone_ar.ANDROID_DEMO_APK',oriented_apk):
                    self.assertEqual(req('GET',path+'/android.apk')[0],404)
                    fake_apk.write_bytes(b'test-package')
                    html = req('GET',path,hdr={'Host':'untrusted.invalid'})[2].decode()
                    self.assertIn('intent://open?url='+quote(j['url'],safe=''),html)
                    self.assertIn('package=kr.roomar.camera;',html)
                    self.assertNotIn('untrusted.invalid',html)
                    status,hdr,body = req('GET',path+'/android.apk')
                    self.assertEqual((status,hdr.get_content_type(),body),(200,'application/vnd.android.package-archive',b'test-package'))
                    self.assertEqual(req('GET',path+'/camera-demo.apk')[0],404)
                    oriented_apk.write_bytes(b'oriented-package')
                    html = req('GET',path)[2].decode()
                    self.assertIn('package=kr.roomar.camera.demo;',html)
                    self.assertIn('Room-AR-Camera-Demo.apk',html)
                    self.assertIn(path+'/camera-demo.apk',html)
                    self.assertEqual(req('GET',path+'/camera-demo.apk')[2],b'oriented-package')
                    self.assertEqual(req('GET',path+'/android.apk')[2],b'test-package')
                status,meta,usdz = req('GET',path+'/model.usdz')
                self.assertEqual((status, meta.get_content_type()),(200,'model/vnd.usdz+zip'))
                with ZipFile(BytesIO(usdz)) as zipf:
                    layer = zipf.read('model.usda').decode()
                    self.assertIn('[(-0.195, 0, -0.235), (0.195, 0.77, 0.235)]',layer)
                self.assertIn(b'Android',req('GET',path+'/android')[2])
                self.assertEqual(json.loads(req('GET',path+'/details.json')[2]),{k:v for k,v in data.items() if k!='meshBase64'})
                self.assertEqual(hashlib.sha256(req('GET',path+'/mesh.rmv')[2]).digest(),hashlib.sha256(raw).digest())
                self.assertEqual(req('GET',path+'/model.usdz',hdr={'Range':'bytes=0-3'})[0::2],(206,b'PK\x03\x04'))
                self.assertEqual(req('HEAD',path+'/model.usdz')[1]['Content-Length'],str(len(usdz)))
                self.assertEqual(req('GET',path+'/model.usdz',hdr={'Range':'bytes=999999999-'})[0],416)
                self.assertEqual(req('GET','/ar/'+'a'*32)[0],404)
                # The two instances use the very same product name. The QR must serve
                # instance geometry to the camera apps and keep the Safari whole-layout preview.
                from test_phone_layout import fixture
                layout, two_chairs = fixture()
                payload = {'name':'의자 두 개', 'widthMm':3000, 'heightMm':1000, 'depthMm':1000,
                           'meshBase64':base64.b64encode(two_chairs).decode(), 'layout':layout}
                status,_,body = req('POST','/api/ar/handoff',payload,key)
                self.assertEqual(status,201)
                multi = urlsplit(json.loads(body)['url']).path
                self.assertNotEqual(multi,path)
                landing = req('GET',multi)[2].decode()
                self.assertIn('편집 대상',landing)
                self.assertIn('roomar-layout://open?url='+quote(server.phone_base_url+multi,safe=''),landing)
                self.assertNotIn('roomar-layout:',req('GET',path)[2].decode())
                for _ in range(2):
                    self.assertEqual(json.loads(req('GET',multi+'/details.json')[2])['layout'],layout)
                    self.assertEqual(req('GET',multi+'/mesh.rmv')[2],two_chairs)
                with ZipFile(BytesIO(req('GET',multi+'/model.usdz')[2])) as packed:
                    scene = packed.read('model.usda').decode()
                    self.assertIn('def Mesh "Model"',scene)
                    self.assertNotIn('TapGesture',scene)
                self.assertNotIn('layout',json.loads(req('GET',path+'/details.json')[2]))
                server.phone_base_url = ''
                self.assertEqual(req('POST','/api/ar/handoff',{'probe':True},key)[0],409)
                server.allow_usb_only = True
                state = json.loads(req('GET','/api/ar/status')[2])
                self.assertEqual((state['ready'], state['phoneBaseUrl'], state['usbOnly']), (True,'',True))
                code,_,b = req('POST','/api/ar/handoff',data,key)
                self.assertEqual(code,201)
                wire = json.loads(b)
                self.assertTrue(wire['usbOnly'])
                self.assertEqual(urlsplit(wire['url']).hostname,'127.0.0.1')
                self.assertEqual(wire['androidUsbUrl'],wire['url']+'/android')
                local = urlsplit(wire['url']).path
                self.assertEqual(req('GET',local+'/qr.png')[2],req('GET',local+'/usb-qr.png')[2])
            finally:
                if real_tcp:
                    server.shutdown()
                    server.server_close()
                    t.join(4)


if __name__ == '__main__':
    unittest.main()
