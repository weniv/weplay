# weplay 실제 실행 시험: 시험 영상으로 띄워 → 시작 시간 재기 → 키로 배속 바꾸기 → mpv에 직접 물어 확인
#   → 영상 클릭 뒤에도 키가 먹는지 → 끝냈다 다시 켜면 배속이 남는지 → 두 번째 실행이 파일을 넘기는지
# 맨 끝(7)에서는 weplay.exe --mcp(AI 연결)도 실제로 주고받는다. 설치판 weplay·실제 설정과 섞이지 않게 WEPLAY_INSTANCE·WEPLAY_DATA로 나눈다.
# 키는 창에 메시지로 보내서 다른 프로그램에 새지 않는다. -Interactive를 붙이면 실제 마우스로 영상 칸을 클릭하고
# 전체 화면 숨김까지 본다(그동안 마우스·키보드를 건드리지 말 것).
# 실행: powershell -ExecutionPolicy Bypass -File tools\smoke.ps1 [-Interactive]
param([switch]$Interactive)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$exe = Join-Path $root 'weplay.exe'
if (-not (Test-Path $exe)) { throw '먼저 빌드.bat으로 weplay.exe를 만들어 주세요.' }
if (-not (Test-Path (Join-Path $root 'engines\mpv\mpv.exe'))) { throw '먼저 tools\fetch-mpv.ps1로 mpv를 받아 주세요.' }

# 시험 영상 (60초, 1280x720, 삐 소리) — ffmpeg가 있으면 ffmpeg, 없으면 mpv로 만든다
$media = Join-Path $root 'test-media'
$video = Join-Path $media 'test.mp4'
if (-not (Test-Path $video)) {
    New-Item -ItemType Directory -Force $media | Out-Null
    $ff = Get-Command ffmpeg -ErrorAction SilentlyContinue
    if ($ff) {
        & $ff.Source -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=1280x720:rate=30:duration=60' -f lavfi -i 'sine=frequency=440:beep_factor=4:duration=60' -c:v libx264 -preset veryfast -pix_fmt yuv420p -c:a aac -shortest $video
    } else {
        & (Join-Path $root 'engines\mpv\mpv.exe') --no-config 'av://lavfi:testsrc2=size=1280x720:rate=30:duration=60' --audio-file='av://lavfi:sine=frequency=440:beep_factor=4:duration=60' --o=$video --ovc=libx264 --oac=aac
    }
}
$video2 = Join-Path $media 'test2.mp4'
if (-not (Test-Path $video2)) { Copy-Item $video $video2 }

Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SW {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct PT { public int X, Y; }
  [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static uint OwnerAt(int x, int y) { PT p; p.X = x; p.Y = y; uint pid; GetWindowThreadProcessId(WindowFromPoint(p), out pid); return pid; }
  public static void PostChar(IntPtr h, char c) { PostMessage(h, 0x102, (IntPtr)c, (IntPtr)1); }
  public static void PostKey(IntPtr h, byte vk) { PostMessage(h, 0x100, (IntPtr)vk, (IntPtr)1); PostMessage(h, 0x101, (IntPtr)vk, unchecked((IntPtr)(int)0xC0000001)); }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
  // mpv 영상 창이 영상 칸과 같은 자리·크기인지 ("" 이면 맞음, 아니면 어긋난 자리)
  public static string EngineMisfit(IntPtr main) {
    IntPtr m = IntPtr.Zero;
    EnumChildWindows(main, delegate(IntPtr h, IntPtr l) { var s = new System.Text.StringBuilder(32); GetClassName(h, s, 32); if (s.ToString() == "mpv") { m = h; return false; } return true; }, IntPtr.Zero);
    if (m == IntPtr.Zero) return "mpv 창 없음";
    RECT c, p; GetWindowRect(m, out c); GetWindowRect(GetParent(m), out p);
    if (c.L == p.L && c.T == p.T && c.R == p.R && c.B == p.B) return "";
    return (c.L - p.L) + "," + (c.T - p.T) + " " + (c.R - c.L) + "x" + (c.B - c.T) + " / 칸 " + (p.R - p.L) + "x" + (p.B - p.T);
  }
  // Alt를 한 번 눌러야 다른 창을 앞으로 가져올 수 있다. 이미 앞이면 누르지 않는다(누르면 창 메뉴 모드로 들어가 다음 키를 먹는다)
  public static void Front(IntPtr h) { if (GetForegroundWindow() == h) return; keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(h); keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero); }
  public static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
  public static void Click(int x, int y) { SetCursorPos(x, y); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
}
'@
[SW]::SetProcessDPIAware() | Out-Null

$tag = '_smoke' + $PID
$data = Join-Path $env:TEMP "weplay-smoke-$PID"
Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $data | Out-Null
$trace = Join-Path $data 'trace.txt'
$env:WEPLAY_INSTANCE = $tag
$env:WEPLAY_DATA = $data
$env:WEPLAY_TRACE = $trace

$fail = 0
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "  OK   $what" } else { Write-Host "  실패 $what" -ForegroundColor Red; $script:fail++ }
}

