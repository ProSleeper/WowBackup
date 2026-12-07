#!/bin/bash
# WowBackup 서버 설치·관리 (macOS, Apple Silicon/Intel). 맥 기본 bash 3.2로 돈다.
# WowBackup server setup & management for macOS.
#
#   ./wbserver.sh install <도메인> [이메일]   Caddy + rest-server 설치, 자동 시작 등록, 잠자기 끄기 (다시 실행 = 업데이트)
#   ./wbserver.sh account '<서버 계정 줄>'      앱의 [서버 계정 줄 복사] 값을 등록 (같은 사용자면 바꿈)
#   ./wbserver.sh publish <WowBackup.exe>      /download 에 exe 올리기
#   ./wbserver.sh status                       실행 상태·주소 확인·최근 로그
#   ./wbserver.sh restart                      둘 다 다시 시작
#   ./wbserver.sh lid-awake on|off             뚜껑을 닫아도 잠들지 않게 (전원 연결 상태 권장)
#   ./wbserver.sh uninstall                    자동 시작 해제 (백업 데이터는 남김)
#
# sudo 없이 실행한다. 관리자 권한이 필요한 곳(launchd 등록, pmset)에서만 비밀번호를 묻는다.
set -euo pipefail

CADDY_VERSION="2.11.9"
REST_VERSION="0.15.0"
REST_PORT="8000"
ROOT="${WB_ROOT:-$HOME/wowbackup-server}"
HERE="$(cd "$(dirname "$0")" && pwd)"
LABEL_REST="com.wowbackup.rest-server"
LABEL_CADDY="com.wowbackup.caddy"
DAEMONS="/Library/LaunchDaemons"
CONF="$ROOT/server.conf"

say()  { printf '%s\n' "$*"; }
die()  { printf '오류: %s\n' "$*" >&2; exit 1; }

[ "$(id -u)" != "0" ] || die "sudo 없이 실행해 주세요: ./wbserver.sh $*"
[ "$(uname -s)" = "Darwin" ] || die "맥(macOS)에서만 실행합니다."
case "$ROOT" in *" "*) die "설치 경로에 공백이 있으면 안 됩니다: $ROOT (WB_ROOT로 바꿀 수 있음)";; esac

arch_names() {   # rest-server / caddy 파일 이름의 아키텍처 부분
	case "$(uname -m)" in
		arm64)  REST_ARCH="darwin_arm64"; CADDY_ARCH="mac_arm64" ;;
		x86_64) REST_ARCH="darwin_amd64"; CADDY_ARCH="mac_amd64" ;;
		*) die "지원하지 않는 CPU: $(uname -m)" ;;
	esac
}

load_conf() {
	[ -f "$CONF" ] || die "아직 설치하지 않았습니다. 먼저: ./wbserver.sh install <도메인>"
	# shellcheck disable=SC1090
	. "$CONF"
}

# 틀 파일의 __이름__ 자리를 채운다: fill <틀> <결과> 이름=값 ...
fill() {
	local src="$1" dst="$2"; shift 2
	local text; text="$(cat "$src")"
	local kv key val
	for kv in "$@"; do
		key="${kv%%=*}"; val="${kv#*=}"
		text="${text//__${key}__/$val}"
	done
	printf '%s\n' "$text" > "$dst"
}

download_verified() {   # download_verified <url> <파일> <체크섬 파일 url> <shasum 알고리즘>
	local url="$1" out="$2" sums_url="$3" algo="$4" name expected actual
	name="$(basename "$out")"
	curl -fsSL --retry 3 -o "$out" "$url" || die "받기 실패: $url"
	curl -fsSL --retry 3 -o "$out.sums" "$sums_url" || die "받기 실패: $sums_url"
	expected="$(awk -v n="$name" '$2 == n || $2 == "*" n { print $1 }' "$out.sums" | head -n 1)"
	[ -n "$expected" ] || die "체크섬 파일에 $name 항목이 없습니다."
	actual="$(shasum -a "$algo" "$out" | awk '{ print $1 }')"
	[ "$expected" = "$actual" ] || die "$name 체크섬이 맞지 않습니다 (예상 $expected, 실제 $actual)"
	say "  $name 확인됨 (SHA-$algo)"
}

