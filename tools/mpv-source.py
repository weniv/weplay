# weplay에 함께 넣은 mpv(shinchiro/mpv-winbuild-cmake 빌드, GPL v3)의 대응 소스 묶음을 만든다.
#   dist\weplay-<버전>-mpv-source.tar.gz  → wenote-releases의 소스 전용 릴리스 weplay-mpv-source에 올린다
#
# 담는 것: mpv·FFmpeg·libplacebo 소스(빌드에 쓰인 바로 그 커밋), 빌드 방법(mpv-winbuild-cmake의 그 커밋, 패치 포함),
# GPL·LGPL·MPL 라이브러리들의 소스(빌드 시각 기준 커밋), 나머지(허용 라이선스) 라이브러리의 원본 주소·커밋 목록, 안내문.
# weplay.exe는 mpv.exe를 별도 프로그램으로 실행할 뿐 함께 빌드(링크)하지 않는다.
#
#   python tools\mpv-source.py --resolve   # 빌드 기록에서 라이브러리 커밋을 찾아 tools\mpv-source.lock.json에 적는다 (판을 바꿀 때만)
#   python tools\mpv-source.py             # lock 파일대로 받아(engines\source-cache에 보관) 묶음을 만든다
#
# 판을 바꿀 때: tools\fetch-mpv.ps1의 판과 아래 BUILD를 함께 고치고 --resolve를 다시 돌린다.
import datetime as dt
import gzip
import hashlib
import io
import json
import pathlib
import re
import shutil
import subprocess
import sys
import tarfile
import urllib.parse
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
CACHE = ROOT / "engines" / "source-cache"
LOCK = ROOT / "tools" / "mpv-source.lock.json"

# fetch-mpv.ps1이 받는 판 (mpv.exe --version으로 확인한 값)
BUILD = {
    "release": "https://github.com/shinchiro/mpv-winbuild-cmake/releases/tag/20261020",
    "asset": "mpv-x86_64-20261020-git-6a262d11f6.7z",
    "run": 39344977314,          # 이 판을 만든 GitHub Actions 실행
    "job": 118375304391,         # 그중 x86_64 빌드
    "recipe_repo": "shinchiro/mpv-winbuild-cmake",
    "mpv_version": "mpv v0.41.0-1224-g6a262d11f",
    "ffmpeg_version": "FFmpeg N-127734-g38ac3a923",
    "libplacebo_version": "libplacebo v7.377.0 (v7.360.0-176-g285d1cc-dirty)",
}
# mpv.exe --version에 찍힌 짧은 해시: 빌드 시각으로 찾은 커밋과 맞는지 확인한다
KNOWN = {"mpv": "6a262d11f", "ffmpeg": "38ac3a923", "libplacebo": "285d1cc"}

# 소스를 통째로 넣는 라이브러리 (GPL·LGPL·MPL 등 소스 제공 의무가 있거나 그와 같이 다루는 것)
COPYLEFT = {
    "mpv": "GPL-2.0-or-later (이 빌드는 GPL 기능 켬)",
    "ffmpeg": "GPL-3.0-or-later (--enable-gpl --enable-version3)",
    "libplacebo": "LGPL-2.1-or-later",
    "fribidi": "LGPL-2.1-or-later",
    "freetype2": "FTL 또는 GPL-2.0 (둘 중 하나)",
    "rubberband": "GPL-2.0-or-later",
    "x264": "GPL-2.0-or-later",
    "x265": "GPL-2.0-or-later",
    "libbluray": "LGPL-2.1-or-later",
    "libdvdnav": "GPL-2.0-or-later",
    "libdvdread": "GPL-2.0-or-later",
    "libdvdcss": "GPL-2.0-or-later",
    "libudfread": "LGPL-2.1-or-later",
    "lame": "LGPL-2.0-or-later",
    "libsoxr": "LGPL-2.1-or-later",
    "libzvbi": "GPL-2.0-or-later / LGPL-2.0-or-later",
    "openal-soft": "LGPL-2.0-or-later",
    "vapoursynth": "LGPL-2.1-or-later",
    "uchardet": "MPL-1.1 / GPL-2.0-or-later / LGPL-2.1-or-later",
    "libiconv": "LGPL-2.1-or-later",
    "libssh": "LGPL-2.1-or-later",
    "lzo": "GPL-2.0-or-later",
    "davs2": "GPL-2.0-or-later",
    "libsrt": "MPL-2.0",
    "avisynth-headers": "GPL-2.0-or-later (헤더 예외 조항)",
}