function Wait-Trace([string]$word, [int]$ms = 10000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        if (Test-Path $trace) {
            $hit = Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match (" " + [regex]::Escape($word)) } | Select-Object -Last 1
            if ($hit) { return $hit }
        }
        Start-Sleep -Milliseconds 50
    }
    return $null
}

$script:rid = 0
function Connect-Mpv {
    $line = Wait-Trace 'mpv started'
    $name = ($line -split ' ')[-1]
    $c = New-Object IO.Pipes.NamedPipeClientStream('.', $name, [IO.Pipes.PipeDirection]::InOut)
    $c.Connect(5000)
    $script:pipe = $c
    $script:reader = New-Object IO.StreamReader($c, (New-Object Text.UTF8Encoding($false)))
    $script:writer = New-Object IO.StreamWriter($c, (New-Object Text.UTF8Encoding($false)))
    $script:writer.AutoFlush = $true
}
function Get-Mpv([string]$prop) {
    $script:rid++
    $script:writer.Write('{"command":["get_property","' + $prop + '"],"request_id":' + $script:rid + "}`n")
    while ($true) {
        $l = $script:reader.ReadLine()
        if ($l -match ('"request_id":' + $script:rid + '\b')) {
            if ($l -match '"data":("[^"]*"|[^,}]*)') { return $Matches[1].Trim('"') }
            return $null
        }
    }
}
function Close-Mpv { try { $script:pipe.Dispose() } catch { } }

function Start-App([string[]]$argv) {
    Remove-Item $trace -ErrorAction SilentlyContinue
    $p = Start-Process $exe -ArgumentList $argv -PassThru
    if (-not (Wait-Trace 'first frame')) { throw '첫 장면이 10초 안에 나오지 않았어요.' }
    $p.Refresh()
    return $p
}
function Ms([string]$word) { $l = Wait-Trace $word 1; if ($l) { [int](($l -split ' ')[0]) } else { -1 } }

function Press([Diagnostics.Process]$p, [byte[]]$keys) {
    if ($Interactive) { [SW]::Front($p.MainWindowHandle); Start-Sleep -Milliseconds 150 }
    foreach ($k in $keys) {
        if ($Interactive) { [SW]::Key($k) } else { [SW]::PostKey($p.MainWindowHandle, $k) }
        Start-Sleep -Milliseconds 60
    }
    Start-Sleep -Milliseconds 250
}

Write-Host 'weplay 실제 실행 시험'

