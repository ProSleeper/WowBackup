# 클라이언트를 빌드해서 dist\WowBackup.exe 하나로 만든다.
# Builds the client into a single dist\WowBackup.exe.
#
# 필요: Visual Studio Build Tools 2019 이상 (MSBuild). .NET SDK는 필요 없음.

param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not (Test-Path (Join-Path $root 'client\Resources\restic.exe.gz'))) {
    & (Join-Path $PSScriptRoot 'fetch-restic.ps1')
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw "vswhere.exe가 없습니다. Visual Studio Build Tools를 설치해 주세요." }
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw "MSBuild를 찾지 못했습니다." }

$env:VSLANG = '1033'   # 빌드 로그를 영어로 (콘솔 한글 깨짐 방지)
& $msbuild (Join-Path $root 'client\WowBackup.csproj') -restore -nologo -v:m "-p:Configuration=$Configuration"
if ($LASTEXITCODE -ne 0) { throw "빌드 실패 (exit $LASTEXITCODE)" }

$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$src = Join-Path $root "client\bin\$Configuration\WowBackup.exe"
Copy-Item $src (Join-Path $dist 'WowBackup.exe') -Force
"{0}  {1:N1} MB" -f (Join-Path $dist 'WowBackup.exe'), ((Get-Item $src).Length / 1MB)
