"""Explicit USB handoff: forward the exact local viewer port and open it in Chrome."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
from urllib.parse import urlsplit


def android_bridge():
    candidates = [shutil.which("adb")]
    for name in ("ANDROID_HOME", "ANDROID_SDK_ROOT"):
        if os.environ.get(name):
            candidates.append(Path(os.environ[name]) / "platform-tools/adb")
    candidates.append(Path.home() / "Library/Android/sdk/platform-tools/adb")
    return next((str(p) for p in candidates if p and os.access(p, os.X_OK)), None)


def checked_url(value):
    try:
        parsed = urlsplit(value)
        port = parsed.port
    except ValueError:
        port = None
    if (not port or parsed.scheme != "http" or parsed.hostname != "127.0.0.1" or parsed.username
            or parsed.password or parsed.query or parsed.fragment
            or not re.fullmatch(r"/samples|/ar/[A-Za-z0-9_-]{32}/android", parsed.path)):
        raise ValueError("Room-AR가 표시한 Android USB 주소를 사용해 주세요.")
    return port


def connect(value):
    port = checked_url(value)
    adb = android_bridge()
    if not adb:
        raise RuntimeError("Android SDK Platform-Tools(adb)가 없습니다. Mac Chrome의 chrome://inspect/#devices 에서 USB 포트 전달을 설정할 수 있습니다.")
    def run(*arguments):
        try:
            result = subprocess.run([adb, *arguments], capture_output=True, text=True, timeout=15)
        except (OSError, subprocess.TimeoutExpired) as error:
            raise RuntimeError("ADB 실행을 완료하지 못했습니다.") from error
        if result.returncode or "Error:" in result.stdout:
            raise RuntimeError("Android 연결에 실패했습니다. USB 연결과 Chrome 설치를 확인해 주세요.")
        return result.stdout
    devices = [line.split()[0] for line in run("devices").splitlines() if len(line.split()) == 2 and line.split()[1] == "device"]
    expected = os.environ.get("ANDROID_SERIAL")
    if expected: devices = [serial for serial in devices if serial == expected]
    if len(devices) != 1:
        raise RuntimeError("USB 디버깅을 허용한 Android 기기 한 대를 연결하고 잠금 화면을 해제해 주세요.")
    serial = devices[0]
    run("-s", serial, "reverse", f"tcp:{port}", f"tcp:{port}")
    run("-s", serial, "shell", "am", "start", "-a", "android.intent.action.VIEW", "-p", "com.android.chrome", "-d", value)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    args = parser.parse_args()
    try:
        connect(args.url)
    except (RuntimeError, ValueError) as error:
        parser.exit(1, str(error) + "\n")
    print("Android Chrome에서 카메라 AR 페이지를 열었습니다.")
