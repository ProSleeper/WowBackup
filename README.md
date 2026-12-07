# WoW 애드온 백업 (WowBackup)

WoW Forever의 애드온(`Interface\AddOns`)과 설정(`WTF`)을 내 서버에 백업하고, 어느 윈도우 PC에서든 복원하는 프로그램입니다.
설치 없이 exe 하나로 실행되며(PC방 포함), 백업 엔진으로 [restic](https://restic.net)을, 서버로 [rest-server](https://github.com/restic/rest-server)를 씁니다.

*Back up your WoW Forever add-ons and WTF settings to your own server and restore them on any Windows PC. Single portable exe, powered by restic and rest-server.*

> 개발 중입니다. 현재: WoW 폴더 등록, 백업 대상 보기, 서버 연결·저장소 만들기, 수동 백업(진행률·취소), 백업 목록·삭제·자동 정리(최근 30개 + 메모 붙은 것 유지), 복원(애드온별·캐릭터별·전체, 복원 전 자동 백업, 다른 PC의 다른 계정·캐릭터로)까지 동작. 맥 서버 설치 도구(`server/wbserver.sh`, 사용법 [server/README.md](server/README.md)) 준비됨.

## 구조

```
윈도우 PC (어디서든)                     내 서버 (MacBook)
WowBackup.exe ── HTTPS ──▶  Caddy ──┬─ /download  → exe 다운로드
  (restic 내장)                      └─ /backup    → rest-server → 디스크
```

- 비밀번호 하나로 서버 로그인 값과 백업 암호화 값을 따로 계산해 씁니다. 암호화 값은 서버로 보내지 않습니다.
- 백업은 restic이 암호화·중복 제거하므로, 두 번째 백업부터는 바뀐 파일만 올라갑니다.

## 빌드

필요: Visual Studio Build Tools 2019 이상 (MSBuild). .NET SDK는 필요 없습니다.

```powershell
.\tools\build.ps1        # → dist\WowBackup.exe
.\tools\dev-server.ps1   # 개발용 rest-server (http://localhost:8000)
```

개발 문서: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
