# Room AR prototype

대상: Galaxy S25 / Android 15, Unity 6000.3.19f1. Android 빌드 진입점은 `CatalogValidation.Android`, 출력은 `Builds/RoomPrototype-0.3.1.apk`입니다.

Unity Hub에서 이 폴더를 열고 Assets/Prototype.unity 씬에서 Play를 누르세요.

## 현재 기능

- 앱 전용 아이콘과 문구 없는 시작 화면, Android 기기 뒤로가기 및 미저장 변경 확인
- 0.3.1 변경·검증·실기기 확인 항목은 [릴리스 문서](docs/releases/0.3.1.md)를 참조하세요.

- 제품 카탈로그 14종 선택 및 mm 제원 기반 배치. 입력 자료와 갱신 방법은 [카탈로그 안내](docs/catalog-guide.md)를 참조하세요.
- 기기 내 프로젝트 JSON 저장·불러오기, 방 치수 입력
- 책상·의자·침대 기본 형상, 위치·회전·크기 수치 편집, 평면/3D 전환
- 가상 제거·복원, 회전된 외곽 기준 방 경계 검사
- 미니멀한 공통 UI, 고정 미리보기와 스크롤 편집 패널, 저장 상태·오류 안내
- 버튼으로 시작하는 카메라 AR: 권한·서비스 확인, 바닥/벽 인식, 기준 모서리·깊이 방향 지정, 실제 크기의 기존 배치 표시
- AR 위치·회전 수정 및 같은 배치에 저장, 추적 중단·백그라운드 복귀 시 기준점 재확인

## AR 사용 순서
배치 편집 → 검토·저장 → **AR로 확인** → **카메라 AR 시작**(미저장 상태면 저장 후 시작) → 바닥 인식 → 기준 모서리 → 깊이 방향 벽 → 외곽 확인 → AR 배치 확인·수정 → 확인 완료·저장.

카메라 AR은 Android의 ARCore와 iPhone·iPad의 ARKit을 사용합니다. 기기 미지원·권한 거부·서비스 오류 시 3D 편집으로 돌아갈 수 있습니다. 가구를 방에 맞춰 자동 축소하지 않습니다. 가림 처리는 적용하지 않습니다.

## iPhone·iPad / Mac 빌드

ARKit 6.7.1, iOS/iPadOS 15 이상, ARM64, Metal 대상으로 구성했습니다. Unity 메뉴 `Room Prototype > Build iOS Xcode Project` 또는 `AppleBuild.Export`로 `Builds/iOS-0.3.1`에 Xcode 프로젝트를 생성합니다. 최종 네이티브 빌드·서명·설치는 Mac의 Xcode에서 진행합니다. `docs/ios-mac-guide.md`에 전송·설치 절차와 실기기 확인 항목이 있습니다. 0.3.1의 Android 버전 코드는 5, iOS 빌드 번호는 3입니다.

## 범위와 검증
AI 도면 분석·업로드, 부위별 충돌, 문·통로·착석 공간 검사, 프로젝트 삭제는 아직 구현되지 않았습니다. 전체 Notion 명세 완료본은 아닙니다.

Windows 실행 화면에서 UI를 검토했고, 수치 편집·JSON 저장/복원·리비전·기준점 계산·추적 없는 AR 확인 차단을 검사했습니다. 실제 S25의 카메라 영상, 평면 인식, 앵커 안정성, 키보드 및 권한·백그라운드 동작은 기기 검증이 필요합니다. 상세 절차는 `docs/ar-testing.md`에 있습니다.

저장 경로: `Application.persistentDataPath` 아래 프로젝트 ID별 JSON과 `.bak`. 길이 단위 m, Y축 위, X/Z 바닥 평면, 회전 degree. AR 기준점은 세션에만 유지하며 재진입 시 다시 지정합니다.

디자인 기준: `docs/design-system.md`. UI 캡처: `UIReview/`. 검토용 Windows 캡처 도구는 Android에 포함되지 않습니다.

`Korean.ttf`는 기존 개발용 맑은 고딕입니다. 외부 배포 전 재배포 가능한 글꼴과 라이선스로 교체해야 합니다.