# 1) 띄우기 + 시간
$p = Start-App @("`"$video`"")
Write-Host ("  시간: 창 {0} ms, mpv 연결 {1} ms, 파일 열림 {2} ms, 첫 장면 {3} ms (프로세스 시작부터)" -f (Ms 'window shown'), (Ms 'mpv ipc connected'), (Ms 'file loaded'), (Ms 'first frame'))
Connect-Mpv
Check ((Get-Mpv 'path') -like '*test.mp4') '영상을 열었다'
Check ((Get-Mpv 'af') -match 'scaletempo2') '소리 높낮이 지키는 scaletempo2가 처음부터 있다'
$misfit = [SW]::EngineMisfit($p.MainWindowHandle)
Check ($misfit -eq '') ("mpv 영상 창이 영상 칸에 꼭 맞는다 {0}" -f $misfit)

# 영상 칸 위에서 클릭·끌어 놓기가 닿는 창이 mpv가 아니라 weplay인지 (mpv 창은 꺼 두어 입력을 받지 않는다)
$wr = New-Object SW+RECT
[SW]::GetWindowRect($p.MainWindowHandle, [ref]$wr) | Out-Null
$owner = [SW]::OwnerAt([int](($wr.L + $wr.R) / 2), [int]($wr.T + ($wr.B - $wr.T) * 0.4))
$mpvIds = @(Get-Process mpv | Where-Object { $_.Path -like "$root*" } | ForEach-Object { $_.Id })
if ($owner -eq $p.Id -or $mpvIds -contains $owner) { Check ($owner -eq $p.Id) '영상 칸 위의 클릭·끌어 놓기는 weplay 창이 받는다' }
else { Write-Host '  건너뜀 영상 칸 위를 다른 창이 덮고 있다' }

# 2) 배속 키 (C=0x43 X=0x58 Z=0x5A ]=0xDD [=0xDB Backspace=0x08)
Press $p ([byte[]](0x43, 0x43, 0x43, 0x43, 0x43))
Check ([double](Get-Mpv 'speed') -eq 1.5) 'C 다섯 번 → 1.5배'
Press $p ([byte[]](0x58))
Check ([double](Get-Mpv 'speed') -eq 1.4) 'X → 1.4배'
Press $p ([byte[]](0x5A))
Check ([double](Get-Mpv 'speed') -eq 1.0) 'Z → 1.0배'
Press $p ([byte[]](0x5A))
Check ([double](Get-Mpv 'speed') -eq 1.4) 'Z 한 번 더 → 직전 1.4배'
Press $p ([byte[]](0xDD, 0xDD, 0xDD, 0xDD, 0xDD, 0xDD))
Check ([double](Get-Mpv 'speed') -eq 2.0) '] 여섯 번 → 2.0배'
$a1 = [double](Get-Mpv 'audio-pts'); Start-Sleep -Milliseconds 1000; $a2 = [double](Get-Mpv 'audio-pts')
Check (($a2 - $a1) -gt 1.6 -and ($a2 - $a1) -lt 2.4) ("2.0배에서 소리가 1초에 약 2초씩 흐른다 ({0:0.00}초)" -f ($a2 - $a1))
Press $p ([byte[]](@(0x43) * 25))
Check ([double](Get-Mpv 'speed') -eq 4.0) '최대 4.0배에서 멈춘다'
Press $p ([byte[]](0x08))
Check ([double](Get-Mpv 'speed') -eq 1.0) 'Backspace → 1.0배'
Press $p ([byte[]](0x08))
Check ([double](Get-Mpv 'speed') -eq 4.0) 'Backspace 한 번 더 → 직전 4.0배'
Press $p ([byte[]](0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB, 0xDB))
Check ([double](Get-Mpv 'speed') -eq 0.25) '최소 0.25배에서 멈춘다'

# 2-2) 숫자 키로 배속 직접 입력: '1' → 배속 칸이 입력 칸으로 바뀐다 → ".85" Enter → 1.85배
function Edit-Hwnd {
    $l = Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match ' speed edit (\d+)$' } | Select-Object -Last 1
    if ($l -match ' speed edit (\d+)$') { return [IntPtr][long]$Matches[1] } else { return [IntPtr]::Zero }
}
function Count-Trace([string]$word) { @(Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match (' ' + [regex]::Escape($word) + '$') }).Count }
Press $p ([byte[]](0x31))
$eh = Edit-Hwnd
Check ($eh -ne [IntPtr]::Zero) '숫자 키 1 → 배속 입력 칸이 열린다'
foreach ($c in '.85'.ToCharArray()) { [SW]::PostChar($eh, $c); Start-Sleep -Milliseconds 40 }
[SW]::PostKey($eh, 0x0D); Start-Sleep -Milliseconds 400
Check ([double](Get-Mpv 'speed') -eq 1.85) '1.85 Enter → 1.85배 (0.05 단위)'
$ends = Count-Trace 'speed edit end'
Check ($ends -ge 1) 'Enter 뒤 입력 칸이 닫힌다'
Press $p ([byte[]](0x39))       # 9 → 범위 밖
$eh = Edit-Hwnd
[SW]::PostKey($eh, 0x0D); Start-Sleep -Milliseconds 400
Check ((Count-Trace 'speed typed bad') -ge 1 -and [double](Get-Mpv 'speed') -eq 1.85) '9 Enter → 받지 않고 1.85배 그대로 (안내 풍선)'
[SW]::PostKey($eh, 0x1B); Start-Sleep -Milliseconds 300
Check ((Count-Trace 'speed edit end') -gt $ends) 'Esc → 입력 칸을 닫는다'
Press $p ([byte[]](0x43))
Check ([double](Get-Mpv 'speed') -eq 1.9) '입력 칸을 닫은 뒤 C가 다시 먹는다 → 1.9배'

# 2-3) 메뉴 명령 (메뉴 항목과 같은 이름을 떠 있는 창에 보낸다)
function Run-Cmd([string]$c) { Start-Process $exe -ArgumentList @('-cmd', $c) -Wait; Start-Sleep -Milliseconds 350 }
Run-Cmd 'speed.type:150%'
Check ([double](Get-Mpv 'speed') -eq 1.5) '배속 직접 입력 150% → 1.5배'
Run-Cmd 'speed.set:2.5'
Check ([double](Get-Mpv 'speed') -eq 2.5) '재생 > 배속 > 2.5배'
Run-Cmd 'audio.mute'
Check ((Get-Mpv 'mute') -eq 'true') '소리 > 소리 끄기'
Run-Cmd 'audio.mute'
Check ((Get-Mpv 'mute') -eq 'false') '소리 > 소리 끄기 한 번 더 → 켬'
Run-Cmd 'sub.toggle'
Check ((Get-Mpv 'sub-visibility') -eq 'false') '자막 숨기기'
Run-Cmd 'sub.toggle'
Run-Cmd 'file.close'
Check ((Get-Mpv 'idle-active') -eq 'true') '파일 > 닫기 → 시작 화면'
Run-Cmd 'recent:0'
Start-Sleep -Milliseconds 800
Check ((Get-Mpv 'path') -like '*test.mp4') '최근 파일 첫째 → test.mp4 다시 열기'
Run-Cmd 'speed.set:0.25'

# 2-5) 입력 칸 ↑↓ 0.05씩, 전체 화면 조작 줄은 처음에는 숨기지 않는다 (마우스가 가만있는 것처럼 해도)
Run-Cmd 'speed.input'
Run-Cmd 'test.edit:text:1.5'
Run-Cmd 'test.edit:up'
Run-Cmd 'test.edit:enter'
Check ([double](Get-Mpv 'speed') -eq 1.55) '입력 칸 1.5 → ↑ → Enter → 1.55배'
Run-Cmd 'view.fullscreen'
Run-Cmd 'test.idle'
Start-Sleep -Milliseconds 400
Run-Cmd 'test.bar-visible'
Check ((Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match ' bar visible ' } | Select-Object -Last 1) -match 'yes$') '전체 화면: 자동 숨기기 꺼짐(처음) → 조작 줄이 그대로'
Run-Cmd 'view.autohide'
Check ($null -ne (Wait-Trace 'bar hidden' 3000)) '보기 > 조작 줄 자동 숨기기 켬 → 숨는다'
Run-Cmd 'view.autohide'
Run-Cmd 'test.idle:off'
Run-Cmd 'view.fullscreen'
Run-Cmd 'speed.set:0.25'

# 2-4) 메뉴 줄: 위 메뉴 다섯 개와 그 안의 항목
Run-Cmd 'test.menu-names'
$mn = Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match ' menu names ' } | Select-Object -Last 1
Check ($mn -match 'menu names 파일\(F\)\|재생\(P\)\|소리·자막\(A\)\|보기\(V\)\|도움말\(H\) items (\d+)' -and [int]$Matches[1] -ge 20) ('메뉴 줄: ' + ($mn -replace '^\d+ menu names ', ''))

Press $p ([byte[]](0x5A))    # 0.25 → 1.0
if ($Interactive) {
    # 3) 영상 칸을 클릭해도 키가 우리 창으로 온다 (mpv 창이 입력을 가져가지 않는다)
    $r = New-Object SW+RECT
    [SW]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
    $before = Get-Mpv 'pause'
    [SW]::Click([int](($r.L + $r.R) / 2), [int]($r.T + ($r.B - $r.T) * 0.4))
    Start-Sleep -Milliseconds 700   # 두 번 클릭 시간보다 길게
    Check ((Get-Mpv 'pause') -ne $before) '영상 칸 클릭 → 재생/멈춤이 바뀐다'
    foreach ($k in 1..3) { [SW]::Key(0x43); Start-Sleep -Milliseconds 80 }
    Start-Sleep -Milliseconds 250
    Check ([double](Get-Mpv 'speed') -eq 1.3) '영상 칸 클릭 뒤에도 C가 먹는다 → 1.3배'
    Press $p ([byte[]](0x20))
    Check ((Get-Mpv 'pause') -eq $before) 'Space → 재생/멈춤'

    # 3-2) 전체 화면에서 마우스가 가만있으면 조작 줄이 숨는다
    Press $p ([byte[]](0x0D))
    [SW]::SetCursorPos([int](($r.L + $r.R) / 2), [int](($r.T + $r.B) / 2)) | Out-Null
    Check ($null -ne (Wait-Trace 'bar hidden' 5000)) 'Enter → 전체 화면, 2.5초 뒤 조작 줄 숨김'
    Press $p ([byte[]](0x1B))
} else {
    $before = Get-Mpv 'pause'
    Press $p ([byte[]](0x20))
    Check ((Get-Mpv 'pause') -ne $before) 'Space → 재생/멈춤'
    Press $p ([byte[]](0x20, 0x43, 0x43, 0x43))
    Check ([double](Get-Mpv 'speed') -eq 1.3) 'C 세 번 → 1.3배'
}

# 4) 두 번째 실행은 파일만 넘기고 끝난다
$sw = [Diagnostics.Stopwatch]::StartNew()
$p2 = Start-Process $exe -ArgumentList @("`"$video2`"") -PassThru
$p2.WaitForExit(10000) | Out-Null
$handoff = $sw.ElapsedMilliseconds
Start-Sleep -Milliseconds 600
Check ((Get-Mpv 'path') -like '*test2.mp4') ("두 번째 실행이 떠 있는 창에 파일을 넘겼다 ({0} ms)" -f $handoff)
Write-Host ("  떠 있는 창에서 열기 → 첫 장면: {0} ms" -f ((Ms 'first frame') - (Ms 'open test2.mp4')))
Check ([double](Get-Mpv 'speed') -eq 1.3) '파일이 바뀌어도 배속 1.3배 그대로'

# 4-2) mpv가 갑자기 끝나면 다시 띄우고 보던 파일을 다시 연다
Close-Mpv
Get-Process mpv | Where-Object { $_.Path -like "$root*" } | Stop-Process -Force
Start-Sleep -Milliseconds 300
if (-not (Wait-Trace 'first frame' 10000)) { }
Start-Sleep -Milliseconds 1500
Connect-Mpv
Check ((Get-Mpv 'path') -like '*test2.mp4') 'mpv가 죽으면 다시 띄워 test2.mp4를 다시 연다'
Check ([double](Get-Mpv 'speed') -eq 1.3) '다시 띄운 뒤에도 1.3배'

# 4-3) 아주 짧은 파일도 다 재생되면 막대가 끝까지 찬다 (0.09초 소리, 0.4초 영상)
$mpvExe = Join-Path $root 'engines\mpv\mpv.exe'
$tiny = Join-Path $data 'tiny.wav'
$clip = Join-Path $data 'clip.mp4'
& $mpvExe --no-config --terminal=no 'av://lavfi:sine=frequency=440:duration=0.09' "--o=$tiny" | Out-Null
& $mpvExe --no-config --terminal=no 'av://lavfi:testsrc2=size=640x360:rate=10:duration=0.4' "--o=$clip" --ovc=libx264 | Out-Null
foreach ($f in @($tiny, $tiny, $clip)) {
    Start-Process $exe -ArgumentList @("`"$f`"") -Wait
    Start-Sleep -Milliseconds 1500
    Run-Cmd 'test.bar-pos'
    $pos = ((Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match ' bar pos ' } | Select-Object -Last 1) -split ' ')[-1]
    Check ($pos -eq '100') ("{0}: 다 재생되면 막대가 끝까지 ({1}%)" -f (Split-Path $f -Leaf), $pos)
}

# 5) 끝내고 다시 켜면 배속이 남는다
Close-Mpv
$mpvPid = (Get-Process mpv | Where-Object { $_.Path -like "$root*" } | Select-Object -First 1).Id
$p.CloseMainWindow() | Out-Null
$p.WaitForExit(5000) | Out-Null
Start-Sleep -Milliseconds 500
Check ($p.HasExited) 'weplay가 끝났다'
Check (-not (Get-Process -Id $mpvPid -ErrorAction SilentlyContinue)) 'mpv도 함께 끝났다'
Check ((Get-Content (Join-Path $data 'settings.ini')) -contains 'Speed=1.3') 'settings.ini에 Speed=1.3'

$p = Start-App @("`"$video`"")
Write-Host ("  두 번째 시작 시간: 창 {0} ms, 첫 장면 {1} ms" -f (Ms 'window shown'), (Ms 'first frame'))
Connect-Mpv
Check ([double](Get-Mpv 'speed') -eq 1.3) '다시 켜도 1.3배'
Close-Mpv
$p.CloseMainWindow() | Out-Null
$p.WaitForExit(5000) | Out-Null

# 6) 파일 없이 켜기 (창만)
$sw = [Diagnostics.Stopwatch]::StartNew()
Remove-Item $trace -ErrorAction SilentlyContinue
$p = Start-Process $exe -PassThru
$shown = Wait-Trace 'window shown'
Write-Host ("  파일 없이 켜기: 창 {0} ms" -f ($shown -split ' ')[0])
Start-Sleep -Milliseconds 800
$p.CloseMainWindow() | Out-Null
$p.WaitForExit(5000) | Out-Null


# 7) AI 연결(MCP): weplay.exe --mcp 를 표준 입출력으로 실제로 주고받는다. 앱은 꺼진 채로 시작해 MCP가 켜게 한다.
#    연결 코드는 가짜 설정 폴더로만 시험한다(CLAUDE_CONFIG_DIR·WEPLAY_DESKTOP_CONFIG). 실제 ~/.claude.json·claude_desktop_config.json은 건드리지 않는다.
Write-Host '  -- AI 연결(MCP) --'
$aiRoot = Join-Path $data 'ai'
$fakeClaude = Join-Path $aiRoot 'claude-config'
$fakeDesktop = Join-Path $aiRoot 'desktop\claude_desktop_config.json'
New-Item -ItemType Directory -Force $fakeClaude, (Split-Path $fakeDesktop) | Out-Null
$env:CLAUDE_CONFIG_DIR = $fakeClaude
$env:WEPLAY_DESKTOP_CONFIG = $fakeDesktop
$korDir = Join-Path $data '한글 폴더'
New-Item -ItemType Directory -Force $korDir | Out-Null
$korVideo = Join-Path $korDir '시험 영상.mp4'
Copy-Item $video $korVideo
Remove-Item $trace -ErrorAction SilentlyContinue
Check (-not (Get-Process weplay -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })) 'MCP 시험 시작 때 앱이 꺼져 있다'

$mpsi = New-Object Diagnostics.ProcessStartInfo($exe, '--mcp')
$mpsi.UseShellExecute = $false
$mpsi.RedirectStandardInput = $true
$mpsi.RedirectStandardOutput = $true
$mcp = [Diagnostics.Process]::Start($mpsi)
$mcpIn = $mcp.StandardInput.BaseStream
$mcpOut = $mcp.StandardOutput.BaseStream
$script:mcpFirstByte = $null
$script:mcpId = 0
function Read-McpLine {
    $ms = New-Object IO.MemoryStream
    while ($true) {
        $b = $mcpOut.ReadByte()
        if ($b -lt 0) { break }
        if ($null -eq $script:mcpFirstByte) { $script:mcpFirstByte = $b }
        if ($b -eq 10) { break }
        $ms.WriteByte([byte]$b)
    }
    return (New-Object Text.UTF8Encoding($false)).GetString($ms.ToArray())
}
function Send-Mcp([string]$json) {
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($json + "`n")
    $mcpIn.Write($bytes, 0, $bytes.Length); $mcpIn.Flush()
}
function Rpc([string]$method, [string]$paramsJson = '{}') {
    $script:mcpId++
    Send-Mcp ('{"jsonrpc":"2.0","id":' + $script:mcpId + ',"method":"' + $method + '","params":' + $paramsJson + '}')
    return (Read-McpLine) | ConvertFrom-Json
}
function Tool([string]$name, [string]$argsJson = '{}') {
    return Rpc 'tools/call' ('{"name":"' + $name + '","arguments":' + $argsJson + '}')
}
function Tool-Status { $r = Tool 'status'; return ($r.result.content[0].text | ConvertFrom-Json) }

$r = Rpc 'initialize' '{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"smoke","version":"1"}}'
Check ($script:mcpFirstByte -eq 0x7B) 'MCP 출력이 BOM 없이 { 로 시작한다'
Check ($r.result.protocolVersion -eq '2025-03-26' -and $r.result.serverInfo.name -eq 'weplay' -and $null -ne $r.result.capabilities.tools) 'initialize: 받은 protocolVersion·serverInfo·tools를 돌려준다'
Send-Mcp '{"jsonrpc":"2.0","method":"notifications/initialized"}'
$r = Rpc 'ping'
Check ($null -ne $r.result) 'ping'
$r = Rpc 'tools/list'
$names = @($r.result.tools | ForEach-Object { $_.name })
Check (($names -join ',') -eq 'status,open,play,pause,seek,set_speed,frame,list_marks') ('tools/list: ' + ($names -join ','))
$r = Rpc 'no/such'
Check ($r.error.code -eq -32601) '모르는 메서드는 -32601'
Check (-not (Get-Process weplay -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.Id -ne $mcp.Id })) '(도구를 부르기 전에는 앱을 켜지 않는다)'

# 앱이 꺼진 채 status → MCP가 앱을 켠다
$sw = [Diagnostics.Stopwatch]::StartNew()
$st = Tool-Status
Write-Host ("  앱이 꺼진 채 첫 도구 호출: {0} ms" -f $sw.ElapsedMilliseconds)
Check ($st.open -eq $false) '앱이 꺼져 있어도 status가 앱을 켜서 답한다 (열린 영상 없음)'
$app = Get-Process weplay -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.Id -ne $mcp.Id } | Select-Object -First 1
Check ($null -ne $app) 'MCP가 weplay 앱을 켰다'