write_plist() {   # write_plist <label> <로그 이름> <인수...>
	local label="$1" log="$2"; shift 2
	local tmp; tmp="$(mktemp)"
	{
		cat <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>Label</key><string>$label</string>
	<key>UserName</key><string>$(id -un)</string>
	<key>EnvironmentVariables</key>
	<dict>
		<key>HOME</key><string>$HOME</string>
	</dict>
	<key>ProgramArguments</key>
	<array>
EOF
		local a
		for a in "$@"; do printf '\t\t<string>%s</string>\n' "$a"; done
		cat <<EOF
	</array>
	<key>WorkingDirectory</key><string>$ROOT</string>
	<key>RunAtLoad</key><true/>
	<key>KeepAlive</key><true/>
	<key>ThrottleInterval</key><integer>10</integer>
	<key>StandardOutPath</key><string>$ROOT/logs/$log.log</string>
	<key>StandardErrorPath</key><string>$ROOT/logs/$log.log</string>
</dict>
</plist>
EOF
	} > "$tmp"
	plutil -lint "$tmp" >/dev/null || die "plist 형식 오류 ($label)"
	sudo install -m 644 -o root -g wheel "$tmp" "$DAEMONS/$label.plist"
	rm -f "$tmp"
}

start_daemon() {
	sudo launchctl bootout "system/$1" 2>/dev/null || true
	sudo launchctl bootstrap system "$DAEMONS/$1.plist"
	sudo launchctl enable "system/$1"
}

