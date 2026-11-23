# iPhone·iPad AR 테스트 — Mac에서 실행

현재 목표: iOS/iPadOS 15 이상, ARM64, ARKit 월드 추적 지원 기기. 기본 AR에는 LiDAR가 필요하지 않습니다. 모든 기종을 검증한 것은 아니며 실제 기기에서 확인해야 합니다.

## 생성된 Xcode 프로젝트로 바로 테스트

1. `RoomPrototype-0.3.1-iOS-Xcode.zip` 전체를 Mac으로 옮겨 압축을 풉니다.
2. Xcode를 설치하고 최초 실행 시 필요한 iOS 플랫폼 구성 요소를 설치합니다. 연결할 기기의 OS를 지원하는 Xcode를 사용합니다.
3. 폴더 안 `Unity-iPhone.xcodeproj`를 엽니다. 프로젝트 파일 하나만 옮기면 안 됩니다.
4. iPhone 또는 iPad를 USB로 연결하고 기기의 컴퓨터 신뢰 요청을 허용합니다. 기기에서 요청하는 경우 개발자 모드를 활성화합니다.
5. Xcode의 Settings → Accounts에서 본인의 Apple 계정을 연결합니다.
6. `Unity-iPhone` 앱 타깃의 Signing & Capabilities에서 Automatically manage signing을 켜고 본인의 Team을 선택합니다. 기본 Bundle Identifier는 `com.arteam.roomprototype`입니다. 등록 충돌이 나면 본인 팀의 고유 ID로 변경하고 이후 업데이트에서도 그 ID를 유지합니다.
7. 실행 대상을 연결한 실제 기기로 선택하고 Run을 누릅니다. 시뮬레이터는 실제 방의 AR 검증에 사용하지 않습니다.
8. 앱에서 배치 편집 → 검토·저장 → AR로 확인 → 카메라 AR 시작을 누르고 카메라 권한을 허용합니다.

서명·프로비저닝과 최종 네이티브 컴파일은 Mac의 Xcode에서 진행합니다. 이 ZIP은 휴대폰에 직접 설치하는 IPA 파일이 아닙니다. iOS 기기 내 저장은 Android와 별개이며 자동 동기화되지 않습니다.

## Mac에서 Unity로 수정하고 다시 빌드

1. `RoomPrototype-Unity-Source.zip`을 Mac에 풀고 Unity Hub에서 해당 폴더를 추가합니다.
2. Unity **6000.3.19f1**과 **iOS Build Support**를 설치합니다. `Library`는 Mac에서 새로 생성되며 첫 실행은 오래 걸릴 수 있습니다.
3. 프로젝트를 열고 패키지 복원·컴파일이 끝날 때까지 기다립니다.
4. File → Build Profiles에서 iOS로 전환합니다.
5. 메뉴 **Room Prototype → Build iOS Xcode Project**를 실행합니다. 출력은 프로젝트의 `Builds/iOS-0.3.1`입니다. 빌드 전 편집 중인 씬은 저장하세요. 이 프로토타입은 빌드 스크립트가 빈 시작 씬을 생성하고 런타임 코드로 화면을 구성합니다.
6. 생성된 프로젝트를 Xcode로 열고 위 설치 절차를 진행합니다. Unity 재생성 후에는 서명 설정을 확인합니다.

선택 사항: 프로젝트 폴더에서 터미널로 내보낼 수도 있습니다.

```sh
"/Applications/Unity/Hub/Editor/6000.3.19f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -quit -projectPath "$PWD" -buildTarget iOS \
  -executeMethod AppleBuild.Export -logFile "$PWD/ios-export.log"
```

## 구현 및 검증 범위

- ARKit 6.7.1과 기존 AR Foundation 6.7.1을 연결합니다.
- 앱 시작 시 XR 자동 실행을 끄고 버튼을 눌렀을 때 iOS 카메라 권한을 요청합니다.
- 권한 거부 시 앱 설정 이동, 복귀 시 권한 재확인, AR 미지원 시 3D 복귀를 제공합니다.
- 바닥·벽 인식, 기준점·방향 지정, 가구 표시·위치·회전 편집은 Android와 공통 코드입니다.
- 저장 데이터 형식과 기존 Android APK는 유지합니다. 새 iOS 소스는 0.2.1이며 Android APK는 기존 0.2.0입니다.
- Windows에서의 Xcode 프로젝트 생성 성공은 Mac 네이티브 컴파일·서명·실기기 실행 성공을 의미하지 않습니다.

## 실제 기기 확인 항목

카메라 권한 허용/거부/재허용, 평면 인식, 기준점 지정, 실제 크기 및 고정 안정성, 가구 위치·회전 수정 후 저장·재실행, 추적 중단·백그라운드 복귀, AR 종료 후 카메라 해제, iPad의 화면·키보드·Safe Area를 확인합니다. 기종·OS·앱 버전과 영상을 기록하세요.


