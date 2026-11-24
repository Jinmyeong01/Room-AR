# 판매자 초안의 가구 사진을 학교 GPU에서 처리하기

판매자 검수 도구가 발급한 초안 ID와 해당 옵션의 상품 사진 한 장을 사용합니다. 구매자 앱은 이 작업을 실행하지 않습니다. 새 사진을 일반 가구에 적용하는 명령을 제공하며 실제로 써도 되는 모델인지는 판매자가 원본과 비교한 뒤 결정합니다.

1. 판매자 화면에서 옵션과 폭·깊이·높이를 확인하고 초안을 저장합니다. 해당 옵션 사진 중 한 장을 선택해 로컬 파일로 준비합니다. 투명 배경 이미지를 권장합니다. 깨끗한 흰 배경을 사용할 때는 배경과 연결된 흰 부분을 자동으로 지우므로 흰 가구의 윤곽을 특히 확인합니다. 여러 물체가 섞인 사진은 해당 제품 마스크로 먼저 분리합니다.
2. Mac의 저장소 루트에서 아래 명령으로 작업 폴더를 만듭니다. 서버가 발급한 판매자 토큰은 현재 셸의 `ROOM_AR_SELLER_TOKEN` 환경 변수에 설정합니다. 셸 기록에 값을 남기지 않으려면 zsh에서 `read -rs 'ROOM_AR_SELLER_TOKEN?판매자 토큰 입력: '` 다음 `export ROOM_AR_SELLER_TOKEN`을 실행합니다. Python에 Pillow가 필요합니다.

   ```sh
   python3 server/seller_worker.py export \
     --draft <초안ID> --image <선택한_상품사진.png> --photo-index 0 --job /tmp/roomar-product-job
   ```

   `--photo-index`는 초안의 사진 순서이며 0부터 시작합니다. 생성된 `input.png`를 열어 배경, 가구 전체, 다리 사이의 빈 공간을 확인합니다. `job.json`에는 초안과 입력의 해시를 기록합니다. 사진 주소와 판매자 토큰은 포함하지 않습니다. 입력 사진은 판매자가 해당 옵션의 사진임을 확인해야 합니다.

3. 준비된 작업 폴더와 `server/seller_worker.py`를 기존 TRELLIS 환경이 있는 학교 클러스터로 복사합니다. GPU가 배정된 실행 환경에서 아래 명령을 사용합니다. 기존 학교 실험 환경을 그대로 쓰는 예시입니다.

   ```sh
   campus_gpu="$HOME/workspace/furniture-auto3d-20261116"
   export LD_LIBRARY_PATH="$campus_gpu/hunyuan/system-libs/usr/lib/x86_64-linux-gnu:${LD_LIBRARY_PATH:-}"
   "$campus_gpu/trellis1/venv/bin/python" server/seller_worker.py generate \
     --job ./roomar-product-job \
     --runtime "$HOME/workspace/trellis-commercial-20261119" \
     --weights "$campus_gpu/trellis1/weights"
   ```

   작업은 기존 `run_clean.py`, 실행 코드 목록, 모델 설정과 가중치의 SHA-256을 확인한 후 CUDA로 TRELLIS-image-large를 실행합니다. 단일 시점 25단계, seed 42, 메시 전용 출력입니다. 생성된 `raw_model.glb`와 `result.json`에 입력·출력 해시, 면 개수와 실행 시간이 기록됩니다. 클러스터에서 판매자 서버에 접속할 필요가 없습니다. 학교의 기존 환경이 삭제되었으면 먼저 승인된 학교 실행 환경을 복구해야 합니다.

4. `raw_model.glb`와 `result.json`만 Mac의 **원래 작업 폴더**로 돌려받습니다. Mac에 `numpy`, `scipy`, `trimesh`, `fast-simplification`을 준비하고 아래 명령으로 모델을 초안에 첨부합니다.

   ```sh
   python3 server/seller_worker.py attach --job /tmp/roomar-product-job
   ```

   서버에서 읽은 해당 옵션의 폭·깊이·표시 높이를 적용하고 최대 18,000면으로 줄입니다. 침대는 저장된 프레임 높이를 보존하고 표시 높이가 따로 있으면 그 값으로 모델을 맞춥니다. 같은 초안의 모델이 작업 중에 바뀌면 첨부를 중단합니다. 판매자 화면에서 초안을 다시 열어 모델의 다리 개수, 실루엣, 빈 공간과 정면 방향을 확인하고 게시합니다. 구매자 조회에는 게시된 모델만 나옵니다.

`export`와 `attach` 검사는 실제 이미지와 시험용 GLB로 수행했습니다. 학교 GPU에서 새 상품을 생성하는 경로는 기존에 검증된 잠금 버전을 호출하며 이번 통합에서 새로운 CUDA 추론 실행은 검증 대상에 남아 있습니다.