cmd_install() {
	local domain="${1:-}" email="${2:-}"
	[ -n "$domain" ] || die "도메인을 주세요: ./wbserver.sh install mywow.iptime.org [이메일]"
	printf '%s' "$domain" | grep -Eq '^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$' || die "도메인 형식이 아닙니다: $domain"
	[ -z "$email" ] || printf '%s' "$email" | grep -Eq '^[^ @]+@[^ @]+$' || die "이메일 형식이 아닙니다: $email"
	arch_names

	say "== 1/5 폴더 준비: $ROOT"
	mkdir -p "$ROOT/bin" "$ROOT/data" "$ROOT/www/download" "$ROOT/logs"
	chmod 700 "$ROOT/data"
	[ -f "$ROOT/data/.htpasswd" ] || { : > "$ROOT/data/.htpasswd"; chmod 600 "$ROOT/data/.htpasswd"; }

	say "== 2/5 rest-server $REST_VERSION, Caddy $CADDY_VERSION 받기 (공식 GitHub 릴리스, 체크섬 확인)"
	local work; work="$(mktemp -d)"
	local rest_tgz="rest-server_${REST_VERSION}_${REST_ARCH}.tar.gz"
	local caddy_tgz="caddy_${CADDY_VERSION}_${CADDY_ARCH}.tar.gz"
	download_verified "https://github.com/restic/rest-server/releases/download/v$REST_VERSION/$rest_tgz" "$work/$rest_tgz" \
		"https://github.com/restic/rest-server/releases/download/v$REST_VERSION/SHA256SUMS" 256
	download_verified "https://github.com/caddyserver/caddy/releases/download/v$CADDY_VERSION/$caddy_tgz" "$work/$caddy_tgz" \
		"https://github.com/caddyserver/caddy/releases/download/v$CADDY_VERSION/caddy_${CADDY_VERSION}_checksums.txt" 512
	mkdir -p "$work/rest" "$work/caddy"
	tar -xzf "$work/$rest_tgz" -C "$work/rest"
	tar -xzf "$work/$caddy_tgz" -C "$work/caddy"
	local rest_bin; rest_bin="$(find "$work/rest" -type f -name rest-server | head -n 1)"
	[ -n "$rest_bin" ] || die "압축 안에서 rest-server를 찾지 못했습니다."
	install -m 755 "$rest_bin" "$ROOT/bin/rest-server"
	install -m 755 "$work/caddy/caddy" "$ROOT/bin/caddy"
	xattr -d com.apple.quarantine "$ROOT/bin/rest-server" "$ROOT/bin/caddy" 2>/dev/null || true
	rm -rf "$work"

	say "== 3/5 설정 파일"
	{
		printf 'DOMAIN=%s\n' "$domain"
		printf 'EMAIL=%s\n' "$email"
	} > "$CONF"
	local global="# (인증서 알림 이메일 없음)"
	[ -z "$email" ] || global="email $email"
	fill "$HERE/Caddyfile.template" "$ROOT/Caddyfile" "SITE=$domain" "ROOT=$ROOT" "REST_PORT=$REST_PORT" "GLOBAL=$global"
	"$ROOT/bin/caddy" validate --config "$ROOT/Caddyfile" --adapter caddyfile >/dev/null 2>&1 || {
		"$ROOT/bin/caddy" validate --config "$ROOT/Caddyfile" --adapter caddyfile; die "Caddyfile 확인 실패"; }
	[ -f "$ROOT/www/download/index.html" ] || cat > "$ROOT/www/download/index.html" <<'EOF'
<!DOCTYPE html><meta charset="utf-8"><title>WoW 애드온 백업</title>
<p>아직 올린 exe가 없습니다. 서버에서 <code>./wbserver.sh publish WowBackup.exe</code> 를 실행하세요.</p>
EOF

	say "== 4/5 자동 시작 등록 (launchd, 맥을 켜면 로그인하지 않아도 실행) — 관리자 비밀번호를 물을 수 있습니다"
	write_plist "$LABEL_REST" rest-server "$ROOT/bin/rest-server" --path "$ROOT/data" --listen "127.0.0.1:$REST_PORT" \
		--private-repos --htpasswd-file "$ROOT/data/.htpasswd"
	write_plist "$LABEL_CADDY" caddy "$ROOT/bin/caddy" run --config "$ROOT/Caddyfile" --adapter caddyfile
	start_daemon "$LABEL_REST"
	start_daemon "$LABEL_CADDY"

	# macOS 방화벽이 켜져 있으면 caddy의 외부 접속을 허용
	local fw=/usr/libexec/ApplicationFirewall/socketfilterfw
	if [ -x "$fw" ] && "$fw" --getglobalstate 2>/dev/null | grep -qi enabled; then
		sudo "$fw" --add "$ROOT/bin/caddy" >/dev/null || true
		sudo "$fw" --unblockapp "$ROOT/bin/caddy" >/dev/null || true
		say "  방화벽: caddy 접속 허용"
	fi

	say "== 5/5 잠자기 끄기 (전원 연결 시 잠들지 않음, 화면만 10분 뒤 꺼짐)"
	sudo pmset -c sleep 0 disksleep 0 displaysleep 10

	sleep 2
	say ""
	cmd_status || true
	cat <<EOF

다음 할 일
  1. 공유기에서 포트포워딩: 외부 80, 443 → 이 맥 $(ipconfig getifaddr en0 2>/dev/null || echo '(맥의 내부 IP)') 의 80, 443
     (인증서는 Caddy가 Let's Encrypt에서 자동으로 받는데, 80/443이 밖에서 열려 있어야 합니다)
  2. 도메인 $domain 이 집 공인 IP를 가리키는지 확인 (공유기 DDNS 등)
  3. 앱에서 서버 주소 https://$domain/backup , [서버 계정 줄 복사] → ./wbserver.sh account '<복사한 줄>'
  4. ./wbserver.sh publish ~/Downloads/WowBackup.exe   → 어디서나 https://$domain/download/ 에서 받기
EOF
}

cmd_account() {
	local line="${1:-}"
	load_conf
	printf '%s' "$line" | grep -Eq '^[A-Za-z0-9._-]+:\{SHA\}[A-Za-z0-9+/=]+$' || die "서버 계정 줄 형식이 아닙니다 (사용자:{SHA}...). 작은따옴표로 감싸서 넣어 주세요."
	local user="${line%%:*}" ht="$ROOT/data/.htpasswd" tmp
	tmp="$(mktemp)"
	grep -v "^${user}:" "$ht" > "$tmp" 2>/dev/null || true
	printf '%s\n' "$line" >> "$tmp"
	install -m 600 "$tmp" "$ht"
	rm -f "$tmp"
	sudo launchctl kickstart -k "system/$LABEL_REST"
	say "계정 $user 을(를) 등록했습니다. 앱에서 [연결 확인] → 처음이면 [저장소 만들기]."
}

cmd_publish() {
	local exe="${1:-}"
	load_conf
	[ -f "$exe" ] || die "exe 파일을 찾지 못했습니다: $exe"
	local dst="$ROOT/www/download/WowBackup.exe"
	install -m 644 "$exe" "$dst"
	local sha size ver
	sha="$(shasum -a 256 "$dst" | awk '{ print $1 }')"
	size="$(awk -v b="$(stat -f %z "$dst")" 'BEGIN { printf "%.1f MB", b / 1048576 }')"
	# exe 버전 리소스의 ProductVersion(UTF-16) = AssemblyInformationalVersion
	ver="$(perl -0777 -ne 'if (/P\0r\0o\0d\0u\0c\0t\0V\0e\0r\0s\0i\0o\0n\0(?:\0\0)+((?:[0-9A-Za-z.+-]\0)+)\0\0/) { ($v = $1) =~ tr/\0//d; print $v }' "$dst" 2>/dev/null || true)"
	[ -n "$ver" ] || ver="?"
	fill "$HERE/download.html.template" "$ROOT/www/download/index.html" \
		"HOST=$DOMAIN" "SIZE=$size" "SHA256=$sha" "VERSION=$ver" "DATE=$(date '+%Y-%m-%d %H:%M')"
	say "올렸습니다: https://$DOMAIN/download/  (버전 $ver, $size, SHA-256 $sha)"
}

cmd_status() {
	load_conf
	local label bin pid
	for label in "$LABEL_REST" "$LABEL_CADDY"; do
		[ "$label" = "$LABEL_REST" ] && bin="rest-server" || bin="caddy"
		pid="$(pgrep -f "^$ROOT/bin/$bin " | head -n 1 || true)"
		if [ -n "$pid" ]; then say "실행 중  $label (pid $pid)"; else say "멈춤    $label  (로그: $ROOT/logs/$bin.log)"; fi
	done
	local code
	code="$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:$REST_PORT/" || true)"
	say "rest-server (127.0.0.1:$REST_PORT): HTTP $code  (401이면 정상: 로그인 필요)"
	code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 --resolve "$DOMAIN:443:127.0.0.1" "https://$DOMAIN/download/" || true)"
	say "Caddy https://$DOMAIN/download/ (이 맥 안에서): HTTP $code  (200이면 인증서·페이지 정상, 000이면 인증서 아직/실패 → 로그 확인)"
	say "계정: $(cut -d: -f1 "$ROOT/data/.htpasswd" | tr '\n' ' ')"
	say "저장소 용량: $(du -sh "$ROOT/data" 2>/dev/null | awk '{ print $1 }')  (디스크 남은 공간: $(df -h "$ROOT" | awk 'NR==2 { print $4 }'))"
	say "--- caddy 로그 (마지막 5줄)"; tail -n 5 "$ROOT/logs/caddy.log" 2>/dev/null || true
	say "--- rest-server 로그 (마지막 5줄)"; tail -n 5 "$ROOT/logs/rest-server.log" 2>/dev/null || true
}

