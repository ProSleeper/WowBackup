# WoW 애드온 백업 (WowBackup)

WoW Forever의 애드온(`Interface\AddOns`)과 설정(`WTF`)을 내 서버에 백업하고, 어느 윈도우 PC에서든 복원하는 프로그램입니다.
설치 없이 exe 하나로 실행되며(PC방 포함), 백업 엔진으로 [restic](https://restic.net)을, 서버로 [rest-server](https://github.com/restic/rest-server)를 씁니다.

*Back up your WoW Forever add-ons and WTF settings to your own server and restore them on any Windows PC. Single portable exe, powered by restic and rest-server.*

현재 버전 **1.0.0** — 수동 백업·복원. (애드온 업데이트 알림, 게임 종료 시 자동 백업은 나중에)

## 구조

```
윈도우 PC (어디서든)                     내 서버 (MacBook)
WowBackup.exe ── HTTPS ──▶  Caddy ──┬─ /download  → exe 다운로드
  (restic 내장)                      └─ /backup    → rest-server → 디스크
```

- 비밀번호 하나로 서버 로그인 값과 백업 암호화 값을 따로 계산해 씁니다. 암호화 값은 서버로 보내지 않습니다.
- 백업은 restic이 암호화·중복 제거하므로, 두 번째 백업부터는 바뀐 파일만 올라갑니다.

## 처음 준비 (한 번)

1. **서버**: 맥에 서버를 설치합니다 → [server/README.md](server/README.md) (`./wbserver.sh install <도메인>`).
2. **exe 올리기**: 윈도우에서 `.\tools\release.ps1`로 만든 `dist\WowBackup.exe`를 맥에서 `./wbserver.sh publish`로 올립니다.
3. **받기**: 어느 PC에서든 `https://<도메인>/download/`에서 `WowBackup.exe`를 받습니다.
   "Windows의 PC 보호" 창이 뜨면 [추가 정보] → [실행] (서명하지 않은 개인 프로그램이라 뜹니다).
4. **서버 계정**: 앱의 "저장소 연결"에 사용자 이름·비밀번호 입력 → [서버 계정 줄 복사] → 맥에서 `./wbserver.sh account '<줄>'`.
5. 앱에서 [연결 확인] → "저장소가 아직 없습니다" → [저장소 만들기].

## 사용법

| 하고 싶은 것 | 방법 |
|---|---|
| WoW 폴더 등록 | 처음 실행 때 자동으로 찾음. 못 찾으면 [폴더 선택]으로 `World of Warcraft` 또는 `_forever_` 폴더 |
| 서버 연결 | 서버 주소 `https://<도메인>/backup` (받기 페이지에서 받은 exe는 자동으로 채워짐), 사용자 이름, 비밀번호 → [연결 확인] |
| 백업 | 게임을 끄고 [지금 백업]. 메모를 붙이면 자동 정리에서 빠짐 |
| 백업 목록 | 최근 30개 + 메모 붙은 백업은 남고, 나머지는 백업할 때 자동으로 정리. [선택 삭제]로 직접 지우기도 가능 |
| 복원 | 목록에서 하나 고르고 [복원...] (또는 두 번 클릭) → 애드온·캐릭터·설정 중 원하는 것만 체크 → [복원]. 게임은 꺼야 함 |
| 다른 PC로 복원 | 계정·캐릭터 이름이 다르면 복원 창의 "복원 위치"에서 이 PC의 계정·캐릭터를 고름 |

- **복원 전 자동 백업**: 복원하기 직전에 이 PC의 현재 상태를 "(복원 전 자동 백업)"으로 남기므로, 잘못 복원해도 되돌릴 수 있습니다.
- 고른 애드온·캐릭터 폴더는 통째로 바뀝니다. 고르지 않은 것과 백업에 없는 애드온은 그대로 둡니다 ("이 백업에 없는 애드온은 이 PC에서 지우기"를 켜면 지움).
- 복원 중 문제가 생기면 그때까지 바꾼 것을 원래대로 되돌립니다.

## PC방에서

- "이 PC에 비밀번호 저장"은 **끈 채로** 쓰세요 (기본값이 꺼짐).
- 설정 파일(`WowBackup.settings.json`)은 exe 옆에 생깁니다. 다 쓰고 나서 exe와 함께 지우면 흔적이 남지 않습니다.
  (위치는 앱의 [정보]에서 확인)
- 백업은 서버에서 암호화돼 있어 비밀번호 없이는 내용을 볼 수 없습니다.

## 빌드 (개발자용)

필요: Visual Studio Build Tools 2019 이상 (MSBuild). .NET SDK는 필요 없습니다.

```powershell
.\tools\build.ps1        # → dist\WowBackup.exe
.\tools\release.ps1      # 배포용 (버전 확인 + .sha256, -Tag면 git 태그)
.\tools\dev-server.ps1   # 개발용 rest-server (http://localhost:8000)
```

개발 문서: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) · 제3자 고지: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
