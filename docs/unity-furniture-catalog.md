# Unity 가구 카탈로그 프로토타입

## 데이터 원본

카탈로그의 단일 원본은 저장소 루트의 `data/furniture_database.json`이다. 이 파일은 다중 시점 3D 복원 파이프라인과 Unity가 함께 사용하는 **v2.0 계약**이며, Unity용 별도 JSON을 사람이 수동으로 관리하지 않는다.

Unity Editor가 열리거나 플레이어 빌드가 시작되면 `FurnitureCatalogSync`가 v2 원본을 `Assets/Resources/furniture_database.json`으로 복사한다. Resources의 파일은 실행용 생성물이며 Git에서 추적하지 않는다. 수동 동기화가 필요하면 Unity 메뉴의 **Room AR > Sync Furniture Catalog**를 실행한다.

## 연결된 기능

- v2 `input.exterior_dimensions_mm`의 폭·깊이·높이를 Unity m 단위로 변환
- 제품 ID를 배치 데이터의 `catalogId`로 보존
- `source.provider`를 제품 목록에 표시해 IKEA 이외 판매처도 지원
- chair, desk, bed, wardrobe 유형을 Unity 기본 형상에 매핑
- 기존 레거시 구조가 남아 있을 경우 `static_dimensions`를 임시 호환 입력으로 처리
- 배치 편집 미리보기를 입력 항목 아래 스크롤 영역에 표시

현재 기본 형상은 실제 복원 메시가 준비되기 전 전체 치수와 배치 흐름을 확인하기 위한 임시 표시다. 옷장과 침대는 우선 외곽 직육면체로 표시하고, 의자와 책상은 유형 기본 비율을 사용한다.

## 확인이 필요한 항목

- Unity 6000.3.19f1에서 스크립트 컴파일 및 카탈로그 자동 동기화
- v2의 네 개발 제품이 목록에 표시되고 mm → m 변환이 맞는지 확인
- 저장 후 다시 열었을 때 `catalogId`와 전체 치수가 유지되는지 확인
- Type B 제품을 추가했을 때 판매처명이 IKEA로 고정되지 않는지 확인
- `reconstruction.artifacts.visual_mesh`가 준비되었을 때 기본 형상 대신 시각 메시를 불러오는 로더 연결
- `reconstruction.artifacts.collision_model`이 준비되었을 때 단순 외곽 충돌 대신 복원 충돌 모델을 사용하는 물리 연결

제품 이미지, 동적 여유 공간, 문·서랍 가동 범위와 부품별 충돌은 아직 연결하지 않았다. 현재 기본 형상은 v2 복원 파이프라인의 `visual_mesh`, `occupancy`, `collision_model` 완료 산출물이 아니다.

## 데이터 수정 시

제품과 전체 치수, 이미지 시점, 복원 결과 경로는 `data/furniture_database.json`에서만 수정한다. `Assets/Resources/furniture_database.json`은 생성물이므로 직접 편집하지 않는다. 평가용 정답 치수는 추론 입력과 분리해 관리한다.
