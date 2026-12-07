"""End-to-end, temporary handoff regression checks, including unregistered Unity assets."""
import base64
import hashlib
from http.client import HTTPConnection
from io import BytesIO
import json
import ipaddress
import socket
from types import SimpleNamespace
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch
from urllib.parse import quote, urlsplit
from zipfile import ZipFile

from phone_ar import (Handoffs, LIFETIME, PhoneError, PhoneRelayServer, WifiIPv6Server,
                      mac_lan_addresses, phone_origin, usable_ip)
from phone_qr import qr_png
from registry import Handler, make_server
from registry_store import Registry

APP = Path(__file__).resolve().parents[1] / 'app'


def selected():
    # The local relay resolves this bundled chair by its original mesh hash.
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
        self.assertFalse(usable_ip('192.0.0.2'))
        self.assertFalse(phone_origin('127.0.0.1',8765))
        self.assertEqual(phone_origin('192.168.1.4',8765),'http://192.168.1.4:8765')
        with self.assertRaises(ValueError):
            phone_origin('0.0.0.0',8765,'http://127.0.0.1:8765')
        with self.assertRaises(ValueError):
            phone_origin('0.0.0.0',8765,'http://192.168.1.4:9000')

    def test_wifi_with_ipv4_translator(self):
        ports = 'Hardware Port: Wi-Fi\nDevice: en1\n'
        interfaces = '''en0: flags=8863<UP,BROADCAST,RUNNING>
    inet 192.168.10.3 netmask 0xffffff00 broadcast 192.168.10.255
    status: active
utun2: flags=8051<UP,POINTOPOINT,RUNNING>
    inet 10.0.1.8 netmask 0xffffffff
en1: flags=88e3<UP,BROADCAST,RUNNING,NOARP>
    inet6 fe80::1%en1 prefixlen 64 secured scopeid 0xf
    inet6 2001:db8:42::2 prefixlen 64 autoconf temporary
    inet6 2001:db8:42::7 prefixlen 64 autoconf secured
    inet 192.0.0.2 netmask 0xffffffff broadcast 192.0.0.2
    inet6 2001:db8:42::3 prefixlen 64 clat46
    status: active'''
        with patch('phone_ar.mac_output', side_effect=[ports, interfaces]):
            addresses = mac_lan_addresses()
        self.assertEqual([str(addr.ip) for _, addr, _ in addresses],
                         ['2001:db8:42::7', '2001:db8:42::2', '192.168.10.3'])
        relay = PhoneRelayServer.__new__(PhoneRelayServer)
        relay.wifi_server = None
        relay.wifi_lock = threading.Lock()
        relay.server_port = 8060
        with patch('phone_ar.WifiIPv6Server') as listener:
            server = listener.return_value
            server.interface = addresses[0][0]
            server.address = addresses[0][1]
            server.phone_base_url = 'http://[2001:db8:42::7]:8060'
            for _ in range(2):
                self.assertEqual(relay.wifi_origin(addresses), server.phone_base_url)
            listener.assert_called_once_with(relay, 'en1', server.address)
            self.assertEqual(relay.wifi_origin(addresses[-1:]), 'http://192.168.10.3:8060')
            server.server_close.assert_called_once()
            listener.side_effect = OSError('cannot bind')
            self.assertEqual(relay.wifi_origin(addresses[:-1]), '')

    def test_ipv6_relay_accepts_only_the_connected_prefix(self):
        server = WifiIPv6Server.__new__(WifiIPv6Server)
        server.interface = 'en1'
        server.address = ipaddress.IPv6Interface('2001:db8:42::7/64')
        with patch('phone_ar.socket.if_nametoindex', return_value=3):
            for peer, scope, expected in [('2001:db8:42::3',0,True), ('2001:db8:43::3',0,False),
                                          ('fe80::5',3,True), ('fe80::5',4,False), ('::1',0,False)]:
                self.assertEqual(server.verify_request(None, (peer, 12345, 0, scope)), expected)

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
                details = json.loads(req('GET',path+'/details.json')[2])
                source = json.loads((APP/'Assets/Resources/FurnitureAppearances.json').read_text())['items']
                chair = next(item for item in source if item['id'] == 'CHAIR-001')
                self.assertEqual(details.pop('appearance'), {
                    'palette': [color.lower() for color in chair['palette']], 'faceMaterials': chair['faceMaterials']})
                self.assertEqual(details,{k:v for k,v in data.items() if k!='meshBase64'})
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
                self.assertIn(multi+'/floor.usdz#allowsContentScaling=0', landing)
                self.assertEqual(req('GET',path+'/floor.usdz')[0],404)
                self.assertIn(b'160mm', req('GET',multi+'/floor-card.html')[2])
                status, meta, marker = req('GET',multi+'/floor.usdz')
                self.assertEqual((status,meta.get_content_type()),(200,'model/vnd.usdz+zip'))
                with ZipFile(BytesIO(marker)) as packed:
                    self.assertEqual(packed.read('model.usda').decode(),scene)
                    self.assertEqual(req('GET',multi+'/floor-card.png')[2],packed.read('floor-card.png'))
                self.assertEqual(req('GET',multi+'/floor.usdz',hdr={'Range':'bytes=3-35'})[0::2],(206,marker[3:36]))
                self.assertNotIn('layout',json.loads(req('GET',path+'/details.json')[2]))
                server.phone_base_url = f'http://[2001:db8:42::7]:{server.server_port}'
                status,_,b = req('POST','/api/ar/handoff',payload,key)
                self.assertEqual(status,201)
                ipv6 = json.loads(b)['url']
                self.assertTrue(ipv6.startswith(server.phone_base_url + '/ar/'))
                ipv6_path = urlsplit(ipv6).path
                self.assertEqual(req('GET',ipv6_path+'/qr.png')[2], qr_png(ipv6))
                self.assertIn(quote(ipv6,safe=''), req('GET',ipv6_path)[2].decode())
                self.assertEqual(json.loads(req('GET',ipv6_path+'/details.json')[2])['layout'], layout)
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
                self.assertEqual(req('GET',local+'/qr.png')[0],409)
                self.assertTrue(req('GET',local+'/usb-qr.png')[2].startswith(b'\x89PNG'))
            finally:
                if real_tcp:
                    server.shutdown()
                    server.server_close()
                    t.join(4)


if __name__ == '__main__':
    unittest.main()
