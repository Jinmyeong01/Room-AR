from dataclasses import replace
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

from campus_desktop import Campus, LOGIN_MESSAGE, packaged, request_login
from trellis_backend import Backend


class FinderCampusTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.script = self.root / "RoomAR.app/Contents/Resources/Data/StreamingAssets/PhoneAR/desktop_registry.py"
        self.host = "student@cscloud.login.hufs.ac.kr"
        self.profile = Campus(self.root, self.host, "4000ada", "/private/tmp/previous.sock")
        self.backend = Backend("worker","runtime","weights",host=self.host)

    def test_only_the_opted_in_bundle_configures_gpu(self):
        self.assertIsNone(packaged(self.script))
        settings = self.root / ".roomar-campus.json"
        settings.write_text(json.dumps({"ssh": self.host, "previousControlPath": self.profile.previous}))
        settings.chmod(0o600)
        with patch("campus_desktop.subprocess.run") as external:
            self.assertEqual(packaged(self.script),self.profile)
            self.assertIsNone(packaged(self.root / "server/desktop_registry.py"))
            self.assertIsNone(packaged(self.root / "RoomAR.app/Other/desktop_registry.py"))
            external.assert_not_called()
        settings.chmod(0o666)
        with self.assertRaises(ValueError):
            packaged(self.script)

    @unittest.skipUnless(sys.platform == "darwin", "Mac Finder bootstrap")
    def test_finder_boot_uses_sibling_python_without_requesting_login(self):
        self.script.parent.mkdir(parents=True)
        source = Path(__file__).parent
        for filename in ("desktop_registry.py", "open_developer.py", "campus_desktop.py"):
            shutil.copyfile(source / filename, self.script.parent / filename)
        (self.root / ".registry-python").symlink_to(Path(sys.prefix))
        (self.root / ".roomar-campus.json").write_text(json.dumps({"ssh":self.host}))
        (self.script.parent / "registry.py").write_text(
            "import os,sys,json\ndef make_server(*args,authorize_inference=None):\n"
            " print(json.dumps([sys.prefix,os.getenv('ROOM_AR_TRELLIS_SSH'),callable(authorize_inference)]))\n"
            " raise SystemExit(0)\n")
        env = dict(os.environ, ROOM_AR_SELLER_DB=str(self.root / "test.db"), ROOM_AR_SELLER_TOKEN="s"*40)
        for key in ("ROOM_AR_REGISTRY_PYTHON","ROOM_AR_TRELLIS_SSH","ROOM_AR_TRELLIS_PROFILE"):
            env.pop(key, None)
        command = ["/usr/bin/python3", "-I", "-B", "-c",
                   "import sys,runpy;sys.path.insert(0,sys.argv[1]);runpy.run_module('desktop_registry',run_name='__main__')",
                   str(self.script.parent)]
        actual = json.loads(subprocess.check_output(command, env=env, text=True, timeout=8))
        self.assertEqual(actual, [sys.prefix,self.host,True])

    def test_reuse_existing_master_without_prompt(self):
        with patch("campus_desktop.connected",side_effect=lambda host,path: path==self.profile.previous), \
              patch("campus_desktop.request_login") as login:
            result = self.profile.authorize(self.backend,Mock())
            self.assertEqual(result.control_path,self.profile.previous)
            login.assert_not_called()

    def test_new_session_prompts_once_and_resumes_the_job(self):
        active = set()
        def logged_in(host,target,runtime):
            active.add(str(target))
        progress = Mock()
        with patch("campus_desktop.private_runtime",return_value=self.root), \
             patch("campus_desktop.connected",side_effect=lambda host,path: str(path) in active), \
             patch("campus_desktop.request_login",side_effect=logged_in) as launch:
            first=self.profile.authorize(self.backend,progress)
            second=self.profile.authorize(self.backend,progress)
        self.assertEqual(first,second)
        self.assertEqual(Path(first.control_path).parent,self.root)
        self.assertEqual(launch.call_count,1)
        self.assertEqual([c.args[0] for c in progress.call_args_list],[LOGIN_MESSAGE,""])

    def test_cancelled_terminal_reports_retry_and_override_stays_noninteractive(self):
        def cancel(args, **opts):
            command = Path(args[-1])
            self.assertEqual(args[:3],["/usr/bin/open","-a","Terminal"])
            self.assertEqual(command.stat().st_mode & 0o777,0o700)
            self.assertNotIn("password",command.read_text())
            (command.parent / "finished").write_text("cancelled")
        with patch("campus_desktop.subprocess.run",side_effect=cancel) as open_term:
            with self.assertRaisesRegex(RuntimeError,"다시 시도"):
                request_login(self.host,self.root / "login",self.root)
            open_term.assert_called_once()
        other = replace(self.backend,host="another.host")
        with patch("campus_desktop.request_login") as login:
            self.assertIs(self.profile.authorize(other,Mock()),other)
            login.assert_not_called()
