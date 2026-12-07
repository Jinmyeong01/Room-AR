# 사진에서 가구 모델 생성

학교 GPU에서 검증한 Microsoft TRELLIS-image-large의 이미지 인코더, 샘플러와 삼각형 메시 디코더를 담고 있습니다. 추론은 사진 한 장에서 형상을 생성해 GLB로 저장합니다. 이 폴더의 파일 목록과 체크섬은 `runtime_manifest_clean.json`에 있습니다. `mesh_runtime_clean` 안의 원작자 라이선스는 코드와 함께 보관합니다.

기존 학교 GPU에는 실행 환경과 가중치가 준비되어 있습니다. 판매자 화면의 사진 등록과 GPU 연결 방법은 [판매자 모델 제작 안내](../../server/seller-worker.md)를 참고하세요.

## 다른 Linux CUDA 호스트에 설치

학교에서 확인한 환경은 Python 3.10, PyTorch 2.5.1+cu124, torchvision 0.20.1+cu124, xformers 0.0.28.post3, spconv-cu120 2.3.6입니다. 추론에는 NumPy 1.26.4, trimesh 4.5.3, safetensors 0.4.5, Pillow 10.4.0, scipy, easydict와 tqdm도 사용합니다. 이 환경을 설정한 후 저장소 루트에서 아래 명령으로 고정된 Microsoft TRELLIS 가중치와 Meta DINOv2 체크포인트를 내려받습니다. 데이터 용량은 약 3.9 GB입니다. 내려받은 파일의 SHA-256을 확인한 뒤 다시 실행하면 이전에 받은 파일을 재사용합니다.

```sh
python3 ai/trellis_runtime/install_weights.py "$HOME/room-ar-trellis"
export ROOM_AR_TRELLIS_WEIGHTS="$HOME/room-ar-trellis/weights"
export ROOM_AR_TRELLIS_PYTHON="$(command -v python3)"
```

이 설정을 사진 입력 프로그램이나 등록 서버를 시작할 때 전달합니다. 배경이 투명한 가구 사진 또는 흰 배경에서 가구 전체가 드러난 사진을 사용하세요. 등록 서버와 GPU 작업을 서로 다른 Python 환경에서 실행할 수 있습니다.

[Microsoft TRELLIS 구현](https://github.com/microsoft/TRELLIS/tree/193e0502b5cb3eb5997ec457d5340e95d09b158e) · [고정한 모델 리비전](https://huggingface.co/microsoft/TRELLIS-image-large/tree/25e0d31ffbebe4b5a97464dd851910efc3002d96)
