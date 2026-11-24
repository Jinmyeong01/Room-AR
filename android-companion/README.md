# Android 카메라 AR

Mac과 Android를 같은 사설 Wi-Fi에 연결하고 Mac이 표시한 선택 가구 QR을 엽니다. 휴대폰 페이지에서 데모 앱을 처음 한 번 설치하세요. 같은 상품 페이지로 돌아와 **앱에서 열기**를 누르거나, 앱에 해당 링크를 붙여 넣고 **선택한 가구 열기**를 누릅니다. Chrome이 열리면 **카메라 켜고 바닥에 놓기**를 선택하고 바닥을 천천히 비춘 뒤 바닥 표시를 탭합니다. ARCore 지원 Android 휴대폰, Google Play AR 서비스, Chrome이 필요합니다.

앱은 선택한 가구의 제원과 RMV1 파일을 Mac에서 가져와 메모리에 담습니다. 휴대폰의 루프백 주소에서 내장된 WebXR 페이지를 열어 Chrome이 카메라와 바닥 추적을 담당합니다. **이 휴대폰의 AR 세션 종료** 또는 알림의 **종료**로 로컬 서버를 닫습니다. 시작 후 30분이 지나도 자동으로 닫힙니다.

## 팀에서 APK 다시 만들기

JDK 17 이상과 Google Android SDK의 플랫폼 35, 빌드 도구 35.0.0을 사용합니다. 환경 변수 `ANDROID_JAR`에 플랫폼의 `android.jar`, `ANDROID_BUILD_TOOLS`에 빌드 도구 폴더를 지정합니다. 저장소 외부에 보관한 본인 서명 키 저장소 경로를 `ROOM_AR_KEYSTORE`, 암호를 `ROOM_AR_KEYSTORE_PASS`로 전달합니다. 키 별칭은 `roomar`입니다. 프로젝트 루트에서 `android-companion/build.sh`를 실행하면 서명 검사를 통과한 파일이 `server/Room-AR-Android.apk`에 저장됩니다. `server/android_ar.html`을 변경했다면 APK도 다시 만드세요. 이미 설치된 앱을 갱신할 때는 기존 APK와 같은 서명 키가 필요합니다.
