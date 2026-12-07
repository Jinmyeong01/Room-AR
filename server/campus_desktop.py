"""Optional Finder-launched demo configuration and interactive campus GPU login."""
from contextlib import contextmanager
from dataclasses import dataclass, replace
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import socket
import signal
import stat
import subprocess
import sys
import tempfile
import time


CONFIG = ".roomar-campus.json"
LOGIN_MESSAGE = "학교 GPU 로그인 대기 중입니다. 열린 Mac 터미널에서 학교 계정 비밀번호를 입력하세요. 취소하려면 Ctrl+C를 누르세요."
RETRY = "학교 GPU 로그인을 완료하지 못했습니다. 앱에서 같은 사진으로 다시 시도하고 터미널에 로그인해 주세요."


def trusted(path, mode):
    try:
        info = path.lstat()
        return (stat.S_IFMT(info.st_mode) == mode and info.st_uid == os.getuid()
                and not info.st_mode & 0o022)
    except FileNotFoundError:
        return False


def private_runtime():
    folder = Path("/private/tmp") / f"room-ar-ssh-{os.getuid()}"
    folder.mkdir(mode=0o700, exist_ok=True)
    if not trusted(folder, stat.S_IFDIR) or stat.S_IMODE(folder.stat().st_mode) != 0o700:
        raise ValueError("이 Mac 계정의 GPU 연결 폴더를 확인해 주세요.")
    return folder


def connected(host, socket):
    if not socket or not trusted(Path(socket), stat.S_IFSOCK):
        return False
    try:
        return subprocess.run(["/usr/bin/ssh", "-F", "/dev/null", "-S", str(socket), "-O", "check", host],
                              stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                              timeout=4).returncode == 0
    except (OSError, subprocess.TimeoutExpired):
        return False


@contextmanager
def login_lock(path):
    import fcntl
    with os.fdopen(os.open(path, os.O_WRONLY | os.O_NOFOLLOW | os.O_CREAT, 0o600), "w") as file:
        fcntl.flock(file, fcntl.LOCK_EX)
        yield


def alive(pid):
    try:
        os.kill(pid, 0)
        return True
    except ProcessLookupError:
        return False


def login_in_terminal(directory, host, socket, owner):
    # Only OpenSSH reads the password from the controlling Terminal.
    print("Room AR · 학교 GPU 로그인\n" + host + "\n비밀번호를 입력하고 Return을 누르세요. 입력한 글자는 표시되지 않습니다. 취소는 Ctrl+C입니다.", flush=True)
    (directory / "started").write_text(str(os.getpid()))
    args = ["/usr/bin/ssh", "-F", "/dev/null", "-M", "-S", str(socket), "-o", "ControlPersist=45m",
            "-o", "StrictHostKeyChecking=yes", "-o", "ForwardAgent=no", "-o", "ForwardX11=no",
            "-o", "ConnectTimeout=15", "-o", "NumberOfPasswordPrompts=2", "-o", "ServerAliveInterval=30",
            "-fNT", host]
    result = "failed"
    child = None
    def interrupted(signum, frame):
        raise KeyboardInterrupt
    signal.signal(signal.SIGHUP, interrupted)
    signal.signal(signal.SIGTERM, interrupted)
    try:
        child = subprocess.Popen(args)
        while child.poll() is None:
            if not directory.exists() or not alive(owner):
                break
            time.sleep(.25)
        if child.poll() == 0 and connected(host, socket):
            result = "ready"
    except KeyboardInterrupt:
        result = "cancelled"
    finally:
        if child is not None and child.poll() is None:
            child.terminate()
            try:
                child.wait(timeout=2)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()
        if directory.exists():
            (directory / "finished.tmp").write_text(result)
            (directory / "finished.tmp").replace(directory / "finished")
    print("로그인했습니다. 앱으로 돌아가세요." if result == "ready" else RETRY, flush=True)


