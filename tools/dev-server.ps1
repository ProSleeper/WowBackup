# 개발용: 이 윈도우 PC에서 rest-server를 띄운다 (맥 서버 대신). 앱의 서버 주소는 http://localhost:8000
# Development only: runs rest-server on this Windows PC instead of the Mac.
#
# 처음 한 번:
#   1. 앱에서 사용자 이름·비밀번호 입력 → [서버 계정 줄 복사]
#   2. .\tools\dev-server.ps1 -HtpasswdLine '<복사한 줄>'
# 그다음부터: .\tools\dev-server.ps1   (Ctrl+C로 종료)
#
# 데이터는 tools\.dev\data (git 제외). 맥 서버와 같은 옵션(--private-repos)으로 실행한다.

param(
    [string]$HtpasswdLine,
    [int]$Port = 8000,
    [string]$Version = '0.15.0'
)

$ErrorActionPreference = 'Stop'
$dev = Join-Path $PSScriptRoot '.dev'
$bin = Join-Path $dev "rest-server-$Version"
$exe = Join-Path $bin 'rest-server.exe'
$data = Join-Path $dev 'data'
New-Item -ItemType Directory -Force $dev, $data | Out-Null

if (-not (Test-Path $exe)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $base = "https://github.com/restic/rest-server/releases/download/v$Version"
    $zipName = "rest-server_${Version}_windows_amd64.zip"
    $work = Join-Path $dev ("download-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $work | Out-Null
    Write-Host "rest-server $Version 받는 중..."
    Invoke-WebRequest "$base/$zipName" -OutFile (Join-Path $work $zipName) -UseBasicParsing
    Invoke-WebRequest "$base/SHA256SUMS" -OutFile (Join-Path $work 'SHA256SUMS') -UseBasicParsing
    $line = Get-Content (Join-Path $work 'SHA256SUMS') | Where-Object { $_ -match ('\s\*?' + [regex]::Escape($zipName) + '$') } | Select-Object -First 1
    if (-not $line) { throw "SHA256SUMS에 $zipName 항목이 없습니다." }
    $expected = ($line -split '\s+')[0].ToLowerInvariant()
    $actual = (Get-FileHash (Join-Path $work $zipName) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expected -ne $actual) { throw "SHA256 불일치: 예상 $expected / 실제 $actual" }
    Expand-Archive (Join-Path $work $zipName) (Join-Path $work 'x') -Force
    $found = Get-ChildItem (Join-Path $work 'x') -Recurse -Filter 'rest-server.exe' | Select-Object -First 1
    if (-not $found) { throw "zip 안에서 rest-server.exe를 찾지 못했습니다." }
    New-Item -ItemType Directory -Force $bin | Out-Null
    Copy-Item $found.FullName $exe
    Remove-Item $work -Recurse -Force
}

$htpasswd = Join-Path $data '.htpasswd'
if ($HtpasswdLine) {
    if ($HtpasswdLine -notmatch '^[A-Za-z0-9._-]+:\{SHA\}[A-Za-z0-9+/=]+$') { throw "서버 계정 줄 형식이 아닙니다: 사용자:{SHA}..." }
    $user = $HtpasswdLine.Split(':')[0]
    $lines = @()
    if (Test-Path $htpasswd) { $lines = @(Get-Content $htpasswd | Where-Object { $_ -and -not $_.StartsWith("${user}:") }) }
    $lines += $HtpasswdLine
    [IO.File]::WriteAllLines($htpasswd, [string[]]$lines)
    Write-Host ".htpasswd에 $user 계정을 넣었습니다."
}
if (-not (Test-Path $htpasswd)) { throw "계정이 없습니다. 앱의 [서버 계정 줄 복사] 값을 -HtpasswdLine으로 한 번 넘겨 주세요." }

Write-Host "rest-server 실행: http://localhost:$Port  (데이터 $data, Ctrl+C로 종료)"
& $exe --path $data --listen "127.0.0.1:$Port" --private-repos --htpasswd-file $htpasswd
