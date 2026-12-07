# 서버 (MacBook, Apple Silicon)

맥 한 대에 **Caddy**와 **rest-server**를 올려 백업 서버로 쓴다. 밖에서 보이는 건 Caddy(80/443)뿐이다.

```
인터넷 ─ 공유기(80/443 포트포워딩) ─ 맥
                                     Caddy (HTTPS, 인증서 자동)
                                       ├─ https://<도메인>/backup/...  → rest-server (127.0.0.1:8000, 밖에서 직접 못 들어옴)
                                       └─ https://<도메인>/download/   → WowBackup.exe 받는 페이지
                                     rest-server --private-repos  → ~/wowbackup-server/data/<사용자>/  (맥 내장 SSD)
```

| 파일 | 하는 일 |
|---|---|
| `wbserver.sh` | 설치·계정 등록·exe 올리기·상태 확인·다시 시작·해제를 모두 이 스크립트 하나로 |
| `Caddyfile.template` | Caddy 설정 틀 (설치할 때 도메인·경로를 채워 `~/wowbackup-server/Caddyfile`로 만듦) |
| `download.html.template` | `/download/` 페이지 틀 (`publish` 때 크기·SHA-256·날짜를 채움) |

## 준비

- 맥은 **전원 어댑터를 꽂아 둔다.** 설치하면 전원 연결 상태에서는 잠들지 않게 바꾼다 (화면만 10분 뒤 꺼짐).
  뚜껑을 닫아 두려면 `./wbserver.sh lid-awake on` (통풍이 되는 곳에 둘 것).
- **도메인**: 집 공인 IP를 가리키는 주소. 공유기의 DDNS(예: ipTIME `○○○.iptime.org`)나 DuckDNS 같은 무료 DDNS면 된다.
- **공유기**: 맥에 내부 IP를 고정(DHCP 고정 할당)하고, 외부 **80, 443** → 맥의 80, 443 포트포워딩.
  Caddy가 Let's Encrypt 인증서를 자동으로 받을 때 이 포트로 확인한다. (통신사가 80을 막으면 443만으로도 받는다)
- FileVault가 켜져 있으면 맥을 다시 켰을 때 **한 번 로그인(잠금 해제)해야** 서버가 뜬다. 정전 후 자동 복구가 중요하면 참고.

## 설치

터미널에서 (sudo 없이 실행 — 필요한 곳에서만 관리자 비밀번호를 묻는다):

```bash
git clone https://github.com/ProSleeper/WowBackup.git ~/WowBackup     # git이 없으면 설치 창이 뜸 (또는 GitHub에서 zip 받기)
cd ~/WowBackup/server
./wbserver.sh install mywow.iptime.org you@example.com               # 이메일은 인증서 만료 알림용, 생략 가능
```

하는 일: rest-server·Caddy를 공식 GitHub 릴리스에서 받아 체크섬 확인 → `~/wowbackup-server/`에 설치 →
launchd에 등록(맥을 켜면 로그인하지 않아도 실행, 죽으면 다시 실행) → 방화벽이 켜져 있으면 Caddy 허용 → 잠자기 끄기.
다시 실행하면 같은 설정으로 덮어쓴다 (버전 업데이트도 `git pull` 후 이 명령).

## 계정 등록 → 첫 연결

1. 윈도우 앱에서 서버 주소 `https://<도메인>/backup`, 사용자 이름, 비밀번호 입력 → **[서버 계정 줄 복사]**
2. 맥에서 (작은따옴표로 감싸기):
   ```bash
   ./wbserver.sh account 'tester:{SHA}abc...='
   ```
3. 앱에서 **[연결 확인]** → "저장소가 아직 없습니다" → **[저장소 만들기]** → **[지금 백업]**

비밀번호 원문은 서버에 가지 않는다. 서버엔 서버 로그인용 값의 해시만, 백업은 저장소 비밀번호로 암호화돼 저장된다.

## exe 올리기 (어디서나 받기)

```bash
./wbserver.sh publish ~/Downloads/WowBackup.exe
```

→ `https://<도메인>/download/`에서 받는다. 페이지에 버전·크기·SHA-256·올린 날짜가 나온다.
exe는 윈도우에서 `.\tools\release.ps1`로 만든다 (`dist\WowBackup.exe`).
이 페이지에서 받은 exe는 앱의 서버 주소 칸이 `https://<도메인>/backup`으로 자동으로 채워진다 (브라우저가 받은 주소를 파일에 기록해 둔 경우).

## 확인·관리

```bash
./wbserver.sh status       # 실행 여부, rest-server 응답(401=정상), 이 맥 안에서 HTTPS 확인(200=정상), 계정, 용량, 최근 로그
./wbserver.sh restart      # 둘 다 다시 시작
./wbserver.sh uninstall    # 자동 시작 해제 (데이터·프로그램은 ~/wowbackup-server에 남음)
```

- 로그: `~/wowbackup-server/logs/` (`caddy.log`, `rest-server.log`, `access.log`는 10MB씩 5개까지)
- 인증서: `~/Library/Application Support/Caddy/`
- 백업 데이터: `~/wowbackup-server/data/<사용자>/` — 암호화돼 있어 이것만으로는 내용을 볼 수 없다.
  이 폴더를 Time Machine 등으로 한 번 더 백업해 두면 맥 고장에도 안전.

## 안 될 때

| 증상 | 확인 |
|---|---|
| `status`에서 HTTPS가 000 | `logs/caddy.log`에 인증서 오류 → 포트포워딩(80/443), 도메인이 집 IP를 가리키는지 |
| 집 안에서만 도메인 접속이 안 됨 | 공유기가 NAT 루프백을 지원하지 않으면 집 안에서는 안 될 수 있음 → 휴대폰 데이터로 `https://<도메인>/download/` 확인 |
| 앱에서 "서버 로그인에 실패" | `account`로 넣은 줄이 앱의 사용자 이름·비밀번호와 같은지 (`status`의 계정 목록) |
| 앱에서 "서버에 연결할 수 없습니다" | 주소가 `https://<도메인>/backup` 인지, `status`에서 둘 다 실행 중인지 |
| 맥이 잠들어 끊김 | `pmset -g`에서 `sleep 0` (전원 연결 시), 뚜껑 닫으면 `lid-awake on` |

## 윈도우에서 미리 시험

맥 없이 같은 설정을 시험하려면 (개발용):

```powershell
.\tools\dev-server.ps1                # rest-server 127.0.0.1:8000
.\tools\dev-proxy.ps1                 # 같은 Caddyfile 틀로 http://localhost:8443 (HTTPS 없이)
```

앱 서버 주소 `http://localhost:8443/backup`, 받기 페이지 `http://localhost:8443/download/`.
