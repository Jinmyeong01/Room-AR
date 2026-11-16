# 가구 카탈로그 갱신

앱은 Unity의 `Assets/Resources/FurnitureCatalog.json`을 읽는다. 카탈로그는 빌드 시점의 오프라인 사본이다. 제품을 선택하면 기본 형상을 만들고, 프로젝트 저장 파일에는 제품 ID와 사용자가 편집한 치수·위치·회전이 기록된다. 부품 비율은 설치된 버전의 카탈로그에서 가져온다.

## 입력 자료

- [가구 제원 및 검증 데이터셋](https://docs.google.com/spreadsheets/d/15fN65pO-Z_3DFk38uBOcFYQPPqc-ZZ0JN7HAv4jg32I/edit)의 `2_AI_입력용_Input` 탭에서 8종을 가져온다. Type A의 실제 부위 도면값은 별도 GT 탭에서 오차 평가에 쓴다. 앱에는 입력 탭의 공개 치수만 포함한다.
- [팀 저장소의 가구 데이터베이스](https://github.com/Jinmyeong01/Room-AR/blob/d71e038f4c4798405132a41c702ab56074fa9349/data/furniture_database.json)에서 4종의 외곽 치수와 상품 출처를 가져온다.
- `Tools/catalog/examples.json`의 2종은 데이터파트 Unity 연동 기록에 근거한다. MILLBERGET은 최저 높이, LINNMON/ADILS + HELMER는 상판과 다리의 합산 높이를 사용한다.

## 갱신 방법

Python과 openpyxl을 사용할 수 있는 환경에서 스프레드시트를 XLSX로 내려받고, 팀 저장소의 JSON을 준비한다. Unity 프로젝트 루트에서 실행한다.

```sh
python Tools/catalog/catalog.py input.xlsx furniture_database.json Tools/catalog/examples.json Assets/Resources/FurnitureCatalog.json
```

원본 치수는 mm이며 Unity 배치 단위는 m다. 침대 프레임 높이에 매트리스를 더하지 않는다. 서로 다른 상품이 같은 이미지 URL을 가리키면 앱 카탈로그에서 해당 이미지 주소를 비운다. 현재 UI는 이미지를 다운로드하지 않는다. 제품 형상은 제원 기반 미리보기이며 AI 복원·부위 충돌 판정은 별도 개발 범위다.
