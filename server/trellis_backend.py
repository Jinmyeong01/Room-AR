"""Run one prepared photo through TRELLIS on a local CUDA device or the campus GPU queue."""

from dataclasses import dataclass
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
import uuid

from seller_worker import MANIFEST_HASH, MODEL, REVISION, load, sha, verified


WORKER = Path(__file__).resolve().with_name("seller_worker.py")
CAMPUS_BASE = "workspace/furniture-auto3d-20261116"
SSH_OPTIONS = ["-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
               "-o", "ForwardAgent=no", "-o", "ForwardX11=no", "-o", "ConnectTimeout=10",
               "-o", "ServerAliveInterval=20", "-o", "ServerAliveCountMax=3"]


@dataclass(frozen=True)
class Backend:
    python: str
    runtime: str
    weights: str
    library_path: str = ""
    host: str = ""
    profile: str = ""
    control_path: str = ""


def backend_config():
    """Read operator settings. Merely viewing a draft never opens a network connection."""
    def setting(key, default=""):
        return os.environ.get("ROOM_AR_TRELLIS_" + key, default).strip()

    host = setting("SSH")
    if host:
        if not re.fullmatch(r"(?:[\w.][\w.-]*@)?[\w][\w.-]*", host, re.ASCII):
            raise ValueError("GPU 서버의 SSH 호스트 설정을 확인해 주세요.")
        profile = setting("PROFILE", "4000ada")
        if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]*", profile):
            raise ValueError("학교 GPU 프로필 설정을 확인해 주세요.")
        if not shutil.which("ssh") or not shutil.which("scp"):
            raise ValueError("GPU 서버에 연결하려면 등록 서버에 OpenSSH가 필요합니다.")
        return Backend(setting("PYTHON", CAMPUS_BASE + "/trellis1/venv/bin/python"),
                       setting("RUNTIME", "workspace/trellis-commercial-20261119"),
                       setting("WEIGHTS", CAMPUS_BASE + "/trellis1/weights"),
                       setting("LIBRARY_PATH", CAMPUS_BASE + "/hunyuan/system-libs/usr/lib/x86_64-linux-gnu"),
                       host, profile, setting("CONTROL_PATH"))

    runtime = setting("RUNTIME", str(WORKER.parents[1] / "ai" / "trellis_runtime"))
    weights = setting("WEIGHTS")
    if not weights:
        raise ValueError("등록 서버에 TRELLIS GPU가 아직 연결되지 않았습니다.")
    python = setting("PYTHON", sys.executable)
    executable = shutil.which(os.path.expanduser(python))
    if not executable:
        raise ValueError("TRELLIS 환경의 Python 실행 파일을 확인해 주세요.")
    runtime = Path(runtime).expanduser().resolve()
    weights = Path(weights).expanduser().resolve()
    if not (all((runtime / name).is_file() for name in ("run_clean.py", "runtime_manifest_clean.json"))
            and (runtime / "mesh_runtime_clean").is_dir()
            and all((weights / name).is_file() for name in ("pipeline.json", "weights_lock.json"))):
        raise ValueError("TRELLIS 실행 코드와 모델 가중치 설치 경로를 확인해 주세요.")
    return Backend(executable, str(runtime), str(weights), setting("LIBRARY_PATH"))


def _remote_path(path):
    # Operator paths may be absolute or relative to the GPU account's home.
    if path.startswith("~/"):
        path = path[2:]
    return shlex.quote(path) if path.startswith("/") else '"$HOME"/' + shlex.quote(path)


def _campus_script(config):
    library_line = ""
    if config.library_path:
        library_line = 'export LD_LIBRARY_PATH=' + _remote_path(config.library_path) + '${LD_LIBRARY_PATH:+":$LD_LIBRARY_PATH"}\n'
    return ('#!/bin/sh\nset -eu\numask 077\ncd "$(dirname "$0")"\n'
            'trap \'printf "%s\\n" "$?" > exit.tmp; mv exit.tmp exit.status\' EXIT\n'
            + library_line + _remote_path(config.python)
            + ' seller_worker.py generate --job "$PWD" --runtime ' + _remote_path(config.runtime)
            + ' --weights ' + _remote_path(config.weights) + '\n')


