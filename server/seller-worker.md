# 사진 한 장으로 TRELLIS 3D 모델 만들기

판매자 화면에서 상품 옵션과 전체 치수를 입력하고, 가구가 온전히 보이는 투명 배경 PNG 또는 흰 배경 상품 사진을 선택합니다. **사진으로 3D 모델 생성**을 누르면 서버가 해당 사진을 학교 GPU에 보내고, 생성된 형상을 치수에 맞춰 검토 화면에 올립니다. 화면을 다시 열어 같은 초안을 선택하면 진행 상태와 결과를 확인할 수 있습니다. 모델을 돌려 원본과 비교한 뒤 **등록 수락 · 구매자에게 공개**를 누릅니다. 모델 생성은 GPU 한 대에서 차례로 진행합니다.

### 사진 파일만 변환하기

상품 링크나 판매자 초안 없이 사진 한 장으로 GLB를 만들 수도 있습니다. GPU와의 연결은 운영자가 처음에 설정합니다. 작업을 실행하는 Python 환경에 Pillow, numpy와 trimesh를 설치합니다. 판매자 서버에는 scipy와 fast-simplification도 필요합니다.

```sh
python3 server/photo_to_3d.py "/사진/내 의자.jpg" -o "/결과/내 의자.glb"
```

출력은 일반 3D 뷰어에서 열 수 있는 형상 모델입니다. 사진만으로는 실물 크기를 알 수 없어, 실제 크기로 배치하는 단계에서는 판매자가 확인한 치수를 사용합니다. 이 추론 경로는 형상을 생성하며 상품의 무늬나 텍스처를 복원하지 않습니다.

### GPU 연결

학교의 기존 환경을 사용할 때는 등록 서버 또는 사진 변환 프로그램을 시작하는 환경에서 `ROOM_AR_TRELLIS_SSH`에 학교 SSH 계정과 서버 주소를 지정합니다. SSH 키나 이미 인증한 OpenSSH 연결을 사용할 수 있습니다. 비밀번호로 로그인하는 Mac에서는 다음처럼 터미널에서 연결을 열고 같은 터미널에서 프로그램을 실행합니다.

```zsh
export ROOM_AR_TRELLIS_SSH='학교계정@cscloud.login.hufs.ac.kr'
export ROOM_AR_TRELLIS_CONTROL_PATH="$HOME/.ssh/room-ar-gpu.sock"
ssh -M -S "$ROOM_AR_TRELLIS_CONTROL_PATH" -o ControlPersist=45m -fNT "$ROOM_AR_TRELLIS_SSH"
python3 server/demo.py --open
```

SSH 연결이 열린 동안 서버는 작업마다 입력 사진을 전처리하고 학교의 `jobsubmit`으로 NVIDIA GPU에 제출해 결과를 회수합니다. CUDA 장비에서 직접 실행할 때는 [TRELLIS 실행 환경 안내](../ai/trellis_runtime/README.md)를 따릅니다. Mac 앱에서 별도로 준비한 Python 환경을 사용할 때는 `ROOM_AR_REGISTRY_PYTHON`에 판매자 서버용 Python 실행 파일의 절대 경로를 지정합니다.

### 개발자용 단계별 작업

작업을 분리해서 실행하거나 기존 초안의 후보를 수동으로 검수할 때는 아래 명령을 사용합니다.

**신청서 확인 위치**

Mac 앱의 기본 설정에서는 판매자가 저장한 신청서가 그 Mac의 등록 서버에 들어갑니다. 앱에서 **판매자 → 판매자 등록 화면 열기**를 누른 뒤 **등록 초안과 구매자 요청 → 목록 새로고침**을 열면 각 초안의 옵션과 사진 주소, 치수를 확인할 수 있습니다. 로컬 데이터베이스는 `~/Library/Application Support/AR Team/Room AR Prototype/SellerRegistry/products.sqlite3`입니다. 서로 다른 컴퓨터에서 한 목록을 사용하려면 앱의 **서버 연결 설정**에 같은 등록 서버 주소를 지정하고 해당 서버의 판매자 키를 사용합니다.

