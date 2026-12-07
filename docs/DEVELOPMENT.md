# 개발 문서

## 폴더 구조

```
wow-backup/
  client/                 C# .NET Framework 4.8 WPF 클라이언트
    WowBackup.csproj      레거시 형식 csproj (MSBuild로 빌드, .NET SDK 불필요)
    App.xaml(.cs)         시작점, 처리 안 된 오류 메시지, 모든 창이 같이 쓰는 색·카드·버튼 스타일
    MainWindow.xaml(.cs)  메인 화면 (카드: WoW 폴더 / 백업 대상 / 저장소 연결 / 백업 / 백업 목록·[복원...])
    AboutWindow.cs        정보 창 (코드로 만든 창): 버전·restic 버전·설정 파일 위치·소스 주소·제3자 고지(THIRD-PARTY-NOTICES.md 내장)
    RestoreWindow.xaml(.cs) 복원 창: 애드온·WTF 체크 트리, 복원 위치(계정·캐릭터 연결), 복원 전 자동 백업 → 받기 → 교체, 진행률·취소
    Core/
      DownloadOrigin.cs   exe의 Zone.Identifier(HostUrl)로 서버 주소 짐작 (https://도메인/download/x.exe → https://도메인/backup)
      AppSettings.cs      설정 (exe 옆 WowBackup.settings.json, 못 쓰면 %APPDATA%\WowBackup)
      Loc.cs              한글/영어 문구 사전. XAML은 {Binding [키], Source={x:Static c:Loc.Current}}
      WowLocator.cs       _forever_ 폴더 찾기(레지스트리·흔한 위치)·바로잡기·상태 확인
      FolderPicker.cs     탐색기 스타일 폴더 선택 창 (IFileOpenDialog), 실패 시 옛 FolderBrowserDialog
      BackupTargets.cs    백업 대상 훑기: AddOns(.toc 제목·버전·크기), WTF 계정→서버→캐릭터, 크기 합계
      Credentials.cs      비밀번호 하나 → 서버 비밀번호 + 저장소 비밀번호 (v1), .htpasswd 줄, DPAPI 저장
      ResticRepo.cs       저장소 연결 확인(HTTP 확인 → restic), 저장소 만들기, 백업(--json 진행률·취소),
                          스냅샷 목록·보관 정책 후보·삭제(forget --prune), 스냅샷 내용(ls)·복원(restore), restic 실행
      RestorePlan.cs      스냅샷 내용 정리(애드온/WTF 공용/계정 공용/서버→캐릭터), 복원 항목 교체·되돌리기(RestoreApplier)
      GameGuard.cs        WoW 실행 중인지 확인 (이름이 Wow로 시작, 실행 파일이 _forever_ 안)
      ResticBundle.cs     내장 restic 풀기·해시 확인
    Properties/AssemblyInfo.cs  **버전은 여기 한 곳** (AssemblyVersion·FileVersion = x.y.z.0, InformationalVersion = x.y.z)
    Resources/            app.ico(커밋됨, tools\make-icon.ps1로 그림), fetch-restic.ps1이 만드는 restic.exe.gz / .sha256 / .version (git 제외)
  server/                 맥 서버 (9단계) — 사용법은 server/README.md
    wbserver.sh           install / account / publish / status / restart / lid-awake / uninstall (macOS bash 3.2)
    Caddyfile.template    Caddy 설정 틀: /backup/* → rest-server, /download/ → exe 페이지, 그 밖은 /download/로
    download.html.template  받기 페이지 틀 (버전·크기·SHA-256·날짜, SmartScreen 안내)
  tools/
    fetch-restic.ps1      restic 공식 릴리스 받기 → SHA256SUMS로 확인 → gzip
    build.ps1             빌드 → dist\WowBackup.exe
    release.ps1           배포용: 버전 확인 → 빌드 → exe 버전 대조 → dist\WowBackup.exe.sha256, -Tag면 git 태그 v<버전> 푸시
    make-icon.ps1         앱 아이콘 그리기 (System.Drawing, PNG 항목 9개 크기 ICO) — 모양 바꿀 때만
    dev-server.ps1        개발용 rest-server (윈도우판 받기·확인 → tools\.dev, --private-repos)
    dev-proxy.ps1         개발용 Caddy (같은 Caddyfile 틀로 http://localhost:8443, dist exe를 /download/에)
  docs/
```

## 빌드 환경

