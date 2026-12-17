# 앱 아이콘 만들기: assets\icon.svg → assets\<이름>.png(256) · assets\<이름>.ico(16~256, 크기마다 따로 그린 PNG)
# 작은 크기도 큰 그림을 줄이지 않고 그 크기로 그려(브라우저 렌더) 흐려지지 않게 한다.
# 실행: python tools\make-icon.py   (playwright·Microsoft Edge 필요)
import io
import pathlib
import struct
import sys
from PIL import Image
from playwright.sync_api import sync_playwright

root = pathlib.Path(__file__).resolve().parent.parent
name = sys.argv[1] if len(sys.argv) > 1 else root.name
svg = (root / "assets" / "icon.svg").read_text(encoding="utf-8")
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

pngs = {}
with sync_playwright() as p:
    browser = p.chromium.launch(channel="msedge")
    page = browser.new_page()
    for size in sizes + [512]:
        page.set_viewport_size({"width": size, "height": size})
        page.set_content(f'<html><body style="margin:0;background:transparent">'
                         f'{svg.replace("<svg ", f"<svg style=\"display:block;width:{size}px;height:{size}px\" ", 1)}</body></html>')
        pngs[size] = page.screenshot(omit_background=True)
    browser.close()

def dib(png_bytes):
    """256보다 작은 크기는 PNG가 아니라 예전 비트맵(32비트 BGRA + AND 마스크)으로 넣는다.
    .NET Framework의 System.Drawing.Icon은 작은 크기의 PNG 항목을 읽지 못하고 예외를 낸다(설치 파일이 켜지자마자 꺼짐)."""
    im = Image.open(io.BytesIO(png_bytes)).convert("RGBA")
    w, h = im.size
    head = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    px = im.tobytes("raw", "BGRA")
    rows = [px[y * w * 4:(y + 1) * w * 4] for y in range(h)][::-1]  # 아래에서 위로
    mask_row = ((w + 31) // 32) * 4
    return head + b"".join(rows) + b"\0" * (mask_row * h)

# ICO: 머리(6) + 항목(16 × n) + 본문들 (256은 PNG, 나머지는 비트맵)
header = struct.pack("<HHH", 0, 1, len(sizes))
entries, body = b"", b""
offset = 6 + 16 * len(sizes)
for size in sizes:
    data = pngs[size] if size >= 256 else dib(pngs[size])
    entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
    body += data
    offset += len(data)
(root / "assets" / f"{name}.ico").write_bytes(header + entries + body)
(root / "assets" / f"{name}.png").write_bytes(pngs[256])
(root / "assets" / f"{name}-512.png").write_bytes(pngs[512])
print(f"assets/{name}.ico ({len(sizes)} sizes), {name}.png, {name}-512.png")