UA = {"User-Agent": "weplay-mpv-source"}


def get(url, data=None):
    req = urllib.request.Request(url, headers=UA)
    with urllib.request.urlopen(req, timeout=120) as r:
        return r.read()


def gh_api(path):
    out = subprocess.run(["gh", "api", path], capture_output=True, text=True, encoding="utf-8")
    if out.returncode:
        raise RuntimeError(f"gh api {path}: {out.stderr.strip()}")
    return json.loads(out.stdout)


# ── 빌드 방법(레시피) 읽기 ───────────────────────────────────────────

def recipe_sha():
    return gh_api(f"repos/{BUILD['recipe_repo']}/actions/runs/{BUILD['run']}")["head_sha"]


def recipe_dir(sha):
    tgz = CACHE / f"mpv-winbuild-cmake-{sha}.tar.gz"
    if not tgz.exists():
        tgz.write_bytes(get(f"https://github.com/{BUILD['recipe_repo']}/archive/{sha}.tar.gz"))
    out = CACHE / f"mpv-winbuild-cmake-{sha}"
    if not out.exists():
        with tarfile.open(tgz) as t:
            t.extractall(CACHE, filter="data")
    return tgz, out


def packages(recipe):
    pk = {}
    for f in (recipe / "packages").glob("*.cmake"):
        t = f.read_text(encoding="utf-8")
        for m in re.finditer(r"ExternalProject_Add\((\S+)(.*?)\n\)", t, re.S):
            name, body = m.group(1), m.group(2)
            deps = re.search(r"DEPENDS(.*?)(?:\n\s*[A-Z_]{3,}\s)", body, re.S)
            d = re.findall(r"^\s+([\w\-\$\{\}]+)\s*$", deps.group(1), re.M) if deps else []
            g = re.search(r"GIT_REPOSITORY\s+(\S+)", body)
            tag = re.search(r"GIT_TAG\s+(\S+)", body)
            url = re.search(r"\bURL\s+(\S+)", body)
            sha = re.search(r"URL_HASH\s+(SHA256|SHA1)=(\w+)", body)
            pk[name] = dict(deps=d, git=g and g.group(1), branch=tag and tag.group(1),
                            url=url and url.group(1), url_hash=sha and f"{sha.group(1).lower()}:{sha.group(2).lower()}")
    alias = {"${ffmpeg_x265}": "x265", "${ffmpeg_uavs3d}": "uavs3d", "${ffmpeg_davs2}": "davs2"}
    seen = set()

    def walk(n):
        if n in seen or n not in pk:
            return
        seen.add(n)
        for d in pk[n]["deps"]:
            walk(alias.get(d, d))
    walk("mpv")
    return {n: pk[n] for n in sorted(seen)}


# ── 빌드 시각의 커밋 찾기 ───────────────────────────────────────────

def build_times():
    """x86_64 빌드 기록에서 라이브러리마다 소스를 받거나 갱신(git pull)한 시각"""
    log = CACHE / f"job-{BUILD['job']}.log"
    if not log.exists():
        out = subprocess.run(["gh", "run", "view", str(BUILD["run"]), "-R", BUILD["recipe_repo"], "--log", "--job", str(BUILD["job"])],
                             capture_output=True, text=True, encoding="utf-8", errors="replace")
        log.write_text(out.stdout, encoding="utf-8")
    text = log.read_text(encoding="utf-8")
    times = {}
    for m in re.finditer(r"(\d{4}-\d\d-\d\dT[\d:]+)(?:\.\d+)?Z \[\d+/\d+\] Performing (?:force-update|download) step(?: \(git clone\))? for '([^']+)'", text):
        times[m.group(2)] = dt.datetime.fromisoformat(m.group(1)).replace(tzinfo=dt.timezone.utc)
    return times


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%SZ")


