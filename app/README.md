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

## 구현 범위와 검증 상태

- 방·가구 치수 입력, 평면·3D 보기, 가구 위치·회전·크기 편집
- 가구 가상 제거·복원 및 방 경계 이탈 확인
- 기기 내 JSON 저장·불러오기 및 저장 시 백업 파일 생성
- 카메라 권한·AR 지원 확인, 바닥 인식, 기준 모서리·깊이 방향 지정
- AR 배치 확인·수정 및 저장 배치 버전에 연결된 AR 확인 상태
- Android: 기존 팀 공유 기록상 APK 0.2.0 제작 및 AR 실행 확인. 새로 받은 소스의 빌드 재현과 기기별 정확도·추적 안정성은 별도 확인이 필요합니다.
- iOS·iPadOS: 기존 팀 공유 기록상 Xcode 프로젝트 0.3.0 생성까지 확인. Mac 최종 빌드·서명·실기기 AR 검증은 아직 필요합니다.

AI 도면 분석·가구 부위별 치수 추정 결과의 앱 연결, 부위별 충돌·문·통로·착석 공간 검사는 미구현입니다. 가구 부위 형상은 임시 기본 비율을 사용하며 실측 데이터가 아닙니다. AR 확인과 공간 검사 통과는 별도로 취급합니다.

## 서비스 확장 방향

상품 링크에서 가져온 사진·공개 제원과 AI가 추정한 부위 비율을 이용해 3D 가구를 구성하고, 실제 치수의 공간에 사용자가 직접 배치합니다. 3D 편집과 AR은 같은 치수·비율·배치 데이터를 사용하며, AR은 휴대폰 카메라 시점에 맞는 원근으로 표시합니다. 사용자가 모르는 세부 치수의 수동 입력을 필수로 요구하지 않습니다. 이 내용은 확장 목표이며 현재 프로토타입의 구현 완료 범위와 구분합니다.

자세한 요구사항은 [프로젝트 개발 방향](../docs/project-direction.md)을 참고합니다.

- 11.16 / 가구 카탈로그 연동, UI 개선

## Unity에서 프로젝트 열기

1. GitHub Desktop에서 저장소를 Clone하거나 최신 변경을 받습니다. 초기 등록 PR을 검토할 때는 `feature/app-initial-import` 브랜치를 선택합니다.
2. Unity Hub에서 **6000.3.19f1**을 설치합니다. Android 빌드에는 Android Build Support와 해당 모듈의 SDK·NDK Tools, OpenJDK가 필요합니다. iOS 내보내기에는 iOS Build Support가 필요합니다.
3. Unity Hub의 프로젝트 추가 기능에서 저장소 최상위가 아닌 **`Room-AR/app` 폴더**를 선택합니다. 그 안에 `Assets`, `Packages`, `ProjectSettings`가 있어야 합니다.
4. 프로젝트를 열고 패키지 다운로드와 에셋 가져오기가 끝날 때까지 기다립니다.
5. Console에 컴파일 오류가 없는지 확인합니다. 오류가 있으면 첫 번째 오류와 Unity 버전을 기록합니다.
6. Project 창에서 **`Assets/Prototype.unity`**를 열고 Play를 누릅니다. 이 씬은 비어 있어도 정상이며, `RoomPrototype.Boot()`가 실행 시 앱 화면을 생성합니다.
7. 새 프로젝트 생성 → 방 치수 입력 → 가구 추가·편집 → 저장 → 목록에서 불러오기를 확인합니다.

컴퓨터의 Play 모드는 화면·입력·저장 테스트용입니다. 현재 코드에서 실제 카메라 AR은 지원되는 Android·iPhone·iPad 기기에서 실행합니다.

## Android APK 만들기

현재 빌드 진입점은 `Assets/Editor/PrototypeBuild.cs`의 **`PrototypeBuild.Android`**입니다. 전용 Android 빌드 메뉴는 아직 등록되어 있지 않으므로 아래 명령으로 실행합니다.

프로젝트를 한 번 정상적으로 연 뒤 Unity Editor를 닫고, 터미널의 현재 폴더를 저장소의 **`app` 폴더**로 옮긴 상태에서 실행합니다. Unity 설치 위치가 다르면 실행 파일 경로를 수정합니다.

### macOS 터미널

```bash
mkdir -p Builds
"/Applications/Unity/Hub/Editor/6000.3.19f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -quit \
  -projectPath . \
  -buildTarget Android \
  -executeMethod PrototypeBuild.Android \
  -logFile Builds/android-build.log
```

### Windows PowerShell

```powershell
New-Item -ItemType Directory -Force Builds | Out-Null
& "C:\Program Files\Unity\Hub\Editor\6000.3.19f1\Editor\Unity.exe" `
  -batchmode -quit `
  -projectPath . `
  -buildTarget Android `
  -executeMethod PrototypeBuild.Android `
  -logFile Builds/android-build.log
```

- 성공 시 결과: `app/Builds/RoomPrototype.apk`
- 빌드 로그: `app/Builds/android-build.log`
- 스크립트 설정: 버전 0.2.0, 버전 코드 3, Android 10 이상(API 29), ARM64, Development Build
- 앱 식별자: `com.arteam.roomprototype`
- AR 테스트는 ARCore 지원 Android 기기에서 진행합니다. 기존 팀 테스트 기준은 Galaxy S25 / Android 15입니다.

이 명령의 신규 환경 실행은 아직 팀 검증이 필요합니다. 같은 이름의 기존 APK가 있을 수 있으므로 성공 로그와 파일 생성 시각을 함께 확인합니다.

빌드 스크립트는 **`Assets/Prototype.unity`를 빈 씬으로 다시 저장**합니다. 사용자 제작 씬은 다른 파일로 관리하고, 빌드 전에 편집 내용을 저장합니다. 빌드 과정에서 씬·프로젝트 설정이 변경될 수 있으므로 Git 변경 목록을 확인합니다.

업데이트 APK를 만들 때는 앱 식별자와 서명을 유지하고, 현재 고정값인 버전 코드를 올려야 합니다. 서명 키는 저장소에 올리지 않습니다.

## iPhone·iPad 설치

[Mac에서 iOS 프로젝트 생성·서명·설치하기](ios-mac-guide.md)를 따릅니다. Unity의 `Room Prototype > Build iOS Xcode Project` 메뉴로 Xcode 프로젝트를 생성할 수 있습니다.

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
