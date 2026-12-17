# 재생 엔진 mpv를 engines\mpv에 받는다 (shinchiro/mpv-winbuild-cmake의 정해 둔 판, x86-64 기본판).
# 판을 바꾸려면 아래 $tag·$asset·$sha256을 함께 고치고 THIRD-PARTY-NOTICES.txt의 판 정보도 고친다.
# 실행: powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tag = '20261020'
$asset = 'mpv-x86_64-20261020-git-6a262d11f6.7z'
$sha256 = 'cbeda25235a24e9145f6ab3e784052e437e6e5aac306b682afd2bbf0070ddea8'
$url = "https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/$tag/$asset"

$dest = Join-Path $root 'engines\mpv'
$work = Join-Path $env:TEMP "weplay-mpv-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    $archive = Join-Path $work $asset
    Write-Host "받는 중: $url"
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    (New-Object Net.WebClient).DownloadFile($url, $archive)
    $hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $sha256) { throw "SHA256이 달라요: $hash" }

    # Windows 10 1803부터 들어 있는 tar.exe(bsdtar)가 7z를 풀 수 있다
    $out = Join-Path $work 'x'
    New-Item -ItemType Directory -Force $out | Out-Null
    & "$env:WINDIR\System32\tar.exe" -xf $archive -C $out
    if ($LASTEXITCODE -ne 0) { throw '압축을 풀지 못했어요.' }

    Remove-Item -Recurse -Force $dest -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force (Join-Path $dest 'mpv') | Out-Null
    Copy-Item (Join-Path $out 'mpv.exe') $dest
    Copy-Item (Join-Path $out 'mpv\fonts.conf') (Join-Path $dest 'mpv')
    "shinchiro/mpv-winbuild-cmake $tag $asset`nsha256 $sha256" | Set-Content (Join-Path $dest 'VERSION.txt') -Encoding UTF8
    & (Join-Path $dest 'mpv.exe') --no-config --version | Select-Object -First 1
    Write-Host "완료: $dest"
} finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