- Visual Studio Build Tools 2019 이상 (MSBuild). `vswhere`로 자동으로 찾음.
- .NET Framework 4.8 타기팅 팩이 없어도 됨: NuGet `Microsoft.NETFramework.ReferenceAssemblies.net48`을 씀.
  - XAML이 같은 프로젝트의 타입(`c:Loc`)을 참조하면 MSBuild가 임시 프로젝트 `*_wpftmp.csproj`를 만드는데,
    여기엔 NuGet 참조가 안 붙어서 "v4.8 참조 어셈블리를 찾을 수 없음"(MSB3644)이 난다.
    그래서 csproj에서 `TargetFrameworkRootPath`를 `%USERPROFILE%\.nuget\packages\...\build\`로 직접 지정해 둠.
  - 같은 이유로 `System.Xml`처럼 간접 참조되는 어셈블리도 csproj에 명시해야 함 (CS0012).
- restic 버전은 `tools\fetch-restic.ps1`의 `$Version` (현재 0.20.0). 바꾸면 `client\Resources\restic.*` 지우고 다시 빌드.
- tools의 .ps1은 **UTF-8 BOM**으로 저장 (Windows PowerShell 5.1이 한글을 깨뜨리지 않게).

## 결과물

- `dist\WowBackup.exe` 약 13.5MB (앱 + gzip restic + 아이콘). 그 외 파일 없음. `release.ps1`은 옆에 `WowBackup.exe.sha256`도 만듦.
- 실행 시 restic이 `%TEMP%\WowBackup\restic-2683eb2b061f.exe`(38.1MB)로 풀림. 해시가 맞으면 다음 실행 때 재사용.

## 비밀번호 계산 방식 (v1, 바꾸면 기존 저장소를 못 엶)

```
master = PBKDF2-HMAC-SHA256(비밀번호, salt = "wow-backup/v1/" + 소문자 사용자 이름, 200000회, 32바이트)
서버 비밀번호   = base64url(HMAC-SHA256(master, "server"))   → rest-server 로그인(HTTP Basic)
저장소 비밀번호 = base64url(HMAC-SHA256(master, "repo"))     → restic 암호화, 서버로 보내지 않음
.htpasswd 줄    = 사용자:{SHA}base64(SHA1(서버 비밀번호))     → rest-server가 읽는 형식
```

- 서버 비밀번호가 새어도 저장소 비밀번호는 알 수 없다. 서버 비밀번호는 무작위 256비트라 `{SHA}`(솔트 없음)로도 충분.
- 앱의 [서버 계정 줄 복사]가 위 줄을 클립보드에 넣는다. 맥의 `.htpasswd`에 붙여 넣으면 됨.
- "이 PC에 비밀번호 저장": DPAPI(CurrentUser, entropy `wow-backup/dpapi/v1`). 끄면 즉시 지움.

## 저장소 연결 확인 흐름

1. 입력 확인: 서버 주소(http/https, 주소에 계정 넣지 않음), 사용자 이름 `^[A-Za-z0-9._-]{1,32}$`, 비밀번호.
2. **HTTP로 먼저 확인**: `HEAD {서버}/{사용자}/config` (10초 제한) → 200 있음 / 404 없음 / 401·403 로그인 실패 / 연결 안 됨.
   - 이유: **restic은 서버에 닿지 않으면 수 분 동안 재시도**한다 (실측: 3분 넘게 안 끝남). 그래서 restic 실행 전에 항상 HTTP로 먼저 확인.
   - 5단계 이후 백업·복원도 같은 원칙으로 시작 전에 확인하고, 실행 중에는 취소 버튼을 둘 것.
3. 저장소가 있으면 `restic cat config`로 저장소 비밀번호 확인. 종료 코드 12 = 비밀번호 틀림, 10 = 저장소 없음 (restic 0.17+).
4. 404면 [저장소 만들기] 활성화 → `restic init`.
- restic 환경 변수: `RESTIC_REPOSITORY=rest:{서버}/{사용자}/`, `RESTIC_PASSWORD`, `RESTIC_REST_USERNAME`, `RESTIC_REST_PASSWORD`.
  비밀번호를 명령줄에 넣지 않는다. 사용자 PC의 `RESTIC_PASSWORD_FILE` 등은 지우고 실행.
- 지금은 모든 restic 명령에 `--no-cache` (PC방에 캐시를 남기지 않으려고). 5단계에서 큰 저장소 속도가 문제면
  `%TEMP%\WowBackup\cache`를 쓰고 종료 시 지우는 방식으로 바꿀 것.

## 백업 동작 (5단계)

- 순서: 폴더·restic·입력 확인 → **WoW 실행 중이면 막음** → HTTP로 서버·저장소 확인 → `restic backup --json`.
- 작업 폴더를 `_forever_`로 두고 `Interface\AddOns`, `WTF`를 **상대 경로**로 넘긴다. 스냅샷 정보의 `paths`에는 절대 경로가
  적히지만, **스냅샷 안의 트리는 `/Interface/AddOns/...`, `/WTF/...`로 상대 경로**다 (7단계에서 `restic ls`로 확인,
  5단계 때 적었던 "트리도 절대 경로"는 틀린 내용이었음). 그래서 어느 PC·어느 설치 폴더로든 같은 경로로 복원된다.
  → 백업 명령의 작업 폴더·상대 경로 방식을 바꾸면 복원이 깨지므로 **바꾸지 말 것**.
- 태그: `wowbackup`, `manual`, 메모가 있으면 `memo:<메모>` (쉼표는 restic 태그 구분자라 공백으로 바꿈, 최대 100자).
  6단계 보관 정책은 `memo:` 태그가 있는 스냅샷을 지우지 않는다.
- 호스트 이름은 PC 이름 그대로(어느 PC에서 백업했는지 보이게). 보관 정책은 PC 구분 없이 저장소 전체 기준(6단계 참고).
- 진행률: `RESTIC_PROGRESS_FPS=4`, `status` 메시지의 `percent_done`·`files_done/total_files`·`bytes_done/total_bytes`.
  결과는 `summary`의 `snapshot_id`, `files_new/changed/unmodified`, `data_added_packed`(실제로 올린 양), `total_duration`.
- 종료 코드 3 = 스냅샷은 만들었지만 일부 파일을 못 읽음 → "읽지 못한 파일이 n개" 경고와 함께 완료로 표시.
- **취소**: restic 프로세스를 강제로 끝내고 `restic unlock`을 실행한다. 그런데 윈도우에서는 **잠금이 남는다**
  (unlock이 죽은 프로세스의 잠금으로 판단하지 못함, restic은 30분 지나야 오래된 잠금으로 봄).
  백업끼리는 서로 막지 않아서(공유 잠금) 바로 다시 백업할 수 있음을 확인했다. forget/prune은 배타 잠금이라 막히는데,
  **강제 종료 후 1.5초 기다렸다가 `unlock`** 하면 지워지는 것을 확인 → 취소 처리에 넣었고, 삭제 전에도 `unlock`을 한 번 더 한다(6단계).
- 취소한 백업이 올린 데이터는 인덱스가 저장되지 않아 다음 백업 때 다시 올라간다(600MB 재업로드 확인). 남은 조각은 6단계 prune이 정리.
- 창을 닫으면 진행 중인 restic도 끝낸다.

## 백업 목록·삭제·보관 정책 (6단계)

- 목록: `restic snapshots --json --no-lock --tag wowbackup` → 최신순. [연결 확인]이 "연결됨"이면 자동으로 불러오고,
  [목록 새로고침]으로 다시 읽는다. 열: 시간 / 메모 / PC / 파일 수 / 크기(`summary`) / 짧은 ID.
  `pre-restore` 태그(7단계 복원 전 자동 백업)는 메모 칸에 "(복원 전 자동 백업)"으로 표시.
- 보관 정책(`ResticRepo.RetentionCandidates`): 최신순으로 **31번째부터, 메모 없는 것**만 지울 후보.
  restic의 `forget --keep-last 30 --keep-tag ...`를 쓰지 않고 앱이 직접 고른다
  - `--keep-tag`는 태그 값이 정확히 같아야 해서 `memo:*` 같은 접두어 지정이 안 됨
  - `--group-by` 기본값(host,paths)이면 PC마다 30개씩 남게 됨
- 자동 정리: 앱에서 백업이 성공하면 바로 목록을 다시 읽고 후보가 있으면 `forget --prune <id...>` →
  백업 결과에 "오래된 백업 n개를 정리했습니다" 덧붙임. 정리가 실패해도 백업 자체는 성공으로 두고 "정리 실패" 안내만.
- 선택 삭제: 목록에서 여러 개 고르기(Ctrl/Shift) → [선택 삭제] → 예/아니오 확인 창(최대 10개 나열, 되돌릴 수 없다는 경고).
  메모 붙은 백업도 직접 고르면 지울 수 있음.
- 삭제 순서: HTTP 확인 → `unlock`(끝난 작업 잠금 정리) → `forget --prune id...` (제한 30분).
  종료 코드 11(잠김) → "다른 작업이 저장소를 사용 중입니다 (PC, PID n)" — 다른 PC가 실제로 백업 중인 경우.
- `--prune`이라 지운 백업만 쓰던 데이터, 취소한 백업이 남긴 조각도 이때 서버에서 정리된다.

## 복원 (7단계)

- 열기: 백업 목록에서 **하나** 고르고 [복원...] (또는 두 번 클릭). 폴더·restic·로그인 정보 확인 후 `RestoreWindow`를 띄운다.
- 내용 읽기: `ls --json --no-lock <id> /Interface/AddOns`(바로 아래만 = 애드온 폴더) + `ls --json --no-lock <id> /WTF --recursive`.
  파일 내용은 받지 않는다. `SnapshotContents.From`이 아래처럼 나눈다:
  - 애드온: `/Interface/AddOns/<폴더>` (AddOns 바로 아래 파일은 무시)
  - WTF 공용: `/WTF` 바로 아래에서 `Account` 폴더를 뺀 것 (Config.wtf 등)
  - 계정 공용: `/WTF/Account/<계정>` 바로 아래 파일 + `SavedVariables` 폴더 (서버 폴더 바로 아래 파일도 여기에)
  - 캐릭터: `/WTF/Account/<계정>/<서버>/<캐릭터>` 폴더
- 창: 왼쪽 애드온, 오른쪽 WTF(공용 → 계정 → 계정 공용 / 서버 → 캐릭터) 체크 트리. 부모를 누르면 자식 전체, 일부만이면 중간 상태.
  이 PC에 없는 애드온은 "— 이 PC에 없음" 표시. 처음엔 아무것도 안 골라져 있음, [모두 선택]/[선택 해제].
  옵션 "이 백업에 없는 애드온은 이 PC에서 지우기 (n개)" (기본 꺼짐, 고른 항목과 상관없이 백업에 없는 애드온 전부 대상).
- 단위는 **항목 교체**: 고른 애드온 폴더·캐릭터 폴더는 통째로 백업 것으로 바뀜(백업 뒤 생긴 파일도 사라짐).
  공용·계정 공용은 그 아래 항목(파일, SavedVariables 폴더)별로 교체. 고르지 않은 것·백업에 없는 것은 그대로.
- 순서 ([복원] → 게임 실행 중이면 막음 → 예/아니오 확인 창에 고른 것 나열):
  1. `RestoreApplier.Prepare`: `_forever_\.wowbackup-restore\` 비움. 단 `old`에 **파일**이 남아 있으면(지난 복원이 되돌리기까지 실패)
     지우지 않고 막으며 경로를 알려 줌.
  2. 복원 전 자동 백업: `backup` 태그 `wowbackup`, `pre-restore` (메모 없음 → 자동 정리 대상). 이 PC에 AddOns·WTF가 둘 다 없으면 건너뜀.
     실패하면 복원하지 않음. 이 백업 뒤에는 자동 정리를 하지 않는다(지금 복원하는 백업이 31번째로 밀려 지워지지 않게).
  3. `restore --json <id> --target <작업>\new --include-file <작업>\include.txt` — 고른 항목만 받음.
     패턴은 `/` + 상대 경로, 글롭 문자 `* ? [`는 `[*]`처럼 감쌈. 파일로 넘겨 명령줄 길이 제한을 피하고, 한글 이름도 UTF-8로 그대로 됨.
  4. `RestoreApplier.Apply`: 항목마다 기존 것을 `old`로 옮기고 `new`의 것을 제자리로 옮김(같은 드라이브라 바로 끝남).
     실패하면 거꾸로 되돌리고, 다 되돌리면 `old`도 지운다. 끝나면 작업 폴더 삭제(성공 시 원본은 복원 전 백업에 있음).
- 취소: 1~3단계(복원 전 백업, 받기)만 가능 → restic을 끝내고 `unlock`, 작업 폴더 삭제, 이 PC는 그대로. 4단계(교체) 중에는 취소·창 닫기 막음.
- 끝나면 메인 창이 백업 대상을 다시 훑고 목록을 다시 읽는다 (맨 위에 "(복원 전 자동 백업)").

## 다른 PC로 복원: 계정·캐릭터 연결 (8단계)

- 폴더 경로는 스냅샷 안이 상대 경로라 원래 상관없음. 이 단계는 **이 PC의 계정·캐릭터 이름이 백업과 다를 때** 어디에 넣을지 고르는 것.
- 복원 창에서 계정 공용 설정이나 캐릭터를 고르면 아래에 "복원 위치" 칸이 나타난다 (WTF 계정 항목을 안 고르면 숨김).
  - 계정 줄: `계정 <백업 계정> → [이 PC의 계정들 / "<백업 계정> (새로 만듦)"]`
    기본값: 같은 이름이 있으면 그것 → 없고 **백업·이 PC 둘 다 계정이 하나뿐이면 이 PC의 그 계정**(PC마다 폴더 이름만 다른 흔한 경우)
    → 아니면 같은 이름으로 새로 만듦.
  - 캐릭터 줄(들여쓰기): `<캐릭터> - <서버> → ["같은 이름: 서버 / 캐릭터" (없으면 "(새로 만듦)") / 고른 계정의 이 PC 캐릭터들]`.
    계정을 바꾸면 그 계정의 캐릭터 선택은 같은 이름으로 되돌린다.
  - 체크를 바꿔 목록을 다시 만들어도 고른 위치는 유지(`_accountTargets`, `_charTargets`). 체크가 한꺼번에 많이 바뀌어도 갱신은 한 번(Dispatcher로 모음).
- 경로 계산(`RestoreWindow.Plan`): 캐릭터 = `WTF\Account\<대상 계정>\<대상 서버>\<대상 캐릭터>`,
  계정 공용 = 항목 경로의 계정 부분만 대상 계정으로. 애드온·WTF 공용은 그대로.
  - restic은 **백업 안 경로**로 받아(`new\WTF\Account\<백업 계정>\...`), `RestoreApplier.Apply`가 (백업 안 경로 → 넣을 경로) 쌍으로 옮긴다.
    되돌릴 때도 쌍 기준(`old`에는 넣을 경로로 보관).
  - 넣을 경로가 겹치면(두 캐릭터 → 같은 캐릭터) 확인 창 전에 막음. 서로 맞바꾸기(A→B, B→A)는 백업 쪽에서 오므로 됨.
- 확인 창에 바뀐 것은 `Char1 - RealmA → OTHERACC / RealmC / NewChar`, `계정 X의 공용 설정 → 계정 Y`처럼 표시.
- 한계(창에 안내): 계정 공용 SavedVariables 안에 "캐릭터 - 서버" 이름으로 저장된 애드온 프로필은 다른 캐릭터로 넣어도 이름이 바뀌지 않음
  (파일 내용을 고치지 않는다). 캐릭터 폴더 안 파일(매크로·단축키·캐릭터별 SavedVariables)은 이름을 담지 않아 그대로 쓸 수 있다.

## 맥 서버 (9단계)

사용자용 설명은 [server/README.md](../server/README.md). 여기는 만든 방식과 이유.

- 버전 고정: Caddy **2.11.9**, rest-server **0.15.0** (`wbserver.sh` 맨 위, `tools\dev-proxy.ps1`·`dev-server.ps1`의 `$Version`).
  공식 GitHub 릴리스에서 받고 rest-server는 `SHA256SUMS`, Caddy는 `caddy_<버전>_checksums.txt`(**SHA-512**)로 확인.
  파일 이름: `rest-server_<v>_darwin_arm64.tar.gz`, `caddy_<v>_mac_arm64.tar.gz` (Intel 맥이면 amd64로 자동).
- 설치 위치 `~/wowbackup-server/` (`WB_ROOT`로 변경 가능, 공백 불가): `bin/`, `data/`(700, `.htpasswd` 600), `www/download/`, `logs/`,
  `Caddyfile`, `server.conf`(DOMAIN, EMAIL — 다른 명령이 읽음).
- 자동 시작: `/Library/LaunchDaemons/com.wowbackup.{rest-server,caddy}.plist`, **`UserName` = 설치한 사용자**
  (root로 돌리지 않음, 로그인 없이 부팅 때 실행, `KeepAlive`). macOS Mojave 이후는 일반 사용자도 80/443을 열 수 있어서 가능.
  `HOME`을 넣어 Caddy 인증서가 `~/Library/Application Support/Caddy`에 저장되게 함.
- rest-server: `--path data --listen 127.0.0.1:8000 --private-repos --htpasswd-file data/.htpasswd` — 밖에서 직접 못 들어옴.
  `account` 명령은 `.htpasswd`에서 같은 사용자 줄을 바꾸고 rest-server를 `kickstart -k`로 다시 시작.
- Caddy: `handle_path /backup/*`가 앞의 `/backup`을 떼서 넘긴다 → 앱 서버 주소는 `https://<도메인>/backup`,
  restic 저장소 주소는 `rest:https://<도메인>/backup/<사용자>/`, 앱의 HTTP 확인은 `HEAD .../backup/<사용자>/config`.
  `admin off`(설정 바꾸면 restart), access 로그 10MB×5. 업로드 크기 제한 없음(Caddy 기본).
- 틀 채우기: `wbserver.sh`의 `fill`(bash 문자열 치환)과 `dev-proxy.ps1`의 `Fill-Template`이 **같은 틀 파일**을 쓴다
  → 윈도우에서 시험한 라우팅이 맥과 같다.
- 잠자기: `pmset -c sleep 0 disksleep 0 displaysleep 10`(전원 연결 시). 뚜껑 닫기는 `lid-awake on` = `pmset -a disablesleep 1`.
- 방화벽이 켜져 있으면 `socketfilterfw --add/--unblockapp`으로 caddy 허용.
- `.gitattributes`로 `*.sh`, `*.template`은 LF 고정 (윈도우에서 커밋해도 맥에서 깨지지 않게), `wbserver.sh`는 실행 권한(100755)으로 커밋.

## 배포 (10단계)

새 버전 내는 순서:
1. `client\Properties\AssemblyInfo.cs`의 세 버전을 올림 (예: 1.0.1 → `1.0.1.0`, `1.0.1.0`, `1.0.1`). 커밋·푸시.
2. `.\tools\release.ps1 -Tag` → 빌드, exe의 ProductVersion이 맞는지 확인, `dist\WowBackup.exe.sha256`, git 태그 `v1.0.1` 푸시.
   (커밋 안 된 변경이 있거나 같은 태그가 있으면 거부)
3. exe를 맥으로 옮겨 `./wbserver.sh publish ~/Downloads/WowBackup.exe` → 받기 페이지에 버전·크기·SHA-256·날짜.

- 받기 페이지의 버전: `publish`가 exe 버전 리소스의 `ProductVersion`(UTF-16)을 perl로 읽음 (macOS 기본 perl). 못 읽으면 `?`.
- `release.ps1`의 git 호출은 `ErrorActionPreference=Continue` + 종료 코드로 판단 (5.1은 git의 stderr 진행 메시지를 오류로 끊음 — 처음 v1.0.0 때 태그는 올라갔는데 스크립트가 멈췄음).
- 1.0.0: 태그 `v1.0.0` 푸시됨 (2026-12-07).
- GitHub 릴리스(파일 첨부)는 안 씀 — `gh`가 없고 배포 경로는 맥 `/download/` 하나. 태그만 남김.
- 서명 안 한 exe라 처음 실행 때 SmartScreen "Windows의 PC 보호" → [추가 정보] → [실행]. 받기 페이지에 안내.
- **서버 주소 자동 채우기**: 설정에 주소가 비어 있을 때만, exe의 `:Zone.Identifier` 스트림 `HostUrl`이
  `http(s)://호스트[:포트][/앞경로]/download/<파일>.exe`면 `.../backup`을 칸에 넣음. `/download/` 뒤에 `/`가 더 있으면(GitHub 릴리스 등) 무시.
  .NET Framework 파일 API는 `파일:스트림` 경로를 거부할 수 있어 `CreateFileW`로 직접 엶. 저장은 다른 설정처럼 연결 확인·언어 변경 때.
- **정보 창**: 상태 줄 오른쪽 [정보]. restic BSD 라이선스는 바이너리 배포 때 고지를 함께 줘야 해서 `THIRD-PARTY-NOTICES.md`를 exe에 넣어 보여 줌.
  - XAML `Run.Text`는 기본 양방향 바인딩이라 `Loc` 인덱서(읽기 전용)에 묶으면 시작 시 예외 → `Mode=OneWay` 필수.
  - Hyperlink의 UI Automation Invoke는 동기라 클릭 처리 안에서 `ShowDialog`하면 자동화 시험이 멈춤 → `Dispatcher.BeginInvoke`로 연다.
- 아이콘: `ApplicationIcon`(exe·작업 표시줄) + `Resource`(정보 창 그림). 창 제목줄은 WPF가 exe 아이콘을 씀.

## 개발용 서버 쓰는 법

1. `.\tools\build.ps1` 후 `dist\WowBackup.exe` 실행 → 서버 주소 `http://localhost:8000`, 사용자 이름·비밀번호 입력
2. [서버 계정 줄 복사] → `.\tools\dev-server.ps1 -HtpasswdLine '<복사한 줄>'` (다음부터는 인수 없이)
3. 앱에서 [연결 확인] → "저장소가 아직 없습니다" → [저장소 만들기] → [연결 확인] "연결됨"
- 데이터는 `tools\.dev\data\<사용자>\` (git 제외). 처음부터 다시 하려면 이 폴더를 지운다.
- 맥과 같은 Caddy 앞단까지 시험: `.\tools\dev-proxy.ps1`도 띄우고 서버 주소를 `http://localhost:8443/backup`으로.

## 작업 순서와 진행 상황

| 단계 | 내용 | 상태 |
|---|---|---|
| 1 | 프로젝트 뼈대, restic 내장 | ✅ 완료 (2026-12-04) |
| 2 | WoW 폴더 등록 (자동 찾기·직접 선택·바로잡기·상태 표시), 한/영 전환 | ✅ 완료 (2026-12-04) |
| 3 | 백업 대상 보기 (AddOns 목록, WTF 계정·서버·캐릭터, 크기) | ✅ 완료 (2026-12-04) |
| 4 | 저장소 연결 설정 (서버 주소·사용자·비밀번호, 연결 확인, 저장소 만들기, 서버 계정 줄, 비밀번호 저장 여부) | ✅ 완료 (2026-12-04) |
| 5 | 백업 실행 (게임 실행 중 차단, 메모, 진행률, 취소) | ✅ 완료 (2026-12-04) |
| 6 | 스냅샷 목록·삭제·보관 정책 (최근 30개 + 메모 붙은 것 유지) | ✅ 완료 (2026-12-04) |
| 7 | 복원 (전체/WTF만/애드온별/캐릭터별, 복원 전 자동 백업) | ✅ 완료 (2026-12-07) |
| 8 | 다른 PC로 복원 (계정·캐릭터 이름 연결) | ✅ 완료 (2026-12-07) |
| 9 | 서버 구성 (맥: Caddy + rest-server, launchd, 잠자기 방지) | ✅ 도구 완료 (2026-12-07) · **맥에 실제 설치는 사용자가** |
| 10 | 배포 정리 (버전 1.0.0, 아이콘, 정보·라이선스 창, 서버 주소 자동 채우기, release.ps1, 받기 페이지 버전·SmartScreen 안내, 사용 설명서) | ✅ 완료 (2026-12-07) |
| 차후 | 애드온 업데이트 알림, 종료 시 자동 백업 | |

## 확인한 것

이 PC에는 WoW가 없어서 가짜 폴더(`World of Warcraft\_forever_\{Interface\AddOns\3개, WTF\Account\TESTACC\RealmA·RealmB\캐릭터 3개}`)로 확인.
UI는 UI Automation 스크립트로 버튼 누르기·값 넣기·문구 읽기, 화면은 PrintWindow로 캡처.

1~2단계
- 설정에 설치 폴더(`World of Warcraft`)를 넣어 두면 `_forever_`로 바로잡혀 저장됨
- 상태 표시 "확인됨 · 애드온 3개 · 계정 1개 · 캐릭터 3개", 한국어 ↔ English 즉시 전환·저장
- restic 풀기·해시 확인 후 "restic 0.20.0 준비됨", WoW 없는 PC 첫 실행 시 "아직 등록된 폴더가 없습니다"
- [폴더 선택] 누르면 탐색기 스타일 선택 창이 열림

3단계
- `.toc` 읽기: `Title-koKR` 우선(한국어일 때), 색 코드(`|cff..|r`)·아이콘(`|T..|t`) 제거, 폴더 이름과 다른 `.toc`(예: `_Forever.toc`)도 읽음
- 요약 "AddOns 49.1 KB (파일 4개) · WTF 18 B (파일 1개)", WTF 트리 계정 → 서버 → 캐릭터

4단계 (tools\dev-server.ps1로 띄운 rest-server 0.15.0 + restic 0.20.0)
- 빈 입력 → 안내 문구 / 서버 꺼짐 → 몇 초 안에 "서버에 연결할 수 없습니다"
- 서버 켬 → "저장소가 아직 없습니다" → [저장소 만들기] 활성화 → 만들기 → "연결됨 · 저장소 확인 완료"
- 다른 비밀번호 → "서버 로그인에 실패했습니다" (계산된 서버 비밀번호가 달라 401)
- 서버 비밀번호는 맞고 저장소 비밀번호만 틀림 → restic 종료 코드 12 확인 (앱은 "저장소 비밀번호가 맞지 않습니다")
- 문서의 v1 계산식을 PowerShell로 따로 계산한 `.htpasswd` 줄이 앱이 만든 줄과 같음
- 비밀번호 저장 켬 → 설정에 DPAPI 값 저장, 풀면 원래 비밀번호 / 다시 열면 자동 입력 / 끄면 즉시 삭제

5단계 (개발 서버, 가짜 폴더)
- 메모 붙여 첫 백업 → "새 파일 5 · 올린 양 8.1 KB", 태그 `wowbackup | manual | memo:첫 백업  "테스트"` (쉼표→공백, 따옴표 유지)
- 바뀐 것 없이 다시 → "새 파일 0, 그대로 5 · 올린 양 0 B"
- 600MB(무작위 4MB × 150개) 애드온 추가 → 진행 막대·"백업 중 26% · 파일 37/155 · 154.5 MB/600 MB" 표시 → [취소] → "취소했습니다", 스냅샷 안 생김
- 다시 끝까지 → 새 파일 150, 600.1 MB 업로드, 66초 (localhost)
- `_forever_` 안의 `Wow.exe` 실행 중 → "WoW가 실행 중입니다 (Wow)"로 막음

6단계 (개발 서버, 가짜 폴더)
- CLI로 백업 30개 추가(총 33개) → [연결 확인] 후 목록 자동 표시 "백업 33개 (메모 붙은 것 1개)"
- 앱에서 백업 → "오래된 백업 3개를 정리했습니다" → 31개. 가장 오래된 메모 붙은 백업(`memo:첫 백업  "테스트"`)은 남음(restic CLI로도 확인)
- 선택 없이 [선택 삭제] → 안내 / 확인 창 [아니오] → 그대로 / [예] → "백업 1개를 지웠습니다"
- 600MB 백업을 도중에 취소한 직후 삭제 → 남은 잠금이 정리돼 정상 삭제
- 다른 PC 이름으로 CLI 백업이 진행 중일 때 삭제 → "다른 작업이 저장소를 사용 중입니다 (DESKTOP-…, PID …)"

7단계 (개발 서버, 가짜 폴더에 캐릭터 파일·계정 설정·한글 캐릭터 `한글캐릭` 추가) — 스크립트 `uitest7.ps1`, `uitest7b.ps1`(세션 임시 폴더)
- 메모 "복원 기준"으로 백업 → 이 PC를 바꿈(Details 수정, WeakAuras 삭제, NewAddon 추가, Config.wtf·Char1·한글캐릭 수정, Char1에 새 파일)
- 선택 없이 [복원...] → "하나만 선택해 주세요"
- 일부 복원(Details, WeakAuras "— 이 PC에 없음", Char1, 한글캐릭) → "4개 항목 교체 · 복원 전 백업 xxxx"
  - 고른 것만 원래대로, Char1의 백업 뒤 생긴 파일은 사라짐(폴더 통째 교체), 안 고른 Config.wtf·NewAddon은 그대로, 작업 폴더 삭제됨
  - 목록 맨 위에 "(복원 전 자동 백업)" 행
- `_forever_\Wow.exe` 실행 중 → 복원 창에서 "WoW가 실행 중입니다"로 막음
- [모두 선택] + "백업에 없는 애드온 지우기" → "10개 항목 교체, 애드온 1개 삭제", NewAddon 삭제·Config.wtf·계정 설정 원래대로
- 600MB 애드온 복원 중 "받는 중 3%"에서 [취소] → "이 PC의 파일은 바뀌지 않았습니다", 폴더·작업 폴더 없음 → 다시 끝까지 → 150개 복원
- `old`에 파일이 남아 있으면 → "지난번 복원이 중간에 끊겨…" + 경로 안내로 막음
- 캐릭터 폴더 안 파일을 잠가 교체 중 실패 → "복원 실패 … 원래대로 두었습니다", 먼저 교체됐던 Details·Config.wtf도 이 PC의 것으로 되돌아옴,
  작업 폴더 삭제됨(처음엔 빈 폴더가 `old`에 남아 다음 복원을 막는 문제가 있어 고침)

8단계 (가짜 폴더의 `TESTACC`를 `OTHERACC`로 바꿔 다른 PC 흉내) — 스크립트 `uitest8.ps1`, 7단계 되돌리기(`uitest7b.ps1`) 다시 통과
- 계정 공용·Char1·한글캐릭 고름 → "복원 위치" 칸 표시, 계정 `TESTACC → OTHERACC` 자동, Char1은 "같은 이름"
- 한글캐릭 → `RealmC / NewChar`(이 PC에만 있는 캐릭터) 고르고 복원 → OTHERACC의 Char1·NewChar·계정 설정이 백업 것으로,
  NewChar에 원래 있던 파일은 사라짐(폴더 통째 교체), `TESTACC` 폴더는 안 생김
- Char1·Char2를 둘 다 Char1로 → "두 항목을 같은 곳에 복원할 수 없습니다"로 막음
- 이 PC 계정이 둘(OTHERACC, ALT) → 기본은 "계정 TESTACC (새로 만듦)", ALT로 바꾸면 캐릭터 선택지가 ALT의 캐릭터로 바뀜 → `AltChar`로 복원됨
- 테스트 팁: 백업이 많아지면 목록 아래쪽 행은 화면에 안 만들어져(UI 가상화) 못 찾는다 → 스크롤하며 찾기(`SelectBase`)

9단계 (이 PC: rest-server + `dev-proxy.ps1`의 Caddy 2.11.9, 맥과 같은 Caddyfile 틀) — 스크립트 `uitest9.ps1`
- Caddy·rest-server 최신 릴리스·파일 이름·체크섬 형식을 GitHub API로 확인, Caddy 윈도우판 SHA-512 확인 통과
- 주소별 응답: `/backup/tester/config` 로그인 200 · 로그인 없이 401 · 남의 저장소 `/backup/other/` 401 · `/backup/.htpasswd` 401,
  `/download` 308→`/download/`, `/download/` 200, `/` 302→`/download/`
- 받은 exe의 SHA-256이 페이지 표시·dist와 같음
- 앱 서버 주소 `http://localhost:8443/backup`: 틀린 비밀번호 "서버 로그인 실패" → 연결 확인·목록 → 백업(+자동 정리 13개) → 복원 전 백업 + 복원 완료
- `wbserver.sh`: `bash -n` 문법 통과, `fill`을 떼어 두 틀에 돌려 결과 확인 (나머지는 macOS 전용 명령이라 여기서 실행 못 함)

10단계 (dist exe를 복사해 Zone.Identifier를 직접 붙여 실행) — 스크립트 `uitest10.ps1`
- `HostUrl=https://mywow.example.net/download/WowBackup.exe` → 서버 주소 칸 `https://mywow.example.net/backup`
- `https://home.example.org:8443/wow/download/WowBackup.exe` → `https://home.example.org:8443/wow/backup`
- GitHub 릴리스 주소(`/releases/download/v1.0.0/WowBackup.exe`) → 빈칸 (처음엔 잘못 채워서 고침), 스트림 없음 → 빈칸,
  설정에 주소가 이미 있음 → 그대로
- 상태 줄 "버전 1.0.0 · 정보", [정보] → 버전 1.0.0 · restic 0.20.0, 소스 주소, 설정 파일 경로, restic BSD 고지 전문. 영어로 바꾸면 "About"
- 제목줄·정보 창에 새 아이콘. `release.ps1`(태그 없이): 버전 대조 통과, `.sha256` 생성
- `publish`의 버전 읽기(perl 정규식)를 dist exe에 돌려 `1.0.0`, 받기 페이지 틀의 빈칸(`__X__`) 모두 채워짐
- 테스트 주의: Zone.Identifier(ZoneId=3)가 붙은 exe를 `Start-Process`(셸)로 띄우면 "보안 경고" 창이 뜬다 →
  `ProcessStartInfo.UseShellExecute = $false`로 직접 실행

## 확인 못 한 것

- 실제 WoW 설치 PC에서 자동 찾기(레지스트리·흔한 위치), PC방 PC 실행
- **맥에서 `wbserver.sh install` 실제 실행** (launchd 등록·pmset·방화벽·Let's Encrypt 인증서 발급), 실제 HTTPS로 앱 연결,
  공유기 포트포워딩·DDNS, 정전·재부팅 뒤 자동 시작 — 맥이 이 PC에 없어 시험 못 함. 처음 설치 때 `status` 결과를 보고 고칠 것
- 백업이 수백 개·용량이 큰 저장소에서 목록·prune 속도 (`--no-cache`라 느릴 수 있음)
- 실제 WoW의 큰 WTF(파일 수천 개)에서 복원 창 내용 읽기(`ls --recursive`) 속도, 영어 화면의 복원 창 모양
- 복원 창 체크 상자·복원 위치 선택 상자를 마우스로 누르는 흐름 (테스트는 UI Automation으로 켬)
- 실제 다른 PC(다른 계정 폴더 이름)에서 복원한 설정으로 게임이 정상적으로 뜨는지
- 실제 브라우저(Edge·Chrome)로 맥 `/download/`에서 받은 exe의 Zone.Identifier에 HostUrl이 들어가는지 (브라우저·설정에 따라 없을 수 있음 → 그땐 손으로 입력)
- SmartScreen 경고 문구·흐름 (받은 exe를 실제로 실행할 때), 맥 `publish`의 perl 버전 읽기 (윈도우 Git Bash perl로만 확인)
- 폴더 선택 창에서 실제로 폴더를 고르는 흐름 (창이 열리는 것과 경로 바로잡기 로직은 따로 확인)
