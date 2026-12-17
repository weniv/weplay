# weplay 출시 파일 만들기: 빌드 → weplay.exe·mpv.exe 서명 → 둘을 품은 설치 파일 빌드 → 설치 파일 서명 → 서명 확인 → 포터블 zip
# 결과: dist\weplay-setup-<버전>.exe, dist\weplay-<버전>-portable.zip
# 서명은 Azure Artifact Signing(WENIV Corp.). 인증 값이 든 파일의 경로를 환경 변수 WENIV_SIGN_FILE로 준다. 이 스크립트 안에서만 읽고 출력하지 않는다.
# mpv.exe는 wenote 가족의 ffmpeg.exe처럼 함께 배포하는 파일이라 같이 서명한다.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$credFile = $env:WENIV_SIGN_FILE
if (-not $credFile) { throw 'WENIV_SIGN_FILE에 서명 인증 파일 경로를 넣어 주세요.' }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$mpvSrc = Join-Path $root 'engines\mpv'
if (-not (Test-Path (Join-Path $mpvSrc 'mpv.exe'))) { throw '먼저 tools\fetch-mpv.ps1로 mpv를 받아 주세요.' }

$m = Select-String -Path (Join-Path $root 'src\WePlay.cs') -Pattern 'public const string Version = "([0-9.]+)"'
$version = $m.Matches[0].Groups[1].Value
Write-Host "weplay $version"

# 서명 도구가 공백·한글 경로를 잘못 다루지 않게 영문 임시 폴더에서 작업한다
$work = Join-Path $env:TEMP 'weplay-release'
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null

function Build-Exe([string]$out, [string[]]$sources, [string[]]$extra) {
    $args = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', "/out:$out",
        "/win32icon:$root\assets\weplay.ico", "/resource:$root\assets\weplay.ico,weplay.ico",
        '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll') + $extra + $sources
    & $csc @args
    if ($LASTEXITCODE -ne 0) { throw "build failed: $out" }
}

function Sign-File([string]$file) {
    $names = 'AZURE_TENANT_ID', 'AZURE_CLIENT_ID', 'AZURE_CLIENT_SECRET'
    foreach ($line in Get-Content $credFile -Encoding UTF8) {
        $f = $line -split "`t"
        if ($f.Count -eq 2 -and $names -contains $f[0].Trim()) {
            [Environment]::SetEnvironmentVariable($f[0].Trim(), $f[1].Trim(), 'Process')
        }
    }
    try {
        foreach ($n in $names) { if (-not [Environment]::GetEnvironmentVariable($n, 'Process')) { throw "missing $n in credential file" } }
        Import-Module TrustedSigning
        Invoke-TrustedSigning -Endpoint 'https://krc.codesigning.azure.net/' -CodeSigningAccountName 'wenivsign' `
            -CertificateProfileName 'weniv-public' -Files $file -FileDigest SHA256 `
            -TimestampRfc3161 'http://timestamp.acs.microsoft.com' -TimestampDigest SHA256 `
            -ExcludeManagedIdentityCredential -ExcludeSharedTokenCacheCredential -ExcludeVisualStudioCredential `
            -ExcludeVisualStudioCodeCredential -ExcludeAzureCliCredential -ExcludeAzurePowerShellCredential `
            -ExcludeAzureDeveloperCliCredential -ExcludeInteractiveBrowserCredential -ExcludeWorkloadIdentityCredential | Out-Null
    } finally {
        foreach ($n in $names) { [Environment]::SetEnvironmentVariable($n, $null, 'Process') }
    }
    $sig = Get-AuthenticodeSignature $file
    if ($sig.Status -ne 'Valid') { throw "signature not valid: $file ($($sig.Status))" }
    Write-Host ("  서명 확인: {0}  ({1})" -f (Split-Path $file -Leaf), $sig.SignerCertificate.Subject)
}

# 1) weplay.exe
$app = Join-Path $work 'weplay.exe'
Build-Exe $app @("$root\src\WePlay.cs", "$root\src\Ai.cs", "$root\src\Install.cs") @()
Sign-File $app

# 2) mpv.exe 서명 → 설치 파일에 넣을 압축본
$mpvDir = Join-Path $work 'mpv'
New-Item -ItemType Directory -Force (Join-Path $mpvDir 'mpv') | Out-Null
$mpv = Join-Path $mpvDir 'mpv.exe'
Copy-Item (Join-Path $mpvSrc 'mpv.exe') $mpv
Copy-Item (Join-Path $mpvSrc 'mpv\fonts.conf') (Join-Path $mpvDir 'mpv')
Sign-File $mpv
$gz = Join-Path $work 'mpv.exe.gz'
$in = [IO.File]::OpenRead($mpv)
$outS = [IO.File]::Create($gz)
$z = New-Object IO.Compression.GZipStream($outS, [IO.Compression.CompressionLevel]::Optimal)
$in.CopyTo($z); $z.Dispose(); $outS.Dispose(); $in.Dispose()
Write-Host ("  mpv 압축: {0:0} MB → {1:0} MB" -f ((Get-Item $mpv).Length / 1MB), ((Get-Item $gz).Length / 1MB))
$notices = Join-Path $root 'THIRD-PARTY-NOTICES.txt'
$license = Join-Path $root 'LICENSE'

# 3) 설치 파일 (서명한 weplay.exe와 mpv를 품는다)
$info = Join-Path $work 'SetupInfo.cs'
@"
using System.Reflection;
[assembly: AssemblyTitle("weplay 설치")]
[assembly: AssemblyDescription("weplay 설치 파일")]
[assembly: AssemblyCompany("WENIV Corp.")]
[assembly: AssemblyProduct("weplay")]
[assembly: AssemblyCopyright("Copyright (c) 2026 WENIV Corp.")]
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
namespace WePlay { public static class SetupInfo { public const string Version = "$version"; } }
"@ | Set-Content -Path $info -Encoding UTF8
$setup = Join-Path $work "weplay-setup-$version.exe"
Build-Exe $setup @("$root\src\Setup.cs", "$root\src\Install.cs", $info) @(
    "/resource:$app,weplay.exe", "/resource:$gz,mpv.exe.gz", "/resource:$mpvDir\mpv\fonts.conf,fonts.conf",
    "/resource:$notices,THIRD-PARTY-NOTICES.txt", "/resource:$license,LICENSE.txt", '/main:WePlay.SetupProgram')
Sign-File $setup

# 4) 포터블 zip (풀어서 weplay.exe를 바로 실행)
$port = Join-Path $work "weplay-$version-portable"
New-Item -ItemType Directory -Force $port | Out-Null
Copy-Item $app $port
Copy-Item -Recurse $mpvDir (Join-Path $port 'mpv')
Copy-Item $notices $port
Copy-Item $license (Join-Path $port 'LICENSE.txt')
$zip = Join-Path $work "weplay-$version-portable.zip"
Compress-Archive -Path "$port\*" -DestinationPath $zip -CompressionLevel Optimal

# 5) 결과 옮기기
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item $setup $dist -Force
Copy-Item $zip $dist -Force
Copy-Item $app (Join-Path $root 'weplay.exe') -Force
Remove-Item -Recurse -Force $work
foreach ($f in @("weplay-setup-$version.exe", "weplay-$version-portable.zip")) {
    $p = Join-Path $dist $f
    Write-Host ("완료: {0}  ({1:0.0} MB)" -f $p, ((Get-Item $p).Length / 1MB))
}
