# weplay 에이전트 안내

## 무엇을 위한 앱인가

강의·영상을 배속으로 보는 사람을 위한 가벼운 Windows 동영상 플레이어다. 많이 쓰는 키(`C`·`X`·`Z`)로 바로 쓰고, 소리 높낮이가 바뀌지 않고, 창이 즉시 뜨는 것이 핵심이다. 위노트 가족 곁의 작은 도구이고, 0.3.0부터 AI 연결(MCP)이 있다. Claude가 지금 보는 파일·위치·장면을 읽고, 고친 곳을 weplay에 열어 준다.

잘 만든 weplay는 이렇다. 켜자마자 창이 뜨고(재생 엔진은 뒤에서 준비), 고른 배속이 파일이 바뀌어도·다시 켜도 남고, 키보드·마우스·끌어 놓기가 영상 위에서도 늘 weplay로 오고, 바깥으로 요청을 보내지 않는다(AI 연결도 같은 PC 안의 이름 있는 파이프뿐이다). 기능과 키는 README에 있다.

## 지켜야 할 것

- **mpv는 별도 프로그램으로 띄우고 JSON IPC로만 이야기한다.** mpv 빌드는 FFmpeg를 GPL로 묶은 GPL v3라, 링크하면 weplay 소스가 GPL을 따라야 한다. 대신 함께 배포하는 mpv의 대응 소스를 내야 하고, 방법은 `docs/mpv-source.md`에 있다.
- **mpv 판은 고정돼 있다.** `tools/fetch-mpv.ps1`의 판·SHA256, `THIRD-PARTY-NOTICES.txt`의 판 정보, `tools/mpv-source.py`·`tools/mpv-source.lock.json`이 같은 판을 가리켜야 한다. 하나만 바꾸면 배포한 바이너리와 고지·소스 묶음이 어긋난다. 지금 받은 엔진의 판은 `engines\mpv\mpv.exe --version`으로 본다(`6a262d11f`).
- **mpv 창은 꺼 두어(EnableWindow) 입력이 모두 weplay 창으로 오게 한다.** mpv가 입력을 가져가면 영상을 한 번 누른 뒤 배속 키가 먹지 않는다. smoke의 "영상 칸 위의 클릭·끌어 놓기는 weplay 창이 받는다"와 `-Interactive` 모드가 이것을 본다.
- **뜨는 시간을 늘리지 않는다.** 메뉴 항목을 창이 뜬 뒤에 만드는 것처럼, 시작 경로에 일을 더하면 안 된다. smoke가 출력하는 "창 … ms, 첫 장면 … ms"를 바꾸기 전과 견준다.
- **시험은 설치판과 섞이지 않는다.** `WEPLAY_INSTANCE`·`WEPLAY_DATA`로 하나만 실행 이름과 설정 폴더를 나눈다. `-cmd` 명령 통로는 `WEPLAY_INSTANCE`가 있을 때만 열려야 한다(사용자 PC에서 아무 프로그램이나 메뉴 명령을 보내지 못하게).
- **AI 연결(MCP)은 앱과 MCP 프로세스가 나뉜다.** `weplay.exe --mcp`는 창·mpv 없이 표준 입출력(JSON-RPC, 한 줄 한 메시지, **BOM 없는 UTF-8**)으로만 말하고, 일은 떠 있는 앱의 AI 파이프(`Ai.PipeName()`, 지금 사용자만 열 수 있고 시험에서는 `WEPLAY_INSTANCE`로 이름이 달라짐)로 넘긴다. 앱이 꺼져 있으면 MCP가 앱을 켜고 최대 10초 기다린다. 도구는 앱 안에서 사람이 키로 하는 것과 같은 코드(`Open`·`SetSpeed`·`mpv.Request`)로 일한다. 파이프는 창이 뜬 뒤(`OnShown`)에 열어 뜨는 시간을 늘리지 않는다. 연결 메뉴(도움말·오른쪽 클릭의 'AI 연결')는 Claude Code(`claude mcp add-json --scope user`)와 Claude Desktop(`claude_desktop_config.json`)에 넣고 뺀다.
- **시험은 AI 설정 파일을 건드리지 않는다.** smoke의 MCP 부분은 `CLAUDE_CONFIG_DIR`·`WEPLAY_DESKTOP_CONFIG`(`WEPLAY_INSTANCE`가 있을 때만 받음)를 임시 폴더로 줘서 가짜 설정에만 쓴다. 실제 `~/.claude.json`·`claude_desktop_config.json`에는 쓰지 않는다. 시험 모드에서는 연결 결과를 창이 아니라 trace(`ai result …`)에 남기고 클립보드도 건드리지 않는다.
- 윈도우 내장 `csc.exe`(.NET Framework 4.8, **C# 5까지**)로 빌드한다. 따로 설치할 것이 없다는 장점을 지키려는 것이라, 문자열 보간·`?.`·식 본문 멤버 같은 C# 6 이후 문법은 쓸 수 없다.

## 구조에서 헷갈리기 쉬운 것

- 앱 본체는 `src/WePlay.cs`이고, AI 연결(MCP 서버·AI 파이프·도구·연결 메뉴 처리)은 `src/Ai.cs`다(`MainForm`은 `partial`이라 `Ai.cs`가 이어 쓴다). 빌드는 둘 다 넣는다(`빌드.bat`·`tools/release.ps1`). `src/Install.cs`는 앱 안의 설치·지우기(`-uninstall`), `src/Setup.cs`는 설치 파일 쪽이며 `빌드.bat`이 아니라 `tools/release.ps1`만 빌드한다.
- `weplay.exe`는 git이 추적하지 않는다(`.gitignore`). 그래도 저장소 폴더의 `weplay.exe`는 `tools/release.ps1`이 남긴 서명된 출시본일 수 있다(2026-11-10에는 0.2.0, WENIV Corp. 서명 Valid였다). `engines/`(mpv)·`test-media/`·`dist/`도 git 밖이다.

## 확인하는 법

- 빌드: PowerShell에서 `& '.\빌드.bat' nopause` (1~2초). `nopause`가 없으면 끝에 키를 기다린다.
- 실제 실행 시험: `powershell -ExecutionPolicy Bypass -File tools\smoke.ps1` (약 1.5분, 끝의 'AI 연결(MCP)'에서 `--mcp`를 실제로 주고받고 한글 경로·BOM·앱이 꺼진 채 켜지는 것·장면 그림·연결 메뉴를 본다). 창이 뜨고 시험 영상의 삐 소리가 스피커로 나며, 키는 창 메시지로 보내므로 다른 프로그램에 새지 않는다. `모두 통과`가 기준이다. `-Interactive`는 실제 마우스를 움직이므로 사람이 PC에서 손을 뗄 수 있을 때만 쓴다.
- 처음 받은 저장소라 `engines\mpv\mpv.exe`가 없으면 README "빌드" 표의 엔진 받기를 먼저 한다.
- 배속·키·메뉴 동작을 바꾸면 smoke에 확인을 더한다. 메뉴 명령 이름은 `MainForm.RegisterCommands`에 있다.

## 일하는 관례

- `main` 하나에 커밋한다. 판 커밋은 `weplay 0.2.0: <한국어 요약>`에 본문 글머리표로 바뀐 것을 적고, 그 사이 커밋은 영어 요약 한 줄이다. 따로 CHANGELOG가 없어서 판 커밋 본문이 변경 기록 노릇을 한다.
- 판을 올릴 때 `src/WePlay.cs`의 `App.Version`과 assembly 버전 세 줄을 함께 고친다(`tools/release.ps1`이 `App.Version`을 읽는다). 기능이 바뀌면 README 첫 목록도 같이 고친다.
- 화면 글은 쉬운 우리말("배속 칸", "조작 줄", "보던 자리")이고, README는 해라체다.
- 임시 파일은 `%TEMP%` 아래에 둔다(smoke도 `%TEMP%\weplay-smoke-<PID>`를 쓴다). `dist/`·`test-media/`는 무시되는 자리다.

## 사람에게 먼저 물을 일

- push, `tools/release.ps1`(서명까지 한다. 저장소 바깥 인증 파일을 읽는다), wenote-releases에 출시본·`weplay-mpv-source` 올리기.
- 빌드하면 저장소 폴더의 `weplay.exe`가 서명 없는 것으로 바뀐다. git으로 되돌릴 수 없으니 빌드 전에 그 파일을 저장소 밖에 복사해 두었다가 끝나면 되돌리거나, 사람에게 그 파일이 필요한지 묻는다.
- mpv 판 바꾸기, `LICENSE` 문구 바꾸기.

## 알려진 함정

- PowerShell 5.1에서 `cmd /c '빌드.bat'`, Git Bash에서 `cmd //c 빌드.bat`은 한글 파일 이름이 깨져 "인식할 수 없는 명령"으로 끝난다. PowerShell의 `& '.\빌드.bat' nopause`는 된다.
- README는 "창은 약 0.1초에 뜬다"고 하지만, 2026-11-10 노트북(i5-1340P, 다른 작업이 CPU를 쓰는 중)의 smoke에서는 프로세스 시작부터 창까지 0.5~0.7초, 첫 장면까지 1.5~3.2초였다. 시간을 비교할 때는 같은 PC에서 바꾸기 전과 견준다.
