# Room-AR 앱 프로토타입

방·가구 치수를 입력해 배치를 편집하고, 저장한 배치안을 실제 공간에서 AR로 확인하는 Unity 앱입니다.

## 개발 환경

| 항목 | 프로젝트에 기록된 버전 |
| --- | --- |
| Unity Editor | **6000.3.19f1** |
| AR Foundation | 6.7.1 |
| ARCore XR Plug-in | 6.7.1 |
| ARKit XR Plug-in | 6.7.1 |
| Universal Render Pipeline | 17.0.1 |

Unity 버전은 `ProjectSettings/ProjectVersion.txt`, 패키지는 `Packages/manifest.json`과 `Packages/packages-lock.json`을 기준으로 맞춥니다. 버전 변경은 별도 작업으로 검토합니다.

## 현재 데모

도면 이미지 또는 직접 입력으로 방을 만들고, 등록한 가구를 선택하거나 링크로 찾아 배치합니다. 이동·회전·저장 후 동일한 형상을 AR에서 확인할 수 있습니다. 의자·책상·침대·옷장마다 15종씩, 총 60개 경량 메시를 제공합니다. 상품 모델 14종 중 4종에는 TRELLIS 결과를 적용했습니다. 공개 디자인 46종은 원작 카탈로그의 설계 치수를 사용합니다. 샘플 도면과 Mac 배치 연습을 함께 제공합니다. [판매자 등록 · 구매자 조회 · AR 시연](../docs/demo.md)

11월 22일 기준 Unity Play 검사 263개 통과 기록은 [이전 버전 통합 기록](../docs/integration-2026-11-22.md)에 있습니다.

## Unity에서 프로젝트 열기

1. GitHub Desktop에서 저장소를 Clone하거나 최신 변경을 받습니다. 데모 공유본을 사용하는 경우 압축을 풀어 주세요.
2. Unity Hub에서 **6000.3.19f1**을 설치합니다. Android 빌드에는 Android Build Support와 해당 모듈의 SDK·NDK Tools, OpenJDK가 필요합니다. iOS 내보내기에는 iOS Build Support가 필요합니다.
3. Unity Hub의 프로젝트 추가 기능에서 저장소 최상위가 아닌 **`Room-AR/app` 폴더**를 선택합니다. 그 안에 `Assets`, `Packages`, `ProjectSettings`가 있어야 합니다.
4. 프로젝트를 열고 패키지 다운로드와 에셋 가져오기가 끝날 때까지 기다립니다.
5. Console에 컴파일 오류가 없는지 확인합니다. 오류가 있으면 첫 번째 오류와 Unity 버전을 기록합니다.
6. Project 창에서 **`Assets/Prototype.unity`**를 열고 Play를 누릅니다. 이 씬은 비어 있어도 정상이며, `RoomPrototype.Boot()`가 실행 시 앱 화면을 생성합니다.
7. 새 프로젝트에서 **도면 없이 직접 만들기**를 선택하면 방 모양 선택 → 벽 드래그와 실측 치수 입력 → 문·창문 추가 및 이동 → **설정 완료 · 3D 가구 배치** 순서로 진행합니다. 배치 화면의 **추가**에서 가구를 선택하고 **기기에 저장**한 뒤 목록에서 다시 열 수 있습니다. **도면이 있어요** 경로에서는 PNG/JPG 선택 후 자동 분석을 기다리고 도면 전체의 실제 너비와 벽 높이를 확인합니다. 분석 환경 설치는 [도면 AI 연동](docs/floorplan-ai-integration.md)을 참고합니다. 각 단계의 **이전** 버튼은 작성 내용을 유지합니다.

Mac에서 가구 선택 후 **AR로 확인**을 누르면 해당 가구를 휴대폰으로 넘기는 QR이 열립니다. iPhone은 Safari에서, Android는 데모용 연결 앱과 Chrome에서 실제 바닥에 가구를 놓습니다. [카메라 AR 시연 순서](../docs/demo.md)

## Android APK 만들기

현재 빌드 진입점은 `Assets/Editor/CatalogValidation.cs`의 **`CatalogValidation.Android`**입니다. 전용 Android 빌드 메뉴는 아직 등록되어 있지 않으므로 아래 명령으로 실행합니다.

프로젝트를 한 번 정상적으로 연 뒤 Unity Editor를 닫고, 터미널의 현재 폴더를 저장소의 **`app` 폴더**로 옮긴 상태에서 실행합니다. Unity 설치 위치가 다르면 실행 파일 경로를 수정합니다.

### macOS 터미널