# 한글 경로 열기: 20초 지점에서 멈춘 채
$r = Tool 'open' ('{"path":' + (ConvertTo-Json $korVideo) + ',"at":20,"paused":true,"speed":1.5}')
$o = $r.result.content[0].text | ConvertFrom-Json
Check ($r.result.isError -eq $false -and $o.open -eq $true -and $o.name -eq '시험 영상.mp4') 'open: 한글 경로·이름의 영상을 연다'
Check ([math]::Abs($o.seconds - 20) -lt 0.5 -and $o.paused -eq $true -and $o.speed -eq 1.5 -and $o.time -eq '0:20.0') ("open at/paused/speed 반영: {0} {1}초 paused={2} {3}배" -f $o.time, $o.seconds, $o.paused, $o.speed)
Check ($o.duration -gt 59 -and $o.duration -lt 61) 'status: 전체 길이'

Tool 'seek' '{"seconds":35}' | Out-Null
$st = Tool-Status
Check ([math]::Abs($st.seconds - 35) -lt 0.5) ("seek 35 → {0}" -f $st.time)
Tool 'seek' '{"seconds":-5,"relative":true}' | Out-Null
$st = Tool-Status
Check ([math]::Abs($st.seconds - 30) -lt 0.5) ("seek 상대 -5 → {0}" -f $st.time)

