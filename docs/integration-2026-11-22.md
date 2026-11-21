# 도면·경량 메시·팀원 앱 변경 통합 — 2026-11-22

## 통합 기준

팀원 `feature/app-initial-import`의 `07965b6` 위에 기존 미커밋 도면·경량 메시 작업을 파일 단위로 통합했다. 로컬 브랜치는 `codex/integrated-floorplan-mesh-20261122`다. 소스 파일은 통합했지만 Git 커밋·푸시·병합은 수행하지 않았다.

실제 통합 폴더는 `work/Room-AR-team-review-20261121`, Unity 프로젝트는 그 아래 `app`이다. 폴더명은 이전 검토 때의 이름을 유지했다. 기존 `work/Room-AR-pr5-fixes` 작업본은 변경하지 않고 보존했다.

## 유지한 기능과 변경

- 도면 있음/없음 선택, 이전 이동, 임시 프로젝트 계속 편집.
- PNG/JPG 입력 → 실제 CubiCasa CPU 분석 → 벽·실내 메시 생성, 실제 너비 확인 및 균일 축척.
- 카탈로그 24종 중 경량 메시 14종, 상품 ID 기반 링크 조회, 미등록 링크 안내.
- 드래그·확대/축소·회전, 선택 가구 변경, JSON 저장·재열기.
- 기존 도면 분석 환경 설정은 새 프로젝트의 무시되는 `UserSettings`에 복사했다. 모델 가중치나 Python 환경을 중복 복사하지 않았다.
- 팀원의 앱 아이콘, 시작 로고, Android/iOS 0.3.1 빌드 설정, 네이티브 시작 배경색 처리 유지.
- 기존 도면·가구 화면의 `이전` 버튼과 기기 뒤로가기/Escape가 같은 이동 처리를 사용한다. 다른 화면에 있던 입력·가구를 초기화하지 않는다.
- 뒤로가기로 홈에 돌아오면 임시 프로젝트를 계속 편집할 수 있다. 홈에서 다시 기기 뒤로가기를 누르면 저장·계속 편집·버리기 확인 후 앱을 떠난다.
- AR 추적 상실 시 방문 이력도 정리한다. AR 완료 뒤에는 종료된 카메라 화면으로 되돌아가지 않는다.
- 저장 실패 시 저장본 번호와 미저장 내용을 보존한다. 프로젝트를 명시적으로 버릴 때 진행 중인 도면 분석도 취소한다.
- 가구 충돌 모델은 추가하지 않았다.

기존 작업본과 팀원 브랜치에 각각 있던 `RoomNavigation.cs`를 하나로 정리했다. `Go`/`Projects` 중복 정의를 제거하고 기존 입력 방식 선택·도면 입력·저장 확인 화면을 유지했다. 같은 파일의 Unity GUID는 팀원 브랜치의 것을 유지했다. ProjectSettings는 팀원 시작 화면 설정과 기존 ARKit 설정을 함께 반영했다.

## 검증 상태

- C# 저장·이동 로직 검사: 22개 통과. 실제 소스 메서드를 사용하며 UI/AR 표시만 시험용 대체물이다.
- 메시·상품 링크 C# 검사: 150개 통과. 메시 14종의 파일, 제품 식별, 잘못된 링크 처리를 포함한다.
- 카탈로그 Python 검사: 3개 통과.
- 도면 후처리 Python 검사: 5개 통과.
- Unity 6000.3.19f1 실제 엔진·패키지 참조로 런타임·Editor·Windows 검증 경로·Android 조건부 코드 컴파일 통과. 이는 기기 앱 빌드 결과와 다르다.
- 실제 Unity 6000.3.19f1 Play 검사: **263개 통과, 실행 오류 0개**. 실제 CubiCasa CPU 추론, 방/벽 메시, 14종 링크 배치, 드래그·확대·회전·저장·재열기, Escape 및 AR 추적 상실 뒤로가기를 확인했다. 완료 시각은 2026-11-22 한국 시간이다.
- 첫 실행은 자동 Escape 입력의 Game 창 포커스 문제로 검사에서 중단됐다. 검사에서 Game 창 포커스를 먼저 지정하도록 수정한 뒤 전체 검사를 통과했다. 실패 기록도 `attempt-1`에 보존했다.
- 도면 입력 선택, 분석 도면 안의 가구 배치, 직접 만든 방의 가구 4종 화면을 열어 확인했다.

Play 검사는 실제 CubiCasa 추론, 도면 메시, 경량 가구 선택·링크·조작·저장·재열기와 새 Escape 이동을 포함한다. 실제 모바일 키보드·뒤로가기 제스처·카메라 AR 검사는 별도로 필요하다. 검증 로그와 비교 화면은 작업 공간의 `outputs/통합검증_2026-11-22/`에 저장한다.