```bash
mkdir -p Builds
"/Applications/Unity/Hub/Editor/6000.3.19f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -quit \
  -projectPath . \
  -buildTarget Android \
  -executeMethod CatalogValidation.Android \
  -logFile Builds/android-build.log
```

### Windows PowerShell

```powershell
New-Item -ItemType Directory -Force Builds | Out-Null
& "C:\Program Files\Unity\Hub\Editor\6000.3.19f1\Editor\Unity.exe" `
  -batchmode -quit `
  -projectPath . `
  -buildTarget Android `
  -executeMethod CatalogValidation.Android `
  -logFile Builds/android-build.log
```

- 성공하면 `app/Builds/RoomPrototype-0.3.2.apk`가 생성됩니다.
- 빌드 로그: `app/Builds/android-build.log`
- Android 빌드는 버전 0.3.2, 버전 코드 6이며 Android 10 이상(API 29), ARM64용 Development Build입니다.
- 앱 식별자: `com.arteam.roomprototype`
- AR 테스트는 ARCore 지원 Android 기기에서 진행합니다. 기존 팀 테스트 기준은 Galaxy S25 / Android 15입니다.

Android에서 도면을 편집할 때 앱의 목표는 60FPS입니다. 카메라 AR에서는 AR Foundation이 지원 기기의 AR 세션 프레임률에 맞추고, AR을 종료하면 편집 화면의 목표로 돌아옵니다. 실제 프레임률은 기기와 장면에 따라 달라집니다.

실기기에서 확인하려면 Unity Profiler를 실행 중인 Android 플레이어에 연결합니다. 같은 가구 배치로 **도면 편집 → 카메라 AR에서 바닥 인식·가구 배치 → 도면 편집 복귀**를 진행하고, 각 구간의 프레임 시간을 Timeline에서 확인합니다. 프레임당 약 16.7ms는 60FPS, 약 33.3ms는 30FPS에 해당합니다. 기종과 구간별 측정값을 함께 기록합니다.

이 명령의 신규 환경 실행은 아직 팀 검증이 필요합니다. 같은 이름의 기존 APK가 있을 수 있으므로 성공 로그와 파일 생성 시각을 함께 확인합니다.

빌드 스크립트는 **`Assets/Prototype.unity`를 빈 씬으로 다시 저장**합니다. 사용자 제작 씬은 다른 파일로 관리하고, 빌드 전에 편집 내용을 저장합니다. 빌드 과정에서 씬·프로젝트 설정이 변경될 수 있으므로 Git 변경 목록을 확인합니다.

업데이트 APK를 만들 때는 앱 식별자와 서명을 유지하고, 현재 고정값인 버전 코드를 올려야 합니다. 서명 키는 저장소에 올리지 않습니다.

## iPhone·iPad 설치

[Mac에서 iOS 프로젝트 생성·서명·설치하기](docs/ios-mac-guide.md)를 따릅니다. Unity의 `Room Prototype > Build iOS Xcode Project` 메뉴로 Xcode 프로젝트를 생성할 수 있습니다.

APK는 Android 설치 파일입니다. iPhone·iPad는 Mac의 Xcode에서 별도로 빌드·서명하여 설치합니다.

## 테스트와 배포 기록

테스트 결과에는 다음 내용을 남깁니다.

- 소스 커밋, Unity 버전, 앱 버전 및 빌드 번호
- 기종·OS, 테스트 날짜, 재현 순서
- 기대 결과·실제 결과, 화면 또는 영상
- 3D 편집·저장 결과와 AR 바닥 인식·기준점·추적 결과

APK와 Xcode 내보내기 결과는 소스 폴더에 커밋하지 않습니다. 공유할 때는 어떤 소스 커밋에서 만든 파일인지 기록하고, GitHub Release에 테스트 결과물로 첨부합니다. 소스와 기존 배포 파일의 대응 관계가 확인되지 않았다면 그 사실을 명시합니다.

## 공식 참고 자료

- [Unity 명령줄 실행 옵션](https://docs.unity3d.com/6000.3/Documentation/Manual/EditorCommandLineArguments.html)
- [ARCore 지원 기기](https://developers.google.com/ar/devices)

## 배포 전 남은 조건

`Korean.ttf`는 기존 개발용 글꼴입니다. 외부 배포 전 재배포 가능한 글꼴과 고지로 교체해야 합니다. 현재 메시와 상품 사진의 권리 검토, 최신 TRELLIS 의존성 고지, 학교 GPU 운영 조건은 별도입니다. 기기 앱은 도면 분석 서버와 아직 연결되지 않았습니다.