def resolve_commit(git, branch, until):
    """그 저장소의 그 가지에서 until 시각까지의 마지막 커밋"""
    u = urllib.parse.urlparse(git)
    path = u.path.removesuffix(".git").strip("/")
    host = u.netloc
    if host == "github.com":
        b = branch or gh_api(f"repos/{path}")["default_branch"]
        c = gh_api(f"repos/{path}/commits?sha={urllib.parse.quote(b)}&until={iso(until)}&per_page=1")[0]
        return b, c["sha"], c["commit"]["committer"]["date"]
    if host in ("gitlab.com", "gitlab.freedesktop.org", "code.videolan.org"):
        pid = urllib.parse.quote(path, safe="")
        api = f"https://{host}/api/v4/projects/{pid}"
        b = branch or json.loads(get(api))["default_branch"]
        c = json.loads(get(f"{api}/repository/commits?ref_name={urllib.parse.quote(b)}&until={iso(until)}&per_page=1"))[0]
        return b, c["id"], c["committed_date"]
    if host.endswith("googlesource.com"):
        b = branch or "main"
        url = f"https://{host}/{path}/+log/refs/heads/{b}?format=JSON&n=200"
        while True:
            data = json.loads(get(url).decode("utf-8").split("\n", 1)[1])
            for c in data["log"]:
                raw = c["committer"]["time"]
                try:
                    when = dt.datetime.strptime(raw, "%a %b %d %H:%M:%S %Y %z")
                except ValueError:  # 시간대가 없으면 gitiles는 UTC로 준다
                    when = dt.datetime.strptime(raw, "%a %b %d %H:%M:%S %Y").replace(tzinfo=dt.timezone.utc)
                if when <= until:
                    return b, c["commit"], iso(when.astimezone(dt.timezone.utc))
            url = f"https://{host}/{path}/+log/{data['next']}?format=JSON&n=200"
    if host == "codeberg.org":
        b = branch or json.loads(get(f"https://codeberg.org/api/v1/repos/{path}"))["default_branch"]
        cs = json.loads(get(f"https://codeberg.org/api/v1/repos/{path}/commits?sha={b}&until={iso(until)}&limit=1&stat=false"))
        return b, cs[0]["sha"], cs[0]["created"]
    raise RuntimeError(f"모르는 저장소 호스트: {git}")


