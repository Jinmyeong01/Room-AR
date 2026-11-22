# Unity 가구 카탈로그 프로토타입

## 데이터 원본

팀 상품의 원본은 저장소 루트의 `data/furniture_database.json`이다. 이 파일은 다중 시점 3D 복원 파이프라인과 Unity가 함께 사용하는 **v2.0 계약**이다.

Unity Editor가 열리거나 플레이어 빌드가 시작되면 `FurnitureCatalogSync`가 v2 원본을 `Assets/Resources/furniture_database.json`으로 복사한다. Resources의 파일은 실행용 생성물이며 Git에서 추적하지 않는다. 수동 동기화가 필요하면 Unity 메뉴의 **Room AR > Sync Furniture Catalog**를 실행한다.

앱은 동기화된 팀 데이터를 번들 카탈로그 `Assets/Resources/FurnitureCatalog.json`에 상품 ID로 결합한다. 같은 상품의 공개 외곽 치수와 판매처 정보는 팀 데이터를 사용한다. 번들에 등록된 다른 상품과 기존 상품에 연결된 경량 메시, 메시 전용 높이와 형상 안내는 함께 제공한다. 동기화된 파일을 사용할 수 없으면 번들 카탈로그로 실행된다.

## 연결된 기능

- v2 `input.exterior_dimensions_mm`의 폭·깊이·높이를 Unity m 단위로 변환. 별도 메시 높이가 등록된 상품은 해당 높이를 배치에 적용하고 공개 치수와의 차이를 제품 안내에 표시
- 제품 ID를 배치 데이터의 `catalogId`로 보존
- `source.provider`를 제품 목록에 표시해 IKEA 이외 판매처도 지원
- chair, desk, bed, wardrobe 유형을 Unity 기본 형상에 매핑
- 레거시 `static_dimensions`를 호환 입력으로 받아 기록된 좌판·상판·다리·서랍 제원을 기본 형상에 사용
- 배치 편집 미리보기와 조작 도구를 입력 항목 아래 스크롤 영역에 표시

경량 메시가 등록된 상품은 해당 메시로 배치한다. 메시가 없는 옷장과 침대는 외곽 직육면체로 표시하며, 의자와 책상은 알려진 부위 제원과 유형별 기본 비율을 사용한다. [경량 메시 통합 안내](../app/docs/lightweight-mesh-integration.md)

## 확인이 필요한 항목

- Unity 6000.3.19f1에서 스크립트 컴파일 및 카탈로그 자동 동기화
- v2의 네 개발 제품이 목록에 표시되고 mm → m 변환이 맞는지 확인
- 저장 후 다시 열었을 때 `catalogId`와 전체 치수가 유지되는지 확인
- 여러 판매처의 팀 상품을 추가했을 때 v2에 기록된 판매처명이 표시되는지 확인
- `reconstruction.artifacts.collision_model`이 준비되었을 때 단순 외곽 충돌 대신 복원 충돌 모델을 사용하는 물리 연결

제품 이미지, 동적 여유 공간, 문·서랍 가동 범위와 부품별 충돌은 아직 연결하지 않았다. 현재 기본 형상은 v2 복원 파이프라인의 `visual_mesh`, `occupancy`, `collision_model` 완료 산출물이 아니다.

## 데이터 수정 시

팀 상품의 제원, 이미지 시점, 복원 결과 경로는 `data/furniture_database.json`에서 수정한다. `Assets/Resources/furniture_database.json`은 동기화로 생성된다. 번들 카탈로그의 상품과 메시 업데이트는 [카탈로그 안내](../app/docs/catalog-guide.md)를 따른다. 평가용 정답 치수는 추론 입력과 분리해 관리한다.
