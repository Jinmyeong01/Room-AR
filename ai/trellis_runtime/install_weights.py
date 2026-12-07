"""Download the pinned image-to-mesh checkpoints into a local GPU installation."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import tempfile
import urllib.request


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(8 * 1024**2), b""):
            result.update(chunk)
    return result.hexdigest()


def fetch(url, path, sha256):
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.is_file():
        if digest(path) != sha256:
            raise ValueError(f"기존 파일이 지정한 모델과 다릅니다. 설치 위치를 확인하세요: {path}")
        return
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as output:
        partial = Path(output.name)
        try:
            with urllib.request.urlopen(url, timeout=120) as response:
                for chunk in iter(lambda: response.read(8 * 1024**2), b""):
                    output.write(chunk)
            output.flush()
            if digest(partial) != sha256:
                raise ValueError("다운로드한 파일의 SHA-256이 다릅니다: " + path.name)
            os.replace(partial, path)
        finally:
            partial.unlink(missing_ok=True)


def install(root):
    lock_path = Path(__file__).resolve().with_name("weights_lock.json")
    if digest(lock_path) != "aba553789118856f88d9d9852a91086674594849cb44c49a236bd16f63d9e9d8":
        raise ValueError("모델 체크섬 목록을 확인하세요.")
    lock = json.loads(lock_path.read_text())
    weights = root / "weights"
    model = lock["model_id"]
    revision = lock["model_revision"]
    snapshot = root / "cache/huggingface" / ("models--" + model.replace("/", "--")) / "snapshots" / revision
    for item in lock["files"]:
        name = item["name"]
        if name == "U2Net":
            continue  # Product cutouts are prepared by the registry before GPU submission.
        if name == "DINOv2":
            path = weights / "auxiliary" / Path(lock["dino_checkpoint"]).name
            url = lock["dino_source"]
        else:
            path = snapshot / name
            url = f"https://huggingface.co/{model}/resolve/{revision}/{name}"
        print("확인 중:", name, flush=True)
        fetch(url, path, item["sha256"])

    pipeline = json.loads((snapshot / "pipeline.json").read_text())
    original_models = pipeline["args"]["models"]
    pipeline["args"]["models"] = {
        key: os.path.relpath(snapshot / original_models[key], weights)
        for key in lock["checkpoint_models"]
    }
    content = (json.dumps(pipeline, indent=2, ensure_ascii=False) + "\n").encode()
    if hashlib.sha256(content).hexdigest() != lock["pipeline_config"]["sha256"]:
        raise ValueError("GPU 모델 설정이 검증된 설정과 다릅니다.")
    # Publish the lock last, after every dependency and the portable config are verified.
    configs = [("pipeline.json", content)]
    existing_lock = weights / "weights_lock.json"
    # Older verified installations record absolute paths for the same checkpoints.
    if not existing_lock.is_file() or digest(existing_lock) != "6fe257daa8d9ac260bb3dcfab236a30bfb36421a693f3796c5cc3a16908610f6":
        configs.append(("weights_lock.json", lock_path.read_bytes()))
    for name, data in configs:
        path = weights / name
        if path.is_file() and path.read_bytes() != data:
            raise ValueError(f"기존 설정이 다릅니다. 새 설치 위치를 선택하세요: {path}")
    for name, data in configs:
        with tempfile.NamedTemporaryFile(dir=weights, delete=False) as output:
            output.write(data)
        Path(output.name).replace(weights / name)
    return weights


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="Installation root for weights and cache directories")
    print(install(parser.parse_args().directory.expanduser().resolve()))
