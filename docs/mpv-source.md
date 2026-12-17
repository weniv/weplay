# mpv 대응 소스 (GPL)

weplay 설치판·포터블에는 shinchiro/mpv-winbuild-cmake가 만든 mpv.exe가 들어 있다. 이 빌드는 FFmpeg를
`--enable-gpl --enable-version3`으로 묶어 전체가 GPL v3다. weplay.exe는 mpv.exe를 별도 프로그램으로 실행하고
JSON IPC로만 이야기하므로(링크 안 함) weplay 자체는 GPL이 아니지만, 함께 배포하는 mpv의 **대응 소스**를 내야 한다.
wecut의 `wecut-ffmpeg-source`와 같은 방식으로 wenote-releases에 소스 전용 릴리스 **`weplay-mpv-source`**를 두고,
판마다 `weplay-<버전>-mpv-source.tar.gz`를 올린다.

## 만들기

```
python tools\mpv-source.py            # → dist\weplay-<버전>-mpv-source.tar.gz (약 58MB)
```

`tools\mpv-source.lock.json`에 적힌 커밋대로 받는다(받은 것은 `engines\source-cache`에 보관, git 밖).
`engines\mpv\mpv.exe --version`이 lock의 판과 다르면 멈춘다.

## 묶음에 든 것

| 경로 | 내용 |
| --- | --- |
| `README.txt` | 한국어·영어 안내 (별도 프로그램으로 실행, 문의처) |
| `BUILD.txt` | 받은 파일, 빌드 실행(GitHub Actions run 39344977314), `mpv --version` 출력 |
| `recipe/` | 빌드 방법 shinchiro/mpv-winbuild-cmake `1f8d2e76…` (적용한 패치 포함) |
| `sources/` | 소스 25개: mpv `6a262d11f6`, FFmpeg `38ac3a9237`, libplacebo `285d1cc8af`, 그리고 GPL·LGPL·MPL 라이브러리(x264·x265·rubberband·libdvdnav/read/css·libbluray·libudfread·lame·libsoxr·libzvbi·openal-soft·vapoursynth·uchardet·libiconv·libssh·lzo·davs2·libsrt·freetype·fribidi·avisynth 헤더) |
| `PACKAGES.tsv` | mpv에 들어간 라이브러리 87개 전체: 저장소·가지·커밋·라이선스·소스 포함 여부 |
| `LICENSES/` | GPL v2·v3, LGPL v2.1, MPL 2.0 전문 |

## 커밋을 정한 방법 (판을 바꿀 때)

mpv-winbuild-cmake는 빌드할 때 각 라이브러리를 그 저장소 기본 가지의 최신본으로 받거나 갱신한다(`force-update` = git pull).
그래서 `--resolve`는 x86_64 빌드 기록에서 라이브러리마다 갱신 시각을 읽고, 그 시각(+60초)까지의 마지막 커밋을
GitHub·GitLab(gitlab.com·freedesktop·videolan)·gitiles(googlesource)·codeberg API로 찾는다.
이 방법으로 찾은 mpv·FFmpeg·libplacebo 커밋은 `mpv --version`의 해시와 정확히 같았다(다르면 해시 쪽으로 고정하고 알린다).
libplacebo의 `-dirty`는 빌드가 3rdparty/glad·fast_float를 따로 받은 것으로 바꿔 이은 탓이다.

판을 바꿀 때:
1. `tools\fetch-mpv.ps1`의 판·SHA256을 고치고 받는다.
2. `tools\mpv-source.py`의 `BUILD`(릴리스·자산·run·job·판 문자열)와 `KNOWN` 해시를 새 `mpv --version`에 맞춘다.
3. `python tools\mpv-source.py --resolve` → lock 갱신, `python tools\mpv-source.py` → 묶음.
4. `THIRD-PARTY-NOTICES.txt`의 mpv 판·커밋을 고친다.

## 남은 틈

- 허용 라이선스(MIT·BSD·Apache·zlib·ISC 등) 라이브러리 62개는 소스를 넣지 않고 PACKAGES.tsv에 저장소·커밋만 적었다.
- mpv·FFmpeg·libplacebo 외 커밋은 빌드 기록의 시각으로 정한 값이다. 갱신 직전 몇 초 사이에 올라온 커밋이 있었다면 다를 수 있다.
- 빌드 도구(clang/LLVM mingw 툴체인)는 레시피의 `toolchain/`이 정하는 것을 따른다. 툴체인 소스는 넣지 않았다(시스템 라이브러리 예외).

## 릴리스 본문에 넣을 문장

> 함께 넣은 재생 엔진 mpv(GPL v3)의 소스와 빌드 정보: https://github.com/weniv/wenote-releases/releases/tag/weplay-mpv-source (weplay 앱은 mpv를 별도 프로그램으로 실행할 뿐 함께 빌드하지 않습니다.)