# 장면 그림
$r = Tool 'frame'
$img = $r.result.content | Where-Object { $_.type -eq 'image' } | Select-Object -First 1
$png = if ($img) { [Convert]::FromBase64String($img.data) } else { [byte[]]@() }
$okPng = $png.Length -gt 8 -and $png[0] -eq 0x89 -and $png[1] -eq 0x50 -and $png[2] -eq 0x4E -and $png[3] -eq 0x47
Check ($okPng -and $img.mimeType -eq 'image/png') ("frame: PNG 그림 ({0:0} KB)" -f ($png.Length / 1KB))
if ($okPng) {
    $w = ($png[16] * 16777216) + ($png[17] * 65536) + ($png[18] * 256) + $png[19]
    $h = ($png[20] * 16777216) + ($png[21] * 65536) + ($png[22] * 256) + $png[23]
    Check ([math]::Max($w, $h) -le 1568 -and [math]::Max($w, $h) -gt 1000) ("frame 크기 긴 변 1568 안 ({0}x{1})" -f $w, $h)
}
$ft = $r.result.content[0].text | ConvertFrom-Json
Check ([math]::Abs($ft.seconds - 30) -lt 0.5) ("frame이 돌려준 시각 {0}" -f $ft.time)
$r = Tool 'frame' '{"at":50}'
$img2 = $r.result.content | Where-Object { $_.type -eq 'image' } | Select-Object -First 1
$ft2 = $r.result.content[0].text | ConvertFrom-Json
Check ($null -ne $img2 -and [math]::Abs($ft2.seconds - 50) -lt 0.01) 'frame at=50: 다른 시각의 장면도 받는다'
$st = Tool-Status
Check ([math]::Abs($st.seconds - 30) -lt 0.5) 'frame at이 사람이 보던 자리를 옮기지 않는다'
$r = Tool 'frame' '{"at":999}'
Check ($r.result.isError -eq $true) 'frame: 영상 길이를 넘는 시각은 실패(isError)'
Check (-not (Get-ChildItem $env:TEMP -Directory -Filter 'weplay-ai-*' -ErrorAction SilentlyContinue)) 'frame 임시 파일을 지운다'

