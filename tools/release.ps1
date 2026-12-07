# 배포용 빌드: 버전 확인 → 빌드 → dist\WowBackup.exe + dist\WowBackup.exe.sha256.
# -Tag를 주면 git 태그 v<버전>을 만들어 origin에 올린다 (커밋되지 않은 변경이 있으면 거부).
# Release build: checks the version, builds, writes the exe and its SHA-256; -Tag creates and pushes git tag v<version>.
#
# 버전은 client\Properties\AssemblyInfo.cs의 AssemblyInformationalVersion 한 곳에서만 바꾼다.
# 다음: dist\WowBackup.exe를 맥으로 옮겨 `./wbserver.sh publish WowBackup.exe` (server\README.md).

param([switch]$Tag)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$info = Get-Content (Join-Path $root 'client\Properties\AssemblyInfo.cs') -Raw -Encoding UTF8
$m = [regex]::Match($info, 'AssemblyInformationalVersion\("([0-9]+\.[0-9]+\.[0-9]+)"\)')
if (-not $m.Success) { throw 'AssemblyInfo.cs에서 AssemblyInformationalVersion("x.y.z")를 찾지 못했습니다.' }
$version = $m.Groups[1].Value
foreach ($attr in 'AssemblyVersion', 'AssemblyFileVersion') {
    if ($info -notmatch ($attr + '\("' + [regex]::Escape($version) + '\.0"\)')) { throw "$attr 이(가) $version.0 과 다릅니다. AssemblyInfo.cs의 세 버전을 맞춰 주세요." }
}

if ($Tag) {
    Push-Location $root
    try {
        if (git status --porcelain) { throw "커밋되지 않은 변경이 있습니다. 커밋한 뒤 -Tag로 다시 실행하세요." }
        if (git tag --list "v$version") { throw "태그 v$version 이(가) 이미 있습니다. AssemblyInfo.cs에서 버전을 올려 주세요." }
    } finally { Pop-Location }
}

Write-Host "버전 $version 빌드"
& (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release

$exe = Join-Path $root 'dist\WowBackup.exe'
$built = (Get-Item $exe).VersionInfo.ProductVersion
if ($built -ne $version) { throw "빌드된 exe의 버전($built)이 $version 과 다릅니다." }
$sha = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$exe.sha256", "$sha  WowBackup.exe`n", (New-Object Text.UTF8Encoding $false))

if ($Tag) {
    Push-Location $root
    # git은 진행 메시지를 stderr로 내는데, Windows PowerShell 5.1은 Stop일 때 그걸 오류로 끊는다 → 종료 코드로만 판단
    $ErrorActionPreference = 'Continue'
    try {
        git tag -a "v$version" -m "WowBackup $version" 2>&1 | ForEach-Object { "$_" }
        if ($LASTEXITCODE -ne 0) { throw "git tag 실패" }
        git push origin "v$version" 2>&1 | ForEach-Object { "$_" }
        if ($LASTEXITCODE -ne 0) { throw "git push (태그) 실패" }
    } finally { Pop-Location; $ErrorActionPreference = 'Stop' }
}

""
"dist\WowBackup.exe  버전 $version  {0:N1} MB" -f ((Get-Item $exe).Length / 1MB)
"SHA-256  $sha"
""
"다음: 이 exe를 맥으로 옮겨서  ./wbserver.sh publish ~/Downloads/WowBackup.exe"
