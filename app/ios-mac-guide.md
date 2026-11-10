# Mac에서 iPhone·iPad 테스트하기

이 문서는 현재 `AppleBuild.cs`의 설정을 바탕으로 정리한 실행 절차입니다. 기존 팀 공유 기록에서 확인된 범위는 Xcode 프로젝트 생성까지이며, Mac 최종 빌드·서명·실기기 AR 실행은 팀에서 검증해야 합니다.

## 준비물

- Mac과 Unity Editor **6000.3.19f1**
- 해당 Unity 버전의 **iOS Build Support** 모듈
- 사용하는 macOS·실제 기기 OS·Unity 버전과 호환되는 Xcode
- Xcode에 로그인할 Apple 계정과 사용할 서명 Team
- ARKit 지원 iPhone 또는 iPad, 연결 케이블
- Room-AR 소스의 `app` 폴더

현재 빌드 스크립트는 최소 OS를 **iOS 15.0**, 대상 기기를 **iPhone 및 iPad**로 설정합니다. OS 버전만으로 AR 지원 여부를 판단하지 말고 실제 기종도 확인합니다.

## 1. Unity 프로젝트 열기

1. GitHub에서 소스를 받고 작업할 브랜치를 선택합니다.
2. Unity Hub에 **`Room-AR/app` 폴더**를 추가합니다.
3. Unity 6000.3.19f1로 열어 패키지 다운로드와 에셋 가져오기가 완료될 때까지 기다립니다.
4. Console에 컴파일 오류가 없는지 확인합니다.
5. `Assets/Prototype.unity`를 열고 Play로 기본 화면이 나오는지 확인한 뒤 Play를 종료합니다.

Unity Editor에서 카메라 AR이 실행되지 않는 것은 현재 코드의 의도된 동작입니다. AR은 실제 기기에서 확인합니다.

## 2. Xcode 프로젝트 생성

1. 작업 중인 씬과 파일을 저장합니다.
2. Unity의 **File > Build Profiles**에서 iOS를 선택하고 활성 플랫폼으로 전환합니다. 모듈이 없다는 안내가 나오면 Unity Hub에서 해당 Editor의 iOS Build Support를 설치합니다.
3. Unity 상단의 **Room Prototype > Build iOS Xcode Project**를 선택합니다.
4. 성공 여부를 Console에서 확인합니다. 결과는 **`app/Builds/iOS`**에 생성됩니다.

빌드 메뉴가 보이지 않으면 `Assets/Editor/AppleBuild.cs`가 있는 브랜치인지, 컴파일이 끝났는지 확인합니다.

이 메뉴는 ARKit·카메라 설명 등 설정을 적용하고 `Assets/Prototype.unity`를 빈 씬으로 다시 저장합니다. 앱 화면은 실행 시 코드로 생성됩니다. 직접 만든 씬은 다른 파일에 보관합니다.

스크립트가 적용하는 값은 다음과 같습니다.

| 항목 | 현재 값 |
| --- | --- |
| 앱 식별자 | `com.arteam.roomprototype` |
| 앱 버전 | 0.2.1 |
| 빌드 번호 | 1 |
| 대상 | iPhone·iPad / 실제 기기 SDK |
| 렌더링 | Metal |
| 빌드 방식 | Development Build / IL2CPP |

기존 Xcode ZIP을 전달받았다면 압축을 풀어 다음 단계부터 진행할 수 있습니다. 이 경우 ZIP을 만든 소스 커밋·Unity 버전·내보낸 시점을 함께 확인합니다.

## 3. Xcode에서 서명 설정