def resolve():
    sha = recipe_sha()
    _, recipe = recipe_dir(sha)
    times = build_times()
    default_time = min(times.values())
    lock = {"build": BUILD, "recipe": {"repo": BUILD["recipe_repo"], "commit": sha}, "packages": {}}
    for name, p in packages(recipe).items():
        entry = {"license": COPYLEFT.get(name, ""), "source": "full" if name in COPYLEFT else "list"}
        if p["git"]:
            until = times.get(name, default_time) + dt.timedelta(seconds=60)
            branch, commit, when = resolve_commit(p["git"], p["branch"], until)
            entry.update(git=p["git"], branch=branch, commit=commit, committed=when, updated_at=iso(until - dt.timedelta(seconds=60)))
            if name in KNOWN and not commit.startswith(KNOWN[name]):
                print(f"  ! {name}: 빌드 시각으로 찾은 {commit[:10]}가 mpv --version의 {KNOWN[name]}와 달라요 → {KNOWN[name]}로 고정")
                full = resolve_short(p["git"], KNOWN[name])
                entry.update(commit=full, committed="(mpv --version에서)")
        else:
            entry.update(url=p["url"], hash=p["url_hash"])
        lock["packages"][name] = entry
        print(f"{name:18} {entry.get('commit', entry.get('url'))[:60]}")
    LOCK.write_text(json.dumps(lock, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"→ {LOCK}")


def resolve_short(git, short):
    path = urllib.parse.urlparse(git).path.removesuffix(".git").strip("/")
    return gh_api(f"repos/{path}/commits/{short}")["sha"]


# ── 묶음 만들기 ────────────────────────────────────────────────────

def archive_url(git, commit):
    u = urllib.parse.urlparse(git)
    path = u.path.removesuffix(".git").strip("/")
    name = path.split("/")[-1]
    if u.netloc == "github.com":
        return f"https://github.com/{path}/archive/{commit}.tar.gz"
    if u.netloc in ("gitlab.com", "gitlab.freedesktop.org", "code.videolan.org"):
        return f"https://{u.netloc}/{path}/-/archive/{commit}/{name}-{commit}.tar.gz"
    if u.netloc.endswith("googlesource.com"):
        return f"https://{u.netloc}/{path}/+archive/{commit}.tar.gz"
    if u.netloc == "codeberg.org":
        return f"https://codeberg.org/{path}/archive/{commit}.tar.gz"
    raise RuntimeError(git)


def fetch(name, entry):
    if "commit" in entry:
        url = archive_url(entry["git"], entry["commit"])
        file = CACHE / f"{name}-{entry['commit'][:12]}.tar.gz"
    else:
        url = entry["url"]
        file = CACHE / f"{name}-{url.rsplit('/', 1)[-1]}"
    if not file.exists():
        print(f"  받는 중 {name}: {url}")
        data = get(url)
        if entry.get("hash"):
            algo, want = entry["hash"].split(":")
            if hashlib.new(algo, data).hexdigest() != want:
                raise RuntimeError(f"{name} {algo}이 달라요")
        file.write_bytes(data)
    return file, url


def version():
    m = re.search(r'public const string Version = "([0-9.]+)"', (ROOT / "src" / "WePlay.cs").read_text(encoding="utf-8"))
    return m.group(1)


README = """weplay {ver} — mpv 대응 소스 (Corresponding source for the bundled mpv)
================================================================

[한국어]
weplay 설치 파일·포터블에는 동영상 재생 엔진 mpv(mpv.exe)가 함께 들어 있습니다.
이 mpv는 shinchiro/mpv-winbuild-cmake가 만든 Windows 빌드이고 GPL v3 조건으로 배포됩니다
(FFmpeg가 --enable-gpl --enable-version3으로 빌드되어 함께 묶임).
weplay.exe는 mpv.exe를 별도 프로그램으로 실행하고 이름 있는 파이프(JSON IPC)로 명령만 주고받을 뿐,
mpv와 함께 빌드(링크)하지 않습니다.

이 묶음에 든 것:
  BUILD.txt                 판 정보: 받은 파일, mpv --version 출력, 빌드 실행 주소
  recipe/                   빌드 방법 — mpv-winbuild-cmake {recipe} (적용한 패치 포함)
  sources/                  소스 (빌드에 쓰인 커밋)
    mpv, FFmpeg, libplacebo — mpv --version에 찍힌 커밋 그대로
    그 밖의 GPL·LGPL·MPL 라이브러리 — 빌드 기록의 소스 갱신 시각 기준 커밋
  PACKAGES.tsv              mpv에 들어간 라이브러리 {count}개 전체: 원본 저장소·가지·커밋·라이선스·소스 포함 여부
  LICENSES/                 GPL v2·v3, LGPL v2.1, MPL 2.0 전문

빌드 방법(recipe)의 각 라이브러리는 빌드할 때 그 저장소의 기본 가지 최신본을 받습니다(git pull).
그래서 mpv·FFmpeg·libplacebo 외 라이브러리의 커밋은 빌드 기록(GitHub Actions)에 찍힌 갱신 시각에
그 가지의 마지막 커밋으로 정했습니다. 허용 라이선스(MIT·BSD·Apache 등) 라이브러리는 PACKAGES.tsv에
원본 주소와 커밋만 적었습니다. (mpv·FFmpeg·libplacebo의 커밋은 이 방법으로 찾은 값과 mpv --version 값이 같았습니다.)
libplacebo 판의 "-dirty"는 빌드 방법이 3rdparty/glad·3rdparty/fast_float 폴더를 따로 받은 glad·fast_float(MIT)로
바꿔 이어 붙였기 때문이며 소스 자체를 고친 것이 아닙니다(recipe/packages/libplacebo.cmake).

소스나 빌드에 대한 문의: https://github.com/weniv/wenote-releases/issues

[English]
weplay ships mpv (mpv.exe), a Windows build made by shinchiro/mpv-winbuild-cmake and distributed
under GPL v3 (its FFmpeg is configured with --enable-gpl --enable-version3). weplay.exe runs mpv.exe
as a separate program and talks to it over a named pipe (JSON IPC); it is not linked with mpv.

This archive contains the build recipe at the exact commit used ({recipe}), the sources of mpv,
FFmpeg and libplacebo at the commits printed by `mpv --version`, the sources of the other
GPL/LGPL/MPL libraries at the commits that were current when the build updated them (taken from the
GitHub Actions log; for mpv/FFmpeg/libplacebo this method yields exactly the commits in `mpv --version`), a list of all {count} bundled libraries with repository/branch/commit/license
(PACKAGES.tsv), and the license texts. Questions: https://github.com/weniv/wenote-releases/issues
"""


def license_texts():
    out = {}
    spdx = "https://raw.githubusercontent.com/spdx/license-list-data/v3.27.0/text"
    for name, url in {"GPL-2.0.txt": f"{spdx}/GPL-2.0-only.txt", "GPL-3.0.txt": f"{spdx}/GPL-3.0-only.txt",
                      "LGPL-2.1.txt": f"{spdx}/LGPL-2.1-only.txt", "MPL-2.0.txt": f"{spdx}/MPL-2.0.txt"}.items():
        f = CACHE / name
        if not f.exists():
            f.write_bytes(get(url))
        out[name] = f
    return out


def add_bytes(tar, arcname, data):
    info = tarfile.TarInfo(arcname)
    info.size = len(data)
    info.mtime = 1792454400  # 2026-10-20 고정 (같은 내용이면 같은 묶음)
    info.mode = 0o644
    tar.addfile(info, io.BytesIO(data))


def bundle():
    lock = json.loads(LOCK.read_text(encoding="utf-8"))
    ver = version()
    name = f"weplay-{ver}-mpv-source"
    dist = ROOT / "dist"
    dist.mkdir(exist_ok=True)
    out = dist / f"{name}.tar.gz"
    recipe_tgz, _ = recipe_dir(lock["recipe"]["commit"])
    pk = lock["packages"]
    exe = ROOT / "engines" / "mpv" / "mpv.exe"
    version_text = subprocess.run([str(exe), "--no-config", "--version"], capture_output=True, text=True, encoding="utf-8").stdout if exe.exists() else ""
    if version_text and BUILD["mpv_version"] not in version_text:
        raise RuntimeError("engines\\mpv\\mpv.exe가 이 묶음의 판과 달라요 (fetch-mpv.ps1과 BUILD를 맞추세요)")

    rows = ["name\tlicense\tsource_in_archive\trepository_or_url\tbranch\tcommit\tcommitted\tbuild_updated_at"]
    files = []
    for n, e in pk.items():
        included = e["source"] == "full"
        rows.append("\t".join([n, e.get("license") or "(permissive — see upstream)", "yes" if included else "no",
                               e.get("git") or e.get("url") or "", e.get("branch") or "", e.get("commit") or (e.get("hash") or ""),
                               e.get("committed") or "", e.get("updated_at") or ""]))
        if included:
            files.append((n, *fetch(n, e)))

    build_txt = "\n".join([
        f"weplay {ver}에 들어 있는 mpv / mpv bundled with weplay {ver}",
        f"release: {BUILD['release']}",
        f"asset:   {BUILD['asset']}  (sha256 in tools/fetch-mpv.ps1)",
        f"build:   https://github.com/{BUILD['recipe_repo']}/actions/runs/{BUILD['run']} (job {BUILD['job']}, x86_64)",
        f"recipe:  https://github.com/{BUILD['recipe_repo']}/tree/{lock['recipe']['commit']}",
        "", "mpv.exe --no-config --version:", version_text.strip(), ""])

    with gzip.GzipFile(out, "wb", mtime=1792454400) as gz, tarfile.open(fileobj=gz, mode="w") as tar:
        add_bytes(tar, f"{name}/README.txt", README.format(ver=ver, recipe=lock["recipe"]["commit"][:12], count=len(pk)).encode("utf-8"))
        add_bytes(tar, f"{name}/BUILD.txt", build_txt.encode("utf-8"))
        add_bytes(tar, f"{name}/PACKAGES.tsv", ("\n".join(rows) + "\n").encode("utf-8"))
        tar.add(recipe_tgz, f"{name}/recipe/mpv-winbuild-cmake-{lock['recipe']['commit']}.tar.gz")
        for n, f, url in files:
            tar.add(f, f"{name}/sources/{f.name}")
        for lname, f in license_texts().items():
            tar.add(f, f"{name}/LICENSES/{lname}")
    size = out.stat().st_size
    print(f"완료: {out}  ({size / 1024 / 1024:.1f} MB, 소스 {len(files)}개 + 목록 {len(pk)}개)")
    return out


if __name__ == "__main__":
    CACHE.mkdir(parents=True, exist_ok=True)
    if "--resolve" in sys.argv:
        resolve()
    else:
        bundle()