def request_login(host, target, runtime):
    with tempfile.TemporaryDirectory(prefix="login-", dir=runtime) as temporary:
        folder = Path(temporary)
        script = folder / "학교_GPU_로그인.command"
        args = [sys.executable, "-I", str(Path(__file__).resolve()), "--login",
                str(folder), host, str(target), str(os.getpid())]
        script.write_text("#!/bin/zsh\nexec " + shlex.join(args) + "\n")
        script.chmod(0o700)
        try:
            subprocess.run(["/usr/bin/open", "-a", "Terminal", str(script)], check=True,
                           timeout=10, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        except (OSError, subprocess.SubprocessError) as exc:
            raise RuntimeError("GPU 로그인 터미널을 열 수 없습니다. Mac 터미널 앱을 열어 둔 뒤 같은 사진으로 다시 시도해 주세요.") from exc
        deadline = time.monotonic() + 180
        while time.monotonic() < deadline:
            if (folder / "finished").is_file():
                if (folder / "finished").read_text() == "ready" and connected(host, target):
                    return
                raise RuntimeError(RETRY)
            try:
                pid = int((folder / "started").read_text())
                if not alive(pid):
                    raise RuntimeError(RETRY)
            except (FileNotFoundError, ValueError):
                pass
            time.sleep(.4)
        raise RuntimeError("GPU 로그인 대기 시간이 끝났습니다. " + RETRY)


def remove_stale_socket(target):
    if not target.exists():
        return
    if trusted(target, stat.S_IFSOCK):
        # A dead control master can leave its Unix socket on disk. Verify the
        # kernel refuses connections before removing only our own stale socket.
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as probe:
            probe.settimeout(2)
            try:
                probe.connect(str(target))
            except ConnectionRefusedError:
                target.unlink(missing_ok=True)
                return
            except FileNotFoundError:
                return
            except OSError:
                pass
    raise RuntimeError("이전 GPU 연결이 응답하지 않습니다. 잠시 후 같은 사진으로 다시 시도해 주세요.")


@dataclass(frozen=True)
class Campus:
    root: Path
    host: str
    profile: str
    previous: str

    def configure(self):
        os.environ.setdefault("ROOM_AR_TRELLIS_SSH", self.host)
        os.environ.setdefault("ROOM_AR_TRELLIS_PROFILE", self.profile)

    def authorize(self, config, progress):
        if config.host != self.host:
            return config  # Explicit backend override.
        for candidate in (config.control_path, self.previous):
            if connected(self.host, candidate):
                return replace(config, control_path=candidate)
        runtime = private_runtime()
        target = runtime / (hashlib.sha256(self.host.encode()).hexdigest()[:16] + ".sock")
        with login_lock(target.with_suffix(".lock")):
            if not connected(self.host, target):
                remove_stale_socket(target)
                progress(LOGIN_MESSAGE)
                request_login(self.host, target, runtime)
                progress("")
        return replace(config, control_path=str(target))


def packaged(script):
    module = Path(script).resolve()
    bundle = next((p for p in module.parents if p.suffix == ".app"), None)
    if not bundle or module.relative_to(bundle).parts != ("Contents","Resources","Data","StreamingAssets","PhoneAR","desktop_registry.py"):
        return None
    settings = bundle.parent / CONFIG
    if not settings.exists():
        return None
    if not trusted(settings, stat.S_IFREG) or settings.stat().st_size > 4096:
        raise ValueError("Mac 데모의 학교 GPU 설정 파일을 확인해 주세요.")
    values = json.loads(settings.read_bytes())
    if not isinstance(values, dict):
        raise ValueError("Mac 데모의 학교 GPU 설정 형식을 확인해 주세요.")
    host = values.get("ssh", "")
    profile = values.get("profile", "4000ada")
    previous = values.get("previousControlPath", "")
    if (not isinstance(host, str) or not re.fullmatch(r"[a-zA-Z0-9][\w.-]*@cscloud\.login\.hufs\.ac\.kr", host, re.ASCII)
            or not isinstance(profile, str) or not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_-]*", profile)
            or not isinstance(previous, str) or (previous and not Path(previous).is_absolute())):
        raise ValueError("Mac 데모의 학교 계정·GPU 설정을 확인해 주세요.")
    return Campus(bundle.parent, host, profile, previous)


if __name__ == "__main__" and len(sys.argv) == 6 and sys.argv[1] == "--login":
    login_in_terminal(Path(sys.argv[2]), sys.argv[3], Path(sys.argv[4]), int(sys.argv[5]))
