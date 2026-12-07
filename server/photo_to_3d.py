"""Generate a new GLB with TRELLIS from one furniture photograph."""
import argparse
import math
import os
from pathlib import Path
import sys
import tempfile

from seller_worker import prepare_image_job
from trellis_backend import backend_config, run


def save_upright_model(raw, target):
    import trimesh
    scene = trimesh.load(raw, force="scene", process=False)
    # The TRELLIS mesh uses Z for height. Standalone glTF viewers use Y.
    scene.apply_transform(trimesh.transformations.rotation_matrix(-math.pi / 2, (1, 0, 0)))
    scene.export(target)


def convert_photo(photo, output):
    if not photo.is_file():
        raise ValueError(f"사진 파일을 찾을 수 없습니다: {photo}")
    if output.suffix.lower() != ".glb":
        raise ValueError("결과 파일의 확장자를 .glb로 지정해 주세요.")
    if output.exists():
        raise FileExistsError(f"같은 이름의 파일이 있습니다: {output}")
    config = backend_config()
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as temp:
        job = Path(temp)
        prepare_image_job(photo, job)
        print("사진을 준비했습니다. TRELLIS GPU에서 3D 형상을 생성합니다.", flush=True)
        try:
            run(job, config)
        except RuntimeError:
            log = job / "generation.log"
            if log.is_file():
                with log.open(encoding="utf-8", errors="replace") as stream:
                    print(stream.read()[-1800:], file=sys.stderr)
            raise
        upright = job / "view.glb"
        save_upright_model(job / "raw_model.glb", upright)
        # Link after verification so concurrent invocations cannot overwrite a result.
        os.link(upright, output)


def main():
    parser = argparse.ArgumentParser(description="가구 사진 한 장을 TRELLIS로 3D 파일로 변환합니다.")
    parser.add_argument("photo", type=Path, help="가구 하나가 보이는 상품 사진")
    parser.add_argument("-o", "--output", type=Path, help="결과 GLB 경로 (기본값: 사진과 같은 위치와 이름)")
    args = parser.parse_args()
    output = args.output or args.photo.with_suffix(".glb")
    try:
        convert_photo(args.photo, output)
    except (OSError, ValueError, RuntimeError, ImportError) as exc:
        parser.exit(1, str(exc) + "\n")
    print(f"3D 모델을 저장했습니다: {output.resolve()}")


if __name__ == "__main__":
    main()
