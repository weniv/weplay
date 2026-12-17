# weplay

배속이 편한 가벼운 동영상 플레이어 (Windows).

- **배속**: 0.25~4배. 소리 높낮이는 그대로(mpv scaletempo2). 키 `C` 빠르게 · `X` 느리게(0.1배씩) · `Z` 1배와 직전 배속 오가기, `]` `[` `Backspace`도 된다. 아래 줄 가운데 배속 칸 `[−][1.5× ▾][+]`: 숫자를 누르거나 **숫자 키**를 바로 누르면 같은 알약이 입력 칸으로 바뀌어(테두리, ▾ 자리는 ✓ 적용) `1.85` Enter처럼 적는다(0.05 단위, ↑↓·휠은 0.05씩, `1.85x`·`1.85배`·`185%`도 됨, Esc 취소). 입력하는 동안 위에 `0.25 ~ 4 · Enter 적용 · Esc 취소` 풍선이 뜨고, 틀리면 같은 풍선이 빨갛게 바뀐다. ▾는 자주 쓰는 배속(0.5~4배), 칸 위 휠은 0.1배씩, 오른쪽 클릭은 1배. 고른 배속은 파일이 바뀌어도, 껐다 켜도 그대로다.
- **메뉴 줄**: 파일(열기·최근 파일·자막 불러오기·앞/다음 파일·닫기 `Ctrl+W`) · 재생(5초/30초·한 장면·처음부터·배속) · 소리·자막(소리 끄기·크기·소리 트랙·자막 보이기·자막 트랙) · 보기(전체 화면·항상 위·전체 화면에서 조작 줄 자동 숨기기 `H`, 처음에는 꺼짐·창 크기를 영상에 맞추기) · 도움말(단축키 `F1`·정보). 어두운 화면에 맞춘 메뉴이고, 전체 화면에서는 숨는다. 영상 위 오른쪽 클릭에도 같은 항목이 있다.
- **시작 화면**: 파일이 없으면 열기 단추와 최근에 본 파일 5개를 보인다(끌어다 놓으면 테두리로 알린다). 조작 줄 단추 위에 잠시 있으면 설명과 단축키가 풍선으로 뜨고, 위치 막대 위에서는 그 자리 시간이 뜬다. 시간 칸을 누르면 남은 시간으로 바뀐다.
- **빠르게 뜨기**: 창은 약 0.1초에 뜨고, 재생 엔진(mpv)은 창이 뜨는 동안 따로 준비된다. 떠 있는 창에서 다른 파일을 열면 첫 장면까지 수십 ms. 두 번째 실행은 떠 있는 창에 파일만 넘기고 끝난다.
- 그 밖에: 보던 자리에서 이어 보기(`Home` 처음으로), 같은 폴더의 앞·다음 파일(`PgUp` `PgDn`), 자막 자동(같은 이름·비슷한 이름의 srt·smi·ass 등, 끌어 놓아도 됨), 하드웨어 디코딩, 전체 화면(`Enter`·두 번 클릭, 마우스가 멈추면 조작 줄 숨김), 항상 위(`T`). 단축키 전체는 `F1`.
- **표시한 곳**: 보다가 `B`로 지금 자리를 표시해 두면(같은 자리에서 한 번 더 누르면 빠짐) 재생 메뉴 > 표시한 곳에서 골라 갈 수 있고, 표시는 파일마다 `%LOCALAPPDATA%\weplay\marks`에 남는다.
- **AI 연결(MCP)**: 도움말 > AI 연결(오른쪽 클릭에도 있음)에서 Claude Code·Claude Desktop에 연결하면, Claude가 지금 보는 파일·재생 위치·그 장면 그림을 읽고("지금 보는 곳 고쳐 줘"), 고친 곳을 weplay에 그 시각으로 열어 줄 수 있다. 도구: `status`(파일·위치·길이·멈춤·배속·음량) `open`(파일·시각·배속·멈춤) `play` `pause` `seek` `set_speed` `frame`(장면 그림) `list_marks`(B로 표시한 시각들). 같은 PC 안의 이름 있는 파이프만 쓰고(지금 사용자만 열 수 있음) 바깥으로 요청을 보내지 않는다.
- 설정·보던 자리는 `%LOCALAPPDATA%\weplay`에만 둔다. 바깥으로 요청을 보내지 않는다.

## 짜임

AI 연결은 같은 exe를 `weplay.exe --mcp`로 실행하면 창 없이 표준 입출력(MCP)으로만 말하는 서버가 되고, 일은 떠 있는 weplay 앱의 AI 파이프로 넘긴다(앱이 꺼져 있으면 켠다).