# jobsubmit is asynchronous. An atomic status file lets the login node report
# completion even when the scheduler has not written its accounting record yet.
WAIT_FOR_CAMPUS = r"""
set -eu
cd "$HOME/$1"
submission=$(jobsubmit -p "$2" -c 3 -m 24G -G 1 -t 0-00:15:00 bash "$PWD/generate.sh")
printf '%s\n' "$submission"
job_id=$(printf '%s\n' "$submission" | sed -nE 's/.*[Jj]ob( ID| id)?[ :=#]+([0-9]+).*/\2/p; /^[0-9]+$/p' | tail -1)
if [ -n "$job_id" ]; then
    trap 'code=$?; if [ "$code" != 0 ]; then tail -c 8192 "$HOME/jobs/$job_id/stderr.log" 2>/dev/null || :; fi' EXIT
fi
deadline=$(( $(date +%s) + 7200 ))
while [ ! -f exit.status ]; do
    if [ -n "$job_id" ]; then
        state=$(sacct -nX -j "$job_id" --format=State -P 2>/dev/null | head -1 || :)
        case "$state" in
            CANCELLED*|FAILED*|TIMEOUT*|OUT_OF_MEMORY*|NODE_FAIL*|PREEMPTED*|BOOT_FAIL*|DEADLINE*) exit 1 ;;
        esac
    fi
    if [ "$(date +%s)" -ge "$deadline" ]; then
        if [ -n "$job_id" ]; then scancel "$job_id" || :; fi
        exit 1
    fi
    sleep 3
done
test "$(cat exit.status)" = 0
"""


def _retrieve(config, job_dir, log):
    host = config.host
    remote = "workspace/.room-ar-trellis/" + uuid.uuid4().hex
    ssh_options = list(SSH_OPTIONS)
    if config.control_path:
        ssh_options.extend(["-o", "ControlPath=" + config.control_path])
    ssh = ["ssh", *ssh_options, host]
    scp = ["scp", "-q", *ssh_options]
    def execute(command, *, script=None, timeout=180):
        subprocess.run(command, input=script, stdout=log, stderr=subprocess.STDOUT,
                       timeout=timeout, check=True)

    with tempfile.TemporaryDirectory(dir=job_dir) as staging:
        stage = Path(staging)
        script = stage / "generate.sh"
        script.write_text(_campus_script(config), encoding="utf-8")
        execute(ssh + ['umask 077 && mkdir -p "$HOME/workspace/.room-ar-trellis" && mkdir "$HOME/' + remote + '"'])
        try:
            execute(scp + [str(job_dir / "input.png"), str(job_dir / "job.json"), str(WORKER),
                           str(script), host + ":" + remote + "/"])
            execute(ssh + ["sh -s -- " + remote + " " + shlex.quote(config.profile)],
                    script=WAIT_FOR_CAMPUS.encode(), timeout=7300)
            execute(scp + [host + ":" + remote + "/raw_model.glb",
                           host + ":" + remote + "/result.json", str(stage) + "/"])
            _verify_result(job_dir, stage)
            # result.json is the commit point; a partial copy is never advertised.
            (stage / "raw_model.glb").replace(job_dir / "raw_model.glb")
            (stage / "result.json").replace(job_dir / "result.json")
        finally:
            try:
                execute(ssh + ['rm -rf "$HOME/' + remote + '"'], timeout=20)
            except (OSError, subprocess.SubprocessError):
                # A cleanup connection failure must not discard a valid model.
                print("GPU 서버 연결 종료 시 임시 폴더 정리를 확인할 수 없습니다.", file=log, flush=True)


def _verify_result(job_dir, results):
    job = load(job_dir / "job.json")
    evidence = load(results / "result.json")
    if (evidence.get("inputSha256") != job["inputSha256"] or evidence.get("model") != MODEL
            or evidence.get("revision") != REVISION or evidence.get("runtimeManifestSha256") != MANIFEST_HASH
            or evidence.get("jobSha256") != sha(job_dir / "job.json")):
        raise ValueError("TRELLIS 결과가 이 작업의 사진 또는 모델 버전과 일치하지 않습니다.")
    verified(results / "raw_model.glb", evidence["glbSha256"])


def run(job_dir, config=None):
    """Write raw_model.glb and result.json. Only a result matching this photo may be reused."""
    job_dir = Path(job_dir).resolve()
    job = load(job_dir / "job.json")
    verified(job_dir / "input.png", job["inputSha256"])
    if (job_dir / "result.json").is_file():
        _verify_result(job_dir, job_dir)
        return
    config = config or backend_config()
    with (job_dir / "generation.log").open("a", encoding="utf-8") as log:
        try:
            if config.host:
                _retrieve(config, job_dir, log)
            else:
                env = {k: v for k, v in os.environ.items() if k != "ROOM_AR_SELLER_TOKEN"}
                if config.library_path:
                    env["LD_LIBRARY_PATH"] = os.pathsep.join(filter(None, (config.library_path, env.get("LD_LIBRARY_PATH"))))
                subprocess.run([config.python, str(WORKER), "generate", "--job", str(job_dir),
                                "--runtime", config.runtime, "--weights", config.weights],
                               check=True, env=env, stdout=log, stderr=subprocess.STDOUT)
                _verify_result(job_dir, job_dir)
        except (subprocess.SubprocessError, OSError) as exc:
            raise RuntimeError("TRELLIS 실행에 실패했습니다. 개발자는 작업 폴더의 generation.log에서 연결과 GPU 상태를 확인해 주세요.") from exc
