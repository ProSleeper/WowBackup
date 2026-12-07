# WoW 애드온 백업 (wow-backup)

WoW Forever의 `_forever_\Interface\AddOns`와 `_forever_\WTF`를 맥 서버에 백업·복원하는 윈도우 프로그램.
GitHub: https://github.com/ProSleeper/WowBackup (공개)

## 작업 규칙

- 설명·보고는 항상 **한글**로.
- **다른 PC의 새 세션이 언제든 이어받을 수 있게**, 작업 단위가 끝날 때마다 이 파일과 [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
  (진행 상황 표, 확인한 것/못 한 것, 막혔던 점)를 갱신하고 코드와 함께 커밋·푸시한다.
- 공개 저장소이므로 비밀번호·토큰·개인 정보·실제 서버 주소를 커밋하지 않는다 (`WowBackup.settings.json`, `tools/.dev/`는 git 제외).
- 범위 밖 기능(아래 "차후")은 먼저 넣지 않는다.

## 확정된 결정 (바꾸기 전에 사용자에게 확인)

- **1차 범위**: WoW 폴더 등록 + 수동 백업/복원만 (진행: 1~10단계 완료, **1.0.0** — 9단계 맥 서버는 도구만 완성, 맥 실제 설치·확인은 사용자가 `server/wbserver.sh`로). 애드온 업데이트 알림, Wow.exe 종료 시 자동 백업은 **차후**.
- **클라이언트**: 윈도우 전용(폰 없음). PC방 등 어디서든 설치 없이 실행하는 **exe 하나**.
  C# **.NET Framework 4.8** WPF (윈도우 10/11 기본 탑재 → 실행 환경을 넣지 않음). .NET SDK 쓰지 않음.
- **백업 엔진**: restic. 압축한 restic.exe를 exe 리소스로 넣고, 실행 시 `%TEMP%\WowBackup\restic-<해시12자>.exe`로 풀어 SHA256 확인.
- **서버**: 사용자의 MacBook Air M1. Caddy가 ① exe 다운로드 페이지(`/download`) ② rest-server 앞 HTTPS 입구(`/backup`) 둘 다 담당.
  rest-server는 맥 내부에만 열고 외부엔 Caddy(443)만. DDNS + 80/443 포트포워딩은 사용자가 직접. 저장은 맥 내장 SSD.
  rest-server는 `--private-repos`로 실행 (저장소 경로 = `/<사용자 이름>/`).
  맥 설치·관리는 `server/wbserver.sh` 하나 (install/account/publish/status/restart/lid-awake/uninstall), launchd 데몬은 설치한 사용자 권한으로.
  Caddy 2.11.9 · rest-server 0.15.0 고정, 설정 틀 `server/Caddyfile.template`은 맥과 윈도우 시험(`tools\dev-proxy.ps1`)이 같이 씀.
- **개발 중 서버**: `tools\dev-server.ps1`로 같은 윈도우 PC에서 rest-server를 띄워 테스트(http://localhost:8000), 나중에 주소만 교체.
  Caddy 앞단까지는 `tools\dev-proxy.ps1`(http://localhost:8443/backup).
- **대상**: `_forever_`만. 백업 범위 AddOns + WTF 전체(`Config.wtf` 포함, `Cache` 제외).
- **복원**: 고른 애드온 폴더는 통째로 교체, 백업에 없는 애드온은 그대로 둠(삭제는 옵션). 복원 직전 현재 상태 자동 백업. 게임 실행 중이면 막기.
  캐릭터 폴더도 통째로 교체, 공용·계정 공용 설정은 항목별 교체.
  이 PC의 계정·캐릭터 이름이 다르면 복원 창의 "복원 위치"에서 백업 계정 → 이 PC 계정, 캐릭터 → 이 PC 캐릭터를 고름
  (기본: 같은 이름, 양쪽 다 계정이 하나면 이 PC의 그 계정).
  백업은 `_forever_`를 작업 폴더로 **상대 경로**로 하므로 스냅샷 안 경로가 `/Interface/AddOns`, `/WTF` → 어느 PC로든 복원됨 (**이 방식 바꾸지 말 것**).
- **보관**: 최근 30개 + 메모 붙은 스냅샷은 자동 삭제 제외.
- **로그인**: 비밀번호 하나 입력 → 서버 비밀번호·저장소 비밀번호를 계산해서 사용 (`Core\Credentials.cs`, **v1 방식 변경 금지**).
  "이 PC에 비밀번호 저장"은 기본 꺼짐(PC방), 켜면 DPAPI로 암호화해 설정에 저장.
- **사용자**: 본인 혼자(서버 계정 1개). **화면 언어**: 한글/영어 선택.

## 빌드·실행

```powershell
.\tools\build.ps1        # restic 받기(처음 한 번) + MSBuild → dist\WowBackup.exe
.\tools\dev-server.ps1   # 개발용 rest-server (처음엔 -HtpasswdLine '<앱의 서버 계정 줄>')
.\tools\release.ps1 -Tag # 배포: 버전 확인·빌드·sha256·git 태그 → 맥에서 ./wbserver.sh publish
```

버전은 `client\Properties\AssemblyInfo.cs` 한 곳에서만 바꾼다 (배포 순서는 DEVELOPMENT.md "배포").

필요한 것: Visual Studio Build Tools 2019 이상(MSBuild). 자세한 구조·진행 상황은 [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
