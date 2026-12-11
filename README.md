# Room-AR

최종 발표에서 시연한 가구 배치 앱입니다. Mac에서 방 크기에 맞춰 가구를 놓고, iPhone 카메라로 실제 공간에서 가구의 크기와 간격을 확인할 수 있습니다.

[발표용 Mac 빌드 다운로드 (ZIP)](https://github.com/Jinmyeong01/Room-AR/releases/download/v0.3.3/Room-AR-0.3.3-macOS-universal.zip) · [상세 실행 안내](docs/demo.md)

## Mac에서 실행하기

1. 위 링크에서 ZIP 파일을 받아 압축을 풀고, 폴더 안의 Room-AR-Demo.app을 엽니다.
2. 첫 화면에서 구매자 → 샘플 방 체험을 선택합니다. 방이 열리면 추가 → 제품 목록을 누릅니다. 발표에서 사용한 릴레세테르(LILLESÄTER) 소파는 의자 탭에 있습니다.
3. 제품 카드를 누르면 방에 가구가 놓입니다. 가구를 끌어 위치를 옮기고, −15° 또는 +15° 버튼으로 방향을 맞춥니다.

기본 가구 60종과 판매자가 공개한 가구 6종은 학교 계정 없이 바로 배치할 수 있습니다. 앱은 macOS 12 이상의 Intel Mac과 Apple Silicon Mac에서 실행되며, Unity를 따로 설치할 필요가 없습니다.

## iPhone에서 배치 확인하기

Mac과 iPhone을 같은 Wi-Fi에 연결합니다. Mac의 배치 편집 화면에서 AR로 확인 → 배치 전체 AR을 누르면 QR 코드가 나타납니다. iPhone 카메라로 코드를 읽고 ‘Safari에서 배치 전체 AR 보기’를 선택한 뒤 바닥을 비추면 Mac에서 놓은 가구들이 같은 간격과 방향으로 나타납니다. iPhone AR을 사용하려면 Mac에 Python 3가 설치되어 있어야 합니다. AR을 보는 동안에는 Mac 앱을 켜 둡니다.

## 새 IKEA 가구 등록하기

판매자 화면에 IKEA 코리아 상품 링크를 붙여넣으면 상품명과 치수, 사진을 불러옵니다. 가구 전체가 보이는 사진 한 장을 고르면 학교 GPU에서 TRELLIS가 3D 모델을 생성합니다. 판매자가 원본 사진과 모델을 비교한 뒤 공개하면 같은 Mac의 구매자 목록에서 그 가구를 찾아 배치할 수 있습니다.

새 모델을 만들 때는 Mac에 Python 3.9 이상이 설치되어 있어야 하며, 본인의 한국외대 클러스터 계정에 GPU 작업 제출 권한이 있어야 합니다. 첫 로그인부터 상품 공개까지의 순서는 [새 IKEA 상품 등록 안내](docs/demo.md#새-ikea-상품을-3d-가구로-만들기)에 정리했습니다.

## 개발 자료

[프로젝트 개발 기록](docs/README.md) · [사진으로 3D 모델을 생성하는 과정](server/seller-worker.md) · [도면 분석 환경 설정](app/docs/floorplan-ai-integration.md)