**개발자가 신청과 사진 확인하기**

Mac 내장 서버를 쓰면 앱을 켜 둔 채 브라우저 주소에서 `/seller`를 뺀 주소를 `REGISTRY`에 입력합니다. 아래 주소는 별도로 실행한 웹 데모의 기본값입니다. 판매자 키 입력란에는 동일 서버의 키를 붙여 넣습니다.

```zsh
REGISTRY='http://127.0.0.1:8765'
read -rs 'ROOM_AR_SELLER_TOKEN?판매자 키: '
export ROOM_AR_SELLER_TOKEN
python3 server/seller_worker.py --registry "$REGISTRY" list
```

목록에는 미공개 초안의 ID·종류·상품명·옵션·상태가 표시됩니다. `awaiting-model`은 모델 제작 대기, `awaiting-review`는 모델이 첨부되어 판매자 수락 대기입니다. `list --state awaiting-model`로 작업 대상을 좁히고 `list --state published`로 공개된 초안을 확인할 수 있습니다. 공개 여부는 판매자가 정합니다.

```zsh
DRAFT_ID='목록에서 복사한 32자리 ID'
python3 server/seller_worker.py --registry "$REGISTRY" show --draft "$DRAFT_ID"
```

`show`는 선택한 초안의 전체·부위 치수(mm), 치수 출처와 번호가 붙은 사진 주소를 표시합니다. 사진 주소에 비공개 접근용 쿼리가 있을 수 있으므로 개발자 화면에서 확인하세요. 상품 옵션에 맞는 사진을 로컬에 저장하고, 그 파일과 출력에 표시된 사진 번호를 다음 단계에 사용합니다.

1. 판매자 화면에서 옵션과 폭·깊이·높이를 확인하고 초안을 저장합니다. 해당 옵션 사진 중 한 장을 선택해 로컬 파일로 준비합니다. 투명 배경 이미지를 권장합니다. 깨끗한 흰 배경을 사용할 때는 배경과 연결된 흰 부분을 자동으로 지우므로 흰 가구의 윤곽을 특히 확인합니다. 여러 물체가 섞인 사진은 해당 제품 마스크로 먼저 분리합니다.
2. 위에서 서버와 판매자 키를 설정한 Mac 터미널에서 아래 명령으로 작업 폴더를 만듭니다. 저장소 루트에서 실행하며 Python에 Pillow가 필요합니다.

   ```sh
   python3 server/seller_worker.py --registry "$REGISTRY" export \
     --draft "$DRAFT_ID" --image "$HOME/Downloads/product-front.png" --photo-index 0 --job /tmp/roomar-product-job
   ```

   `--photo-index`는 초안의 사진 순서이며 0부터 시작합니다. 생성된 `input.png`를 열어 배경, 가구 전체, 다리 사이의 빈 공간을 확인합니다. `job.json`에는 초안과 입력의 해시, 확인된 전체·부위 치수(`measurementsMm`, mm)를 기록합니다. 부위 치수는 개발자가 생성 결과와 대조할 참고값입니다. 현재 TRELLIS는 사진을 입력으로 사용하고, 앱용 변환에서 전체 폭·깊이·표시 높이를 맞춥니다. 사진 주소와 판매자 토큰은 포함하지 않습니다. 입력 사진은 판매자가 해당 옵션의 사진임을 확인해야 합니다.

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
   python3 server/seller_worker.py --registry "$REGISTRY" attach --job /tmp/roomar-product-job
   ```

   서버에서 읽은 해당 옵션의 폭·깊이·표시 높이를 적용하고 최대 18,000면으로 줄입니다. 침대는 저장된 프레임 높이를 보존하고 표시 높이가 따로 있으면 그 값으로 모델을 맞춥니다. 같은 초안의 모델이 작업 중에 바뀌면 첨부를 중단합니다. 판매자 화면에서 초안을 다시 열어 모델의 다리 개수, 실루엣, 빈 공간과 정면 방향을 확인하고 게시합니다. 구매자 조회에는 게시된 모델만 나옵니다.