## 사용 범위

외부 링크는 등록된 샘플을 찾는 기능이다. 임의 상품 사진 수집·실시간 생성·판매자 알림은 미구현이다. 이번 통합으로 기존 데모 메시가 최신 TRELLIS 후보로 바뀌지는 않는다. 도면 추론은 현재 Editor 로컬 Python 경로이며 모바일 분석 서버는 별도 작업이다.

## GitHub Desktop에서 커밋·공유·병합

실제 Play 결과를 확인한 후 진행한다. 이번 통합본은 기존 저장소의 별도 로컬 복사본이므로 다음 폴더를 추가해야 한다.

```text
/Users/jinlight/Documents/Codex/2026-11-14/new-chat/work/Room-AR-team-review-20261121
```

1. **File → Add Local Repository… → Choose…**에서 위 폴더를 선택하고 **Add Repository**를 누른다. `app` 하위 폴더가 아닌 Git 저장소 폴더다.
2. Current Branch가 **`codex/integrated-floorplan-mesh-20261122`**인지 확인한다. 이 폴더에서 **Fetch origin**을 눌러 원격 정보를 갱신한다. 기존 작업본의 다른 84개 변경을 대신 커밋하지 않는다.
3. Changes에서 통합 소스·메시·검사·문서를 확인한다. `Library`, `UserSettings/floorplan-ai.json`, Python 환경·모델 가중치는 커밋 대상이 아니다.
4. Summary에 아래 제목을 입력하고 **Commit … files to codex/integrated-floorplan-mesh-20261122**를 누른다.

   `feat: integrate floorplan AI and lightweight meshes with app navigation`

5. **Publish branch**를 누른다. 이미 게시되어 있다면 **Push origin**을 누른다. 저장소 주소는 `Jinmyeong01/Room-AR`이며 새 GitHub 저장소를 만드는 과정은 필요 없다.
6. **Preview Pull Request → Create Pull Request**로 GitHub를 연다. `base: main`, `compare: codex/integrated-floorplan-mesh-20261122`인지 확인한다.
7. 아래 설명을 사용해 PR을 만들고 Files changed와 검사 결과를 확인한다. GitHub가 충돌을 표시하면 파일을 일괄 덮어쓰지 말고 해당 충돌을 해결한 뒤 계속한다.
8. 검사에 문제가 없으면 GitHub PR 화면의 **Merge pull request → Confirm merge**로 병합한다. 가능하면 일반 merge 방식을 사용해 팀원 브랜치의 커밋 이력도 main에 남긴다.
9. GitHub Desktop에서 `main`을 선택하고 **Fetch origin → Pull origin**으로 갱신한다. 이후 Unity에서는 이 통합 폴더의 `app`을 연다.

통합 브랜치는 팀원의 `07965b6`을 이미 기반으로 한다. 같은 팀원 변경을 별도로 복사하거나 체리픽할 필요가 없다. 다른 PR이 새로 올라왔거나 main이 변경됐다면 PR의 최신 비교 결과를 기준으로 확인한다.

## PR 설명 초안

도면 분석·경량 가구 배치 작업을 앱 0.3.1의 아이콘·시작 화면·기기 뒤로가기와 통합합니다. 새 프로젝트는 도면 입력 또는 직접 방 만들기를 선택하며, 등록 상품의 경량 메시를 링크나 카탈로그로 배치하고 이동·회전·저장할 수 있습니다.

기기 뒤로가기와 화면의 이전 버튼을 통일하고, 임시 프로젝트 보존·종료 확인·AR 추적 상실 후 복귀·저장 실패 시 저장본 번호 복원을 반영했습니다. 충돌 모델은 추가하지 않았습니다.

검증: 이동/저장 로직 22개, 메시/링크 150개, 카탈로그 3개, 도면 후처리 5개 통과 및 Unity 참조 컴파일 통과. 실제 Unity Play 검사 263개 통과, 실행 오류 0개를 확인했습니다. 모바일 실기기 AR·키보드·뒤로가기 제스처는 별도 검증 대상입니다.

공식 절차: [로컬 저장소 추가](https://docs.github.com/en/desktop/adding-and-cloning-repositories/adding-a-repository-from-your-local-computer-to-github-desktop), [커밋·변경 검토](https://docs.github.com/en/desktop/making-changes-in-a-branch/committing-and-reviewing-changes-to-your-project-in-github-desktop), [PR 생성](https://docs.github.com/en/desktop/working-with-your-remote-repository-on-github-or-github-enterprise/creating-an-issue-or-pull-request-from-github-desktop).
