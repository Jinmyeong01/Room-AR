"""Run the same bounded CPU CubiCasa analysis as the Unity editor."""
import base64
import hashlib
import json
import os
import subprocess
import tempfile
import threading
from pathlib import Path

APP = Path(__file__).resolve().parents[1] / "app"
SLOT = threading.BoundedSemaphore(1)

def analyze_image(image):
    if not image or len(image) > 8 * 1024**2 or not (image.startswith(b"\x89PNG\r\n\x1a\n") or image.startswith(b"\xff\xd8\xff")):
        raise ValueError("8 MB 이하 PNG 또는 JPG 파일을 선택해 주세요.")
    settings = Path(os.getenv("ROOM_AR_FLOORPLAN_CONFIG", str(APP / "UserSettings/floorplan-ai.json")))
    try:
        config = json.loads(settings.read_text())
        python, model = Path(config["python"]), Path(config["modelDir"])
        if not python.is_file() or not model.is_dir():
            raise ValueError()
    except (OSError, ValueError, KeyError, TypeError):
        raise RuntimeError("서버의 도면 분석 환경을 먼저 설정해 주세요.") from None
    if not SLOT.acquire(blocking=False):
        raise RuntimeError("다른 도면을 분석하고 있습니다. 잠시 후 다시 시도해 주세요.")
    try:
        with tempfile.TemporaryDirectory(prefix="room-plan-") as temp:
            path = Path(temp)
            source, result = path/"input.image", path/"result.json"
            source.write_bytes(image)
            try:
                process = subprocess.run([str(python),str(APP/"Tools/floorplan-ai/analyze.py"),"--image",str(source),
                                          "--model-dir",str(model),"--output",str(result)], cwd=path,
                                         env={**os.environ,"PYTHONNOUSERSITE":"1"},capture_output=True,timeout=180)
            except (subprocess.TimeoutExpired, OSError):
                raise RuntimeError("도면 분석을 완료하지 못했습니다. 서버 설정을 확인해 주세요.") from None
            if process.returncode:
                raise ValueError("도면에서 벽과 방을 읽지 못했습니다. 선명한 도면을 선택해 주세요.")
            plan = json.loads(result.read_bytes())
            if plan["imageSha256"] != hashlib.sha256(image).hexdigest():
                raise RuntimeError("분석 결과의 도면이 일치하지 않습니다.")
            plan["previewBase64"] = base64.b64encode((path/"result.overlay.png").read_bytes()).decode("ascii")
            return plan
    finally:
        SLOT.release()