1. 내보낸 폴더에 `.xcworkspace`가 있으면 그것을 엽니다. 없다면 `Unity-iPhone.xcodeproj`를 엽니다.
2. **Xcode > Settings > Apple Accounts**에서 사용할 Apple 계정으로 로그인합니다. Xcode 버전에 따라 메뉴 이름이 다를 수 있습니다.
3. 프로젝트의 **Unity-iPhone 앱 타깃**에서 **Signing & Capabilities**를 엽니다.
4. **Automatically manage signing**을 켜고 사용할 **Team**을 선택합니다.
5. Bundle Identifier 관련 오류가 있으면 해당 Team에서 사용할 수 있는 식별자인지 확인합니다. 개인 테스트용으로 바꾼 식별자는 기록하고, 팀의 공통 식별자 변경은 별도로 합의합니다.

서명 설정은 테스트할 Mac에서 처리합니다. 개인 인증서·서명 키·프로비저닝 프로파일은 GitHub에 올리지 않습니다. Unity에서 다시 내보내면 Xcode에서 바꾼 설정이 달라질 수 있으므로 다시 확인합니다.

## 4. 실제 기기에 설치

1. iPhone·iPad를 Mac에 연결하고, 기기에 표시되는 컴퓨터 신뢰 안내를 확인합니다.
2. 기기에서 개발자 모드를 요구하면 **설정 > 개인정보 보호 및 보안 > 개발자 모드**의 안내를 따릅니다. 이 메뉴를 지원하는 OS에서는 재시작과 추가 확인이 필요할 수 있습니다.
3. Xcode에서 실행 스킴을 **Unity-iPhone**, 실행 대상을 연결한 **실제 기기**로 선택합니다.
4. Run을 눌러 빌드·설치합니다. 서명 또는 기기 OS 지원 오류가 있으면 해당 메시지를 해결한 뒤 다시 실행합니다.
5. 앱의 기본 편집·저장이 동작하는지 확인합니다.
6. 앱에서 AR 시작을 선택하고 카메라 권한 요청에 응답합니다.

시뮬레이터 실행만으로 카메라·바닥 인식·실제 공간 추적을 검증했다고 기록하지 않습니다.

## 5. 첫 실기기 테스트

- [ ] 프로젝트 생성, 방 치수 입력, 가구 추가·편집
- [ ] 저장 및 앱 재실행 후 불러오기
- [ ] AR 시작 시점의 카메라 권한 처리
- [ ] 바닥 인식, 기준 모서리와 깊이 방향 지정
- [ ] 가구 크기·방향·바닥 접촉과 이동 중 위치 유지
- [ ] AR 수정값이 3D 편집 화면과 저장 데이터에 반영되는지 확인
- [ ] 앱을 다른 화면으로 보냈다가 돌아왔을 때 재인식·기준점 처리

결과에는 소스 커밋, Unity·Xcode 버전, 기종·OS, 앱 버전·빌드 번호와 영상·오류 내용을 남깁니다. 아직 실행하지 않은 항목은 미검증으로 유지합니다.

## 자주 막히는 지점

| 증상 | 먼저 확인할 내용 |
| --- | --- |
| Unity 빌드 메뉴가 안 보임 | 작업 브랜치, AppleBuild.cs 존재, 첫 번째 컴파일 오류 |
| iOS Build Support 오류 | Unity 6000.3.19f1에 설치한 모듈 |
| Signing / Provisioning 오류 | Team, Bundle Identifier, 계정·기기 등록 상태 |
| 기기를 실행 대상으로 선택할 수 없음 | 연결·잠금 해제·신뢰 설정과 Xcode의 기기 OS 지원 |
| 카메라 권한 거부 | 기기의 앱 설정에서 카메라 권한 확인 |
| AR 실행 후 바닥이 안 잡힘 | 기종 지원, 밝기·바닥 무늬, 추적 상태, 앱 로그 |

## 공식 참고 자료

- [Unity iOS 빌드 설정](https://docs.unity3d.com/6000.3/Documentation/Manual/BuildSettingsiOS.html)
- [Apple: 실제 기기에서 앱 실행](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)
- [Apple: 프로젝트 Team 지정](https://help.apple.com/xcode/mac/current/en.lproj/dev23aab79b4.html)
- [Apple: 개발자 모드 활성화](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device)