화면과 조작은 `weplay.exe`(C# WinForms, 윈도우 내장 csc.exe로 빌드하는 단일 exe)가 맡고, 영상 재생은 [mpv](https://mpv.io)를 **별도 프로그램**(`mpv\mpv.exe`)으로 띄워 맡긴다. mpv는 `--wid`로 우리 창 안에 그리고, 명령은 이름 있는 파이프(JSON IPC)로 주고받는다. mpv(GPL)와 함께 빌드(링크)하지 않는다 — wenote 가족이 ffmpeg를 쓰는 방식과 같다. mpv 창은 꺼 두어(EnableWindow) 키보드·마우스·끌어 놓기가 모두 weplay 창으로 온다. weplay가 어떻게 끝나든 mpv도 함께 끝난다(작업 개체).

## 빌드

| 할 일 | 명령 |
| --- | --- |
| 재생 엔진 받기 (처음 한 번) | `powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1` → `engines\mpv\` (판·SHA256 고정) |
| 빌드 | `빌드.bat` → `weplay.exe` (옆의 `engines\mpv\mpv.exe`를 쓴다) |
| 실제 실행 시험 | `tools\smoke.ps1` (키는 창 메시지로 보낸다. `-Interactive`면 실제 마우스 클릭·전체 화면 숨김까지. 끝에서 `--mcp`와 연결 메뉴를 가짜 설정 폴더로 시험) |
| 출시 | `tools\release.ps1` → 서명한 `dist\weplay-setup-<버전>.exe`, `dist\weplay-<버전>-portable.zip` |
| 아이콘 | `python tools\make-icon.py` → `assets\weplay.ico`·`weplay.png`(원본 `assets\icon.svg`) |

버전은 `src\WePlay.cs`의 `App.Version`과 assembly 버전 세 줄. 서명은 Azure Artifact Signing(WENIV Corp.)이고 인증 값은 저장소 밖 파일에서 읽는다. weplay.exe·mpv.exe·설치 파일 셋 다 서명한다.

시험·시간 재기용 환경 변수: `WEPLAY_DATA`(설정 폴더), `WEPLAY_TRACE`(시작부터 ms 기록 파일), `WEPLAY_INSTANCE`(하나만 실행 이름 나누기), `WEPLAY_MPV_LOG`(mpv 로그). `WEPLAY_INSTANCE`가 있을 때만 `weplay.exe -cmd <이름>`이 떠 있는 창에 메뉴 명령을 보낸다(`file.close`, `audio.mute`, `speed.type:1.85`, `recent:0`, 화면 확인용 `test.menu:1:10` 등, 이름은 `MainForm.RegisterCommands`). 메뉴 항목은 창이 뜬 뒤에 만들어 뜨는 시간을 늘리지 않는다.

## 설치 파일

관리자 권한 없이 `%LOCALAPPDATA%\Programs\weplay`에 설치하고 시작 메뉴·바탕 화면 바로 가기, 설정 > 앱 등록, 동영상 확장자의 '연결 프로그램' 목록(HKCU, 기본 앱은 바꾸지 않음)을 만든다. 지우기는 `weplay.exe -uninstall`.

## 파일

- `src\WePlay.cs` 앱 본체 (mpv 연결·조작 줄·배속·설정)
- `src\Ai.cs` AI 연결 (MCP 서버, AI 파이프, 도구, Claude Code·Desktop 연결)
- `src\Install.cs`, `src\Setup.cs` 설치 파일과 지우기
- `THIRD-PARTY-NOTICES.txt` mpv 판·소스 위치·라이선스 전문 (설치·포터블에 함께 들어감)

© 2026 WENIV Corp.

## 데이터는 어디로 가나

설치판은 영상을 위니브 서버로 보내지 않고, 사용 통계나 오류 보고도 보내지 않습니다. 앱 스스로 인터넷에 접속하지 않습니다.

Claude나 ChatGPT 같은 AI를 연결하면, AI가 읽은 내용은 그 AI 회사로 전달됩니다. 연결하지 않으면 가지 않습니다.

## 라이선스

[MIT](LICENSE)입니다. 개인과 회사 모두 무료로 쓰고, 고치고, 나눠 줄 수 있습니다.

함께 들어간 라이브러리·글꼴·프로그램에는 각자의 라이선스가 적용됩니다: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
`weplay`·`WENIV` 이름과 로고는 MIT에 포함되지 않습니다. 고친 판을 나눠 줄 때는 다른 이름을 써 주세요.