# 재생·멈춤·배속
Tool 'play' | Out-Null
$st = Tool-Status
Check ($st.paused -eq $false) 'play → 재생 중'
Start-Sleep -Milliseconds 1200
$st2 = Tool-Status
Check ($st2.seconds -gt $st.seconds + 1.0) ("재생 중 위치가 흐른다 ({0} → {1})" -f $st.time, $st2.time)
Tool 'pause' | Out-Null
$st = Tool-Status
Check ($st.paused -eq $true) 'pause → 멈춤'
$r = Tool 'set_speed' '{"rate":2}'
$st = Tool-Status
Check ($st.speed -eq 2) 'set_speed 2'
$r = Tool 'set_speed' '{"rate":9}'
$st = Tool-Status
Check ($st.speed -eq 4) 'set_speed 9 → 4배로 제한'
$r = Tool 'open' '{"path":"C:\\없는 폴더\\없는 영상.mp4"}'
Check ($r.result.isError -eq $true) 'open: 없는 파일은 실패(isError)'
$r = Tool 'seek' '{}'
Check ($r.result.isError -eq $true) 'seek: seconds가 없으면 실패(isError)'

# 표시한 곳(B): 앱의 표시 명령으로 넣고 list_marks로 읽는다
Tool 'seek' '{"seconds":12.3}' | Out-Null
Run-Cmd 'mark.toggle'
Tool 'seek' '{"seconds":41}' | Out-Null
Run-Cmd 'mark.toggle'
$r = Tool 'list_marks'
$lm = $r.result.content[0].text | ConvertFrom-Json
Check ($lm.count -eq 2 -and [math]::Abs($lm.marks[0].seconds - 12.3) -lt 0.2 -and [math]::Abs($lm.marks[1].seconds - 41) -lt 0.2) ("list_marks: {0}, {1}" -f $lm.marks[0].time, $lm.marks[1].time)
Run-Cmd 'mark.toggle'
$r = Tool 'list_marks'
$lm = $r.result.content[0].text | ConvertFrom-Json
Check ($lm.count -eq 1) '같은 자리에서 B를 한 번 더 누르면 표시가 빠진다'
Run-Cmd 'mark.toggle'
$r = Tool 'list_marks' ('{"path":' + (ConvertTo-Json $korVideo) + '}')
$lm = $r.result.content[0].text | ConvertFrom-Json
Check ($lm.count -eq 2) 'list_marks path: 파일을 지정해도 읽는다 (저장된 표시)'