cmd_restart() {
	load_conf
	sudo launchctl kickstart -k "system/$LABEL_REST"
	sudo launchctl kickstart -k "system/$LABEL_CADDY"
	say "다시 시작했습니다."
}

cmd_lid() {
	case "${1:-}" in
		on)  sudo pmset -a disablesleep 1; say "뚜껑을 닫아도 잠들지 않습니다. (전원 연결·통풍 확인)";;
		off) sudo pmset -a disablesleep 0; say "뚜껑을 닫으면 다시 잠듭니다.";;
		*) die "사용법: ./wbserver.sh lid-awake on|off";;
	esac
}

cmd_uninstall() {
	local label
	for label in "$LABEL_CADDY" "$LABEL_REST"; do
		sudo launchctl bootout "system/$label" 2>/dev/null || true
		sudo rm -f "$DAEMONS/$label.plist"
	done
	say "자동 시작을 해제했습니다. 백업 데이터와 프로그램은 $ROOT 에 그대로 있습니다 (지우려면 직접 삭제)."
}

case "${1:-}" in
	install)   shift; cmd_install "$@" ;;
	account)   shift; cmd_account "$@" ;;
	publish)   shift; cmd_publish "$@" ;;
	status)    cmd_status ;;
	restart)   cmd_restart ;;
	lid-awake) shift; cmd_lid "$@" ;;
	uninstall) cmd_uninstall ;;
	*) sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit 1 ;;
esac
