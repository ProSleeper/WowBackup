# 개발·시험용: 맥 서버와 같은 Caddy 설정(server\Caddyfile.template)을 이 윈도우 PC에서 띄운다.
# rest-server(tools\dev-server.ps1, 8000)를 먼저 띄운 뒤 실행하면 앱의 서버 주소를 http://localhost:8443/backup 으로 시험할 수 있다.
# http://localhost:8443/download/ 에는 dist\WowBackup.exe 받는 페이지가 나온다. (HTTPS·인증서는 맥에서 Caddy가 자동 처리, 여기선 http)
# Development only: runs the Mac server's Caddy config locally, in front of tools\dev-server.ps1.

param(
    [int]$Port = 8443,
    [int]$RestPort = 8000,
    [string]$Version = '2.11.9'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dev = Join-Path $PSScriptRoot '.dev'
$bin = Join-Path $dev "caddy-$Version"
$exe = Join-Path $bin 'caddy.exe'
$root = Join-Path $dev 'proxy'
New-Item -ItemType Directory -Force $dev, (Join-Path $root 'www\download'), (Join-Path $root 'logs') | Out-Null

if (-not (Test-Path $exe)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $base = "https://github.com/caddyserver/caddy/releases/download/v$Version"
    $zipName = "caddy_${Version}_windows_amd64.zip"
    $work = Join-Path $dev ("download-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $work | Out-Null
    Write-Host "Caddy $Version 받는 중..."
    Invoke-WebRequest "$base/$zipName" -OutFile (Join-Path $work $zipName) -UseBasicParsing
    Invoke-WebRequest "$base/caddy_${Version}_checksums.txt" -OutFile (Join-Path $work 'sums.txt') -UseBasicParsing
    $line = Get-Content (Join-Path $work 'sums.txt') | Where-Object { $_ -match ('\s\*?' + [regex]::Escape($zipName) + '$') } | Select-Object -First 1
    if (-not $line) { throw "체크섬 파일에 $zipName 항목이 없습니다." }
    $expected = ($line -split '\s+')[0].ToLowerInvariant()
    $actual = (Get-FileHash (Join-Path $work $zipName) -Algorithm SHA512).Hash.ToLowerInvariant()
    if ($expected -ne $actual) { throw "SHA512 불일치: 예상 $expected / 실제 $actual" }
    Expand-Archive (Join-Path $work $zipName) (Join-Path $work 'x') -Force
    New-Item -ItemType Directory -Force $bin | Out-Null
    Copy-Item (Join-Path $work 'x\caddy.exe') $exe
    Remove-Item $work -Recurse -Force
}

function Fill-Template([string]$src, [string]$dst, [hashtable]$values) {
    $text = [IO.File]::ReadAllText($src)
    foreach ($k in $values.Keys) { $text = $text.Replace("__${k}__", [string]$values[$k]) }
    [IO.File]::WriteAllText($dst, $text, (New-Object Text.UTF8Encoding $false))
}

$rootFwd = $root.Replace('\', '/')
$caddyfile = Join-Path $root 'Caddyfile'
Fill-Template (Join-Path $repo 'server\Caddyfile.template') $caddyfile @{
    SITE = "http://localhost:$Port"; ROOT = $rootFwd; REST_PORT = $RestPort; GLOBAL = '# (개발용: 이메일 없음)'
}

# 다운로드 페이지: dist\WowBackup.exe가 있으면 올린다 (맥의 ./wbserver.sh publish 와 같은 내용)
$dist = Join-Path $repo 'dist\WowBackup.exe'
if (Test-Path $dist) {
    $dst = Join-Path $root 'www\download\WowBackup.exe'
    Copy-Item $dist $dst -Force
    Fill-Template (Join-Path $repo 'server\download.html.template') (Join-Path $root 'www\download\index.html') @{
        HOST = "localhost:$Port"; SIZE = ('{0:0.0} MB' -f ((Get-Item $dst).Length / 1MB)); VERSION = (Get-Item $dst).VersionInfo.ProductVersion
        SHA256 = (Get-FileHash $dst -Algorithm SHA256).Hash.ToLowerInvariant(); DATE = (Get-Date -Format 'yyyy-MM-dd HH:mm')
    }
}

& $exe validate --config $caddyfile --adapter caddyfile
if ($LASTEXITCODE -ne 0) { throw "Caddyfile 확인 실패" }
Write-Host "Caddy 실행: http://localhost:$Port/backup → rest-server 127.0.0.1:$RestPort, http://localhost:$Port/download/  (Ctrl+C로 종료)"
& $exe run --config $caddyfile --adapter caddyfile