# 연결 메뉴: 가짜 설정 폴더로만
'{"theme":"dark","mcpServers":{"other":{"command":"x","args":["a"]}}}' | Set-Content -Path $fakeDesktop -Encoding UTF8
Run-Cmd 'ai.desktop'
Check ($null -ne (Wait-Trace 'ai result desktop' 8000)) 'Claude Desktop에 연결 (가짜 설정 파일)'
$dj = Get-Content $fakeDesktop -Raw -Encoding UTF8 | ConvertFrom-Json
Check ($dj.mcpServers.weplay.command -eq $exe -and $dj.mcpServers.weplay.args[0] -eq '--mcp' -and $dj.mcpServers.other.command -eq 'x' -and $dj.theme -eq 'dark') 'Desktop 설정: weplay를 넣고 다른 항목은 그대로'
Check (Test-Path ($fakeDesktop + '.weplay-backup')) 'Desktop 설정: .weplay-backup을 남겼다'
Check (([IO.File]::ReadAllBytes($fakeDesktop))[0] -ne 0xEF) 'Desktop 설정: BOM 없이 쓴다'
Run-Cmd 'ai.code'
Check ($null -ne (Wait-Trace 'ai result code' 70000)) 'Claude Code에 연결 (CLAUDE_CONFIG_DIR 가짜 폴더)'
$codeLine = Get-Content $trace -Encoding UTF8 | Where-Object { $_ -match ' ai result code' } | Select-Object -Last 1
Write-Host ("    " + $codeLine)
$cj = Join-Path $fakeClaude '.claude.json'
$cjText = if (Test-Path $cj) { Get-Content $cj -Raw -Encoding UTF8 } else { '' }
Check ($cjText -match '"weplay"' -and $cjText -match '--mcp') 'Claude Code 가짜 설정(.claude.json)에 weplay가 들어갔다'
Run-Cmd 'ai.disconnect'
Check ($null -ne (Wait-Trace 'ai result disconnect' 70000)) '연결 끊기'
$dj = Get-Content $fakeDesktop -Raw -Encoding UTF8 | ConvertFrom-Json
Check ($null -eq $dj.mcpServers.weplay -and $dj.mcpServers.other.command -eq 'x') 'Desktop 설정에서 weplay만 빠지고 다른 항목은 그대로'
$cjText = if (Test-Path $cj) { Get-Content $cj -Raw -Encoding UTF8 } else { '' }
Check ($cjText -notmatch '"weplay"') 'Claude Code 가짜 설정에서 weplay가 빠졌다'

# 끝내기
$mcpIn.Close()
$mcp.WaitForExit(5000) | Out-Null
Check ($mcp.HasExited) '표준 입력이 닫히면 MCP 프로세스가 끝난다'
$app = Get-Process weplay -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe -and $_.Id -ne $mcp.Id } | Select-Object -First 1
if ($app) { $app.CloseMainWindow() | Out-Null; $app.WaitForExit(5000) | Out-Null }
Remove-Item Env:CLAUDE_CONFIG_DIR, Env:WEPLAY_DESKTOP_CONFIG -ErrorAction SilentlyContinue

Remove-Item Env:WEPLAY_INSTANCE, Env:WEPLAY_DATA, Env:WEPLAY_TRACE
Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
if ($fail) { Write-Host "실패 $fail 건" -ForegroundColor Red; exit 1 }
Write-Host '모두 통과'
