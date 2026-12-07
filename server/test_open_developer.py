import http.client
import socket
from pathlib import Path
import stat
import tempfile
import threading
import unittest
from types import SimpleNamespace
from unittest.mock import patch

from open_developer import advertise, find_session, open_browser, private_folder
from registry import Handler, make_server
from registry_store import Registry


class DeveloperLaunchTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.db = Path(directory.name, "products.sqlite3")

    def test_open_stores_credentials_only_on_stdin(self):
        token = "secret+#$" * 5
        with patch("open_developer.subprocess.run") as launch:
            open_browser(1234, token)
        args, kwargs = launch.call_args
        self.assertEqual(args[0], ["/usr/bin/osascript","-"])
        self.assertNotIn(token, str(args))
        self.assertIn("http://127.0.0.1:1234/developer#token=",kwargs["input"])
        self.assertNotIn("secret+#$",kwargs["input"])

    def test_session_permissions_and_stale_scope(self):
        token = "secret"*8
        with advertise(self.db,1234,token):
            folder = private_folder(self.db)
            self.assertEqual(stat.S_IMODE(folder.stat().st_mode),0o700)
            path, = folder.glob("*.json")
            self.assertEqual(stat.S_IMODE(path.stat().st_mode),0o600)
            with patch("open_developer.os.kill",side_effect=ProcessLookupError):
                self.assertIsNone(find_session(self.db))
            self.assertFalse(path.exists())
        self.assertIsNone(find_session(self.db.with_name("other.sqlite3")))

    def test_proof_uses_no_bearer_and_rejects_wrong_key(self):
        registry = Registry(self.db)
        server = SimpleNamespace(server_address=("127.0.0.1", 1234), developer_token="a"*48,
                                 developer_only=True)
        def connection(host, port, timeout):
            self.assertEqual((host,port),server.server_address)
            client, peer = socket.socketpair()
            def serve():
                with peer:
                    Handler(peer, ("127.0.0.1",1234), server, store=registry, seller_token="unused")
            threading.Thread(target=serve, daemon=True).start()
            conn = http.client.HTTPConnection(host,port,timeout)
            conn.sock = client
            return conn
        with advertise(self.db,1234,server.developer_token), patch("open_developer.HTTPConnection",side_effect=connection):
            self.assertEqual(find_session(self.db),(1234,"a"*48))
            server.developer_token = "b"*48
            self.assertIsNone(find_session(self.db))

    def test_only_a_live_developer_server_can_prove_its_key(self):
        token = "private"*8
        try:
            server=make_server("127.0.0.1",0,self.db,"seller-key",developer_only=True)
        except PermissionError:
            self.skipTest("Local TCP listener unavailable")
        server.developer_token=token
        worker=threading.Thread(target=server.serve_forever,daemon=True)
        worker.start()
        try:
            self.assertFalse(server.generations.thread.is_alive())
            with advertise(self.db, server.server_port, token):
                self.assertEqual(find_session(self.db),(server.server_port,token))
                server.developer_token="other"*8
                self.assertIsNone(find_session(self.db))
            conn=http.client.HTTPConnection("127.0.0.1",server.server_port)
            try:
                conn.request("GET","/api/buyer/models",headers={"Authorization":"Bearer "+"a"*64})
                with conn.getresponse() as response:
                    self.assertEqual(response.status,404)
            finally:
                conn.close()
        finally:
            server.shutdown()
            worker.join()
            server.server_close()
