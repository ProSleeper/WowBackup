# restic 공식 릴리스를 받아 해시를 확인한 뒤, 클라이언트에 넣을 형태(gzip)로 준비한다.
# Downloads the official restic release, verifies its SHA256, and prepares the gzip resource for the client.
#
# 결과물 (client\Resources, git에는 올리지 않음):
#   restic.exe.gz   압축한 restic.exe (exe 안에 리소스로 들어감)
#   restic.sha256   압축 풀기 전 restic.exe의 SHA256 (실행 시 검증용)
#   restic.version  restic 버전 문자열

param([string]$Version = '0.20.0')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$res = Join-Path $root 'client\Resources'
$work = Join-Path ([IO.Path]::GetTempPath()) ("wowbackup-restic-" + $Version + "-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $res, $work | Out-Null

[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$base = "https://github.com/restic/restic/releases/download/v$Version"
$zipName = "restic_${Version}_windows_amd64.zip"
$zipPath = Join-Path $work $zipName
$sumsPath = Join-Path $work 'SHA256SUMS'

Write-Host "restic $Version 받는 중..."
Invoke-WebRequest "$base/$zipName" -OutFile $zipPath -UseBasicParsing
Invoke-WebRequest "$base/SHA256SUMS" -OutFile $sumsPath -UseBasicParsing

$line = Get-Content $sumsPath | Where-Object { $_ -match ('\s\*?' + [regex]::Escape($zipName) + '$') } | Select-Object -First 1
if (-not $line) { throw "SHA256SUMS에 $zipName 항목이 없습니다." }
$expected = ($line -split '\s+')[0].ToLowerInvariant()
$actual = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($expected -ne $actual) { throw "SHA256 불일치: 예상 $expected / 실제 $actual" }
Write-Host "zip 해시 확인 완료"

$extract = Join-Path $work 'x'
Expand-Archive $zipPath $extract -Force
$exe = Get-ChildItem $extract -Recurse -Filter 'restic*.exe' | Select-Object -First 1
if (-not $exe) { throw "zip 안에서 restic exe를 찾지 못했습니다." }

$gzPath = Join-Path $res 'restic.exe.gz'
$in = [IO.File]::OpenRead($exe.FullName)
try {
    $out = [IO.File]::Create($gzPath)
    try {
        $gz = New-Object IO.Compression.GZipStream($out, [IO.Compression.CompressionLevel]::Optimal)
        try { $in.CopyTo($gz) } finally { $gz.Dispose() }
    } finally { $out.Dispose() }
} finally { $in.Dispose() }

$exeHash = (Get-FileHash $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $res 'restic.sha256'), $exeHash)
[IO.File]::WriteAllText((Join-Path $res 'restic.version'), $Version)

Remove-Item $work -Recurse -Force
"{0}  {1:N1} MB (원본 {2:N1} MB)" -f $gzPath, ((Get-Item $gzPath).Length / 1MB), ($exe.Length / 1MB)
