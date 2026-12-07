"""CPU-only transport and provenance checks. The transport fixture never runs the model."""
import json
import os
from pathlib import Path
import shlex
import sys
import tempfile
import unittest
from unittest.mock import patch

from seller_worker import MANIFEST_HASH, MODEL, REVISION, PORTABLE_RUNNER_HASH, PORTABLE_LOCK_HASH, save, sha
import trellis_backend as backend


class GPUTransportTests(unittest.TestCase):
    def test_operator_configuration_rejects_missing_gpu_and_malformed_destination(self):
        for settings in ({}, {"ROOM_AR_TRELLIS_SSH": "-oProxyCommand=bad"}):
            with patch.dict(os.environ, settings, clear=True):
                with self.assertRaises(ValueError):
                    backend.backend_config()

    def test_repository_includes_the_exact_runtime_used_for_photo_inference(self):
        runtime = Path(__file__).resolve().parents[1] / "ai/trellis_runtime"
        self.assertEqual(sha(runtime / "run_clean.py"), PORTABLE_RUNNER_HASH)
        self.assertEqual(sha(runtime / "weights_lock.json"), PORTABLE_LOCK_HASH)
        self.assertEqual(sha(runtime / "runtime_manifest_clean.json"), MANIFEST_HASH)
        manifest = json.loads((runtime / "runtime_manifest_clean.json").read_text())
        for relative, expected in manifest["files"].items():
            self.assertEqual(sha(runtime / "mesh_runtime_clean" / relative), expected, relative)

    def test_campus_transfer_submits_then_returns_only_the_matching_result(self):
        # Exercise the real shell submission and file layout using local stand-ins
        # for SSH, SCP, jobsubmit and a deliberately labelled inference fixture.
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bin_dir, job, remote_home = root / "bin", root / "input job", root / "campus home"
            for directory in (bin_dir, job, remote_home):
                directory.mkdir()
            for name, script in {
                "ssh": """#!/usr/bin/env python3
import os, subprocess, sys
sys.exit(subprocess.call(['sh', '-c',sys.argv[-1]],cwd=os.environ['HOME']))
""",
                "scp": """#!/usr/bin/env python3
import os, shutil, sys
args=sys.argv[1:]
while args and args[0] in ('-q','-o'):
    args = args[2:] if args[0]=='-o' else args[1:]
def resolve(arg):
    return os.path.join(os.environ['HOME'],arg[7:]) if arg.startswith('campus:') else arg
for src in args[:-1]:
    shutil.copy(resolve(src),resolve(args[-1]))
""",
                "jobsubmit": """#!/bin/sh
set -eu
test "$1" = "-p" && test "$2" = "4000ada"
test "$7" = "-G" && test "$8" = "1"
shift 10
"$@"
echo 'Submitted batch job 83'
""",
            }.items():
                path = bin_dir / name
                path.write_text(script)
                path.chmod(0o700)
            worker = root / "seller_worker.py"
            worker.write_text(f"""
import argparse, hashlib, json
from pathlib import Path
parser = argparse.ArgumentParser()
parser.add_argument('command')
for name in ('job', 'weights', 'runtime'): parser.add_argument('--' + name, required=True)
args = parser.parse_args()
assert args.command == 'generate'
job=Path(args.job)
model=job/'raw_model.glb'
model.write_bytes(b'fixture: not GPU inference')
def digest(path): return hashlib.sha256(path.read_bytes()).hexdigest()
result = {{'model': {MODEL!r}, 'revision': {REVISION!r}, 'runtimeManifestSha256': {MANIFEST_HASH!r},
           'inputSha256': digest(job/'input.png'), 'jobSha256': digest(job/'job.json'),
           'glbSha256': digest(model)}}
(job/'result.json').write_text(json.dumps(result))
""")
            (job / "input.png").write_bytes(b"transport input")
            save(job / "job.json", {"inputSha256": sha(job / "input.png")})
            env = {"PATH": str(bin_dir) + os.pathsep + os.environ["PATH"],
                   "HOME": str(remote_home), "ROOM_AR_TRELLIS_SSH": "campus",
                   "ROOM_AR_TRELLIS_PYTHON": sys.executable,
                   "ROOM_AR_TRELLIS_CONTROL_PATH": str(root / "socket")}
            with patch.object(backend, "WORKER", worker), patch.dict(os.environ, env):
                config = backend.backend_config()
                self.assertEqual(config.control_path, str(root / "socket"))
                backend.run(job, config)
            self.assertFalse(list((remote_home / "workspace/.room-ar-trellis").iterdir()))
            self.assertEqual((job / "raw_model.glb").read_bytes(), b"fixture: not GPU inference")
            backend.run(job)  # a valid result remains available offline
            (job / "raw_model.glb").write_bytes(b"wrong download")
            with self.assertRaisesRegex(ValueError, "checksum"):
                backend.run(job)

    def test_generate_binds_relocated_weights_without_modifying_the_verified_install(self):
        import seller_worker as worker

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            runtime, weights, job = (root / name for name in ("runtime", "weights", "job"))
            for directory in (runtime / "mesh_runtime_clean", root / "cache", weights / "auxiliary", job):
                directory.mkdir(parents=True)
            checkpoint = root / "cache/decoder"
            checkpoint.with_suffix(".json").write_bytes(b"{}")
            checkpoint.with_suffix(".safetensors").write_bytes(b"fixture checkpoint")
            dino = weights / "auxiliary/dino.pth"
            dino.write_bytes(b"fixture backbone")
            save(weights / "pipeline.json", {"args": {"models": {"decoder": "../cache/decoder"}}})
            save(weights / "weights_lock.json", {
                "dino_checkpoint": "/former/computer/dino.pth",
                "pipeline_config": {"sha256": sha(weights / "pipeline.json")},
                "files": [{"name": "DINOv2", "sha256": sha(dino)}] + [
                    {"name": "ckpts/decoder" + suffix, "sha256": sha(checkpoint.with_suffix(suffix))}
                    for suffix in (".json", ".safetensors")]})
            save(runtime / "runtime_manifest_clean.json", {})
            # Validate the same on-disk layout that the pinned inference runner reads.
            (runtime / "run_clean.py").write_text("""
import hashlib, json
from pathlib import Path
def main(args):
    w=ROOT/'weights'
    lock=json.loads((w/'weights_lock.json').read_text())
    assert Path(lock['dino_checkpoint']).read_bytes()==b'fixture backbone'
    prefix=json.loads((w/'pipeline.json').read_text())['args']['models']['decoder']
    assert (w/(prefix+'.safetensors')).read_bytes()==b'fixture checkpoint'
    assert (w/(prefix+'.json')).read_bytes()==b'{}'
    dest=ROOT/'clean_results/seller25/product'
    dest.mkdir(parents=True)
    raw=b'fixture GLB'
    (dest/'raw_model.glb').write_bytes(raw)
    (dest/'result.json').write_text(json.dumps({'status':'completed','excluded_modules_loaded':[],
        'faces':4,'inference_seconds':0,'mesh_sha256':hashlib.sha256(raw).hexdigest()}))
""")
            (job / "input.png").write_bytes(b"prepared fixture")
            save(job / "job.json", {"schema": 1, "model": MODEL, "revision": REVISION,
                                    "inputSha256": sha(job / "input.png")})
            with patch.multiple(worker, RUNNER_HASH=sha(runtime/"run_clean.py"),
                                MANIFEST_HASH=sha(runtime/"runtime_manifest_clean.json"),
                                LOCK_HASH=sha(weights/"weights_lock.json")):
                worker.generate(job, runtime, weights)
            self.assertEqual((job / "raw_model.glb").read_bytes(), b"fixture GLB")
            self.assertEqual(json.loads((weights / "pipeline.json").read_text())["args"]["models"]["decoder"],
                             "../cache/decoder")

    def test_paths_in_school_run_script_are_shell_quoted(self):
        name = "with' spaces; do not execute"
        config = backend.Backend("/usr/bin/python3", name, name, "", "campus", "4000ada")
        self.assertIn('"$HOME"/' + shlex.quote(name), backend._campus_script(config))
