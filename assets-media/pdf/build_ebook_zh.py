r"""Build high-fidelity Simplified Chinese RadiantPathEbook_zh.pdf.

Reads:
  - Read-only original PDF: StreamingAssets\RadiantPathEbook.pdf
  - Read-only Unity asset: sharedassets2.assets (pid=1070 radiantpathjustlogo)
  - Translated JSON: assets-media\pdf\ebook_zh.json

Outputs:
  - assets-media\pdf\RadiantPathEbook_zh.pdf (5 pages, exact 384x600 pt, embedded Noto Sans SC vector text)
"""
from __future__ import annotations

import base64
import html
import io
import json
import os
import subprocess
import sys
import zlib
from pathlib import Path

from PIL import Image, ImageFilter
import UnityPy

GAME_DIR = Path(os.environ.get("LILYS_WORLD_GAME_DIR", r"E:\SteamLibrary\steamapps\common\lily's world XD"))
PDF_SRC = GAME_DIR / "lily's world XD_Data" / "StreamingAssets" / "RadiantPathEbook.pdf"
ASSETS_S2 = GAME_DIR / "lily's world XD_Data" / "sharedassets2.assets"
HERE = Path(__file__).resolve().parent
EBOOK_ZH_JSON = HERE / "ebook_zh.json"
OUT_PDF = HERE / "RadiantPathEbook_zh.pdf"
TMP_HTML = HERE / "_ebook_zh_build.html"

EDGE_CANDIDATES = [
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
]


def extract_pdf_xobjects() -> dict[str, bytes]:
    """Extract raw image bytes from RadiantPathEbook.pdf without modifying the game file.
    Uses raw PDF object parsing via pypdf if available, else minimal stream parser."""
    try:
        from pypdf import PdfReader
    except ImportError as exc:
        raise ImportError(
            "pypdf is required to build RadiantPathEbook_zh.pdf. Install it with: pip install pypdf"
        ) from exc

    reader = PdfReader(str(PDF_SRC))
    assert len(reader.pages) == 5, f"Expected 5 pages, got {len(reader.pages)}"

    assets: dict[str, bytes] = {}
    # Page 1 /X6 clean lily JPEG (855x1282)
    p1_x6 = reader.pages[0]["/Resources"].get_object()["/XObject"].get_object()["/X6"].get_object()
    assets["cover_lily_jpg"] = p1_x6._data

    # Pages 2, 3, 5 flattened 512x800 FlateDecode RGB bitmaps
    for pno in (2, 3, 5):
        obj = reader.pages[pno - 1]["/Resources"].get_object()["/XObject"].get_object()["/X4"].get_object()
        w, h = int(obj["/Width"]), int(obj["/Height"])
        rgb = obj.get_data()
        img = Image.frombytes("RGB", (w, h), rgb)
        assets[f"p{pno}_img"] = img
    return assets


def extract_lotus_logo() -> Image.Image:
    """Extract lossless transparent radiantpathjustlogo (pid=1070, 664x529 RGBA32) from sharedassets2.assets."""
    env = UnityPy.load(str(ASSETS_S2))
    for obj in env.objects:
        if obj.type.name == "Texture2D" and obj.path_id == 1070:
            return obj.read().image.convert("RGBA")
    raise RuntimeError("Could not find radiantpathjustlogo (pid=1070) in sharedassets2.assets")


def clean_page5_background(img: Image.Image) -> Image.Image:
    """Cleanly remove baked-in English white text & lotus from Page 5 starry dark-teal background
    while preserving the top bright star and the organic teal/mist atmosphere."""
    w, h = img.size  # 512x800
    # Text + lotus occupy y=240..625, x=20..492; outside that band is pure clean starry sky & bottom mist!
    # Interpolate smooth vertical gradient across y=236..628 using row averages from clean boundary bands,
    # then blend softly with heavily blurred background so mist diagonal flow stays 100% seamless.
    base = img.copy()
    px = base.load()
    src_px = img.load()

    # First paint out bright text/purple lotus pixels inside y=240..625 by sampling clean left/right/top/bottom neighbors
    # Better: build a smooth vertical-diagonal surface from y=235 and y=630 + left edge x=0..18 + right edge x=494..511
    y0, y1 = 232, 628
    # Average 5 rows at y0 and y1 for each x
    top_row = []
    bot_row = []
    for x in range(w):
        tr = sum(src_px[x, y][0] for y in range(y0 - 6, y0)) / 6.0
        tg = sum(src_px[x, y][1] for y in range(y0 - 6, y0)) / 6.0
        tb = sum(src_px[x, y][2] for y in range(y0 - 6, y0)) / 6.0
        top_row.append((tr, tg, tb))

        br = sum(src_px[x, y][0] for y in range(y1, y1 + 6)) / 6.0
        bg = sum(src_px[x, y][1] for y in range(y1, y1 + 6)) / 6.0
        bb = sum(src_px[x, y][2] for y in range(y1, y1 + 6)) / 6.0
        bot_row.append((br, bg, bb))

    left_col = []
    right_col = []
    for y in range(h):
        lr = sum(src_px[x, y][0] for x in range(0, 14)) / 14.0
        lg = sum(src_px[x, y][1] for x in range(0, 14)) / 14.0
        lb = sum(src_px[x, y][2] for x in range(0, 14)) / 14.0
        left_col.append((lr, lg, lb))

        rr = sum(src_px[x, y][0] for x in range(w - 14, w)) / 14.0
        rg = sum(src_px[x, y][1] for x in range(w - 14, w)) / 14.0
        rb = sum(src_px[x, y][2] for x in range(w - 14, w)) / 14.0
        right_col.append((rr, rg, rb))

    # Coons patch bilinear-boundary interpolation over the inner patch (x=14..497, y=232..628)
    x0, x1 = 14, w - 14
    tl = top_row[x0]
    tr = top_row[x1]
    bl = bot_row[x0]
    br = bot_row[x1]

    for y in range(y0, y1):
        v = (y - y0) / (y1 - y0)
        for x in range(x0, x1):
            u = (x - x0) / (x1 - x0)
            rgb = []
            for c in range(3):
                val = (
                    (1 - v) * top_row[x][c]
                    + v * bot_row[x][c]
                    + (1 - u) * left_col[y][c]
                    + u * right_col[y][c]
                    - (1 - u) * (1 - v) * tl[c]
                    - u * (1 - v) * tr[c]
                    - (1 - u) * v * bl[c]
                    - u * v * br[c]
                )
                rgb.append(max(0, min(255, int(round(val)))))
            px[x, y] = tuple(rgb)

    # Soft Gaussian feather on the patch boundary only
    blurred = base.filter(ImageFilter.GaussianBlur(radius=6))
    # Composite smooth interior with clean original exterior (preserving top star and crisp bottom/top texture)
    mask = Image.new("L", (w, h), 0)
    mpx = mask.load()
    feather = 22
    for y in range(y0 - feather, y1 + feather):
        if y < 0 or y >= h:
            continue
        fy = 1.0
        if y < y0:
            fy = (y - (y0 - feather)) / feather
        elif y > y1:
            fy = ((y1 + feather) - y) / feather
        for x in range(x0 - feather, x1 + feather):
            if x < 0 or x >= w:
                continue
            fx = 1.0
            if x < x0:
                fx = (x - (x0 - feather)) / feather
            elif x > x1:
                fx = ((x1 + feather) - x) / feather
            mpx[x, y] = int(round(255 * max(0.0, min(1.0, fx * fy))))

    return Image.composite(blurred, img, mask)


def img_to_data_uri(img: Image.Image, fmt: str = "PNG") -> str:
    buf = io.BytesIO()
    img.save(buf, format=fmt)
    mime = "image/png" if fmt.upper() == "PNG" else "image/jpeg"
    return f"data:{mime};base64," + base64.b64encode(buf.getvalue()).decode("ascii")


def bytes_to_data_uri(data: bytes, mime: str) -> str:
    return f"data:{mime};base64," + base64.b64encode(data).decode("ascii")


def build_html(zh_data: dict, pdf_assets: dict, lotus: Image.Image) -> str:
    cover_uri = bytes_to_data_uri(pdf_assets["cover_lily_jpg"], "image/jpeg")
    p2_crop = pdf_assets["p2_img"].crop((0, 526, 512, 800))
    p3_crop = pdf_assets["p3_img"].crop((0, 547, 512, 800))
    p5_clean = clean_page5_background(pdf_assets["p5_img"])

    p2_uri = img_to_data_uri(p2_crop, "PNG")
    p3_uri = img_to_data_uri(p3_crop, "PNG")
    p5_uri = img_to_data_uri(p5_clean, "PNG")
    lotus_uri = img_to_data_uri(lotus, "PNG")

    pages = {p["page_number"]: {b["block_id"]: b for b in p["blocks"]} for p in zh_data["pages"]}

    # Format Page 3 paragraph 2 with exact bold span
    p3_b3 = pages[3]["p3_b3"]
    bold_span = p3_b3["bold_span_zh"]
    p3_b3_html = html.escape(p3_b3["zh"]).replace(
        html.escape(bold_span),
        f"<strong>{html.escape(bold_span)}</strong>",
        1,
    )

    p1_lines = pages[1]["p1_b2"]["zh_lines"]
    p1_kicker = html.escape(pages[1]["p1_b1"]["zh"])

    return f"""<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>光耀之路入门课程</title>
<style>
  @font-face {{
    font-family: "NotoSansSC";
    src: url("file:///C:/Windows/Fonts/NotoSansSC-VF.ttf") format("truetype");
    font-weight: 100 900;
    font-style: normal;
  }}
  @font-face {{
    font-family: "NotoSerifSC";
    src: url("file:///C:/Windows/Fonts/NotoSerifSC-VF.ttf") format("truetype");
    font-weight: 100 900;
    font-style: normal;
  }}
  @font-face {{
    font-family: "SimKaiLocal";
    src: url("file:///C:/Windows/Fonts/simkai.ttf") format("truetype");
    font-weight: 400;
    font-style: normal;
  }}

  @page {{
    size: 384pt 600pt;
    margin: 0;
  }}
  * {{
    box-sizing: border-box;
    margin: 0;
    padding: 0;
  }}
  html, body {{
    width: 384pt;
    background: #fff;
    font-family: "NotoSansSC", "Microsoft YaHei", sans-serif;
    -webkit-print-color-adjust: exact;
    print-color-adjust: exact;
  }}

  .page {{
    width: 384pt;
    height: 600pt;
    position: relative;
    overflow: hidden;
    page-break-after: always;
    break-after: page;
  }}
  .page:last-child {{
    page-break-after: auto;
    break-after: auto;
  }}

  /* Page 1: Cover */
  .p1 {{
    background: #080808;
  }}
  .p1-bg {{
    position: absolute;
    left: -14pt;
    top: -10pt;
    width: 412pt;
    height: 618pt;
    object-fit: cover;
  }}
  .p1-header {{
    position: absolute;
    top: 36pt;
    left: 16pt;
    right: 16pt;
    text-align: center;
    color: #ffffff;
    z-index: 2;
  }}
  .p1-line1 {{
    display: flex;
    align-items: baseline;
    justify-content: center;
    gap: 10pt;
    line-height: 1.15;
  }}
  .p1-kicker {{
    font-family: "SimKaiLocal", "NotoSerifSC", serif;
    font-style: italic;
    font-size: 30pt;
    font-weight: 400;
    letter-spacing: 2pt;
    color: #f6f6f6;
  }}
  .p1-main {{
    font-family: "NotoSansSC", sans-serif;
    font-size: 36pt;
    font-weight: 900;
    letter-spacing: 2pt;
    line-height: 1.18;
    color: #ffffff;
    text-shadow: 0 2pt 8pt rgba(0,0,0,0.45);
  }}
  .p1-lotus {{
    position: absolute;
    left: 10pt;
    bottom: 11pt;
    width: 90pt;
    height: auto;
    z-index: 2;
  }}

  /* Pages 2, 3, 4: Clean White Editorial */
  .white-page {{
    background: #ffffff;
    color: #111111;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
  }}
  .content-pad {{
    padding: 18pt 20pt 10pt 20pt;
  }}
  .lesson-title {{
    text-align: center;
    font-size: 20pt;
    font-weight: 900;
    letter-spacing: 0.6pt;
    margin-bottom: 14pt;
    color: #000000;
  }}
  .p2 .body-p {{
    font-size: 11.4pt;
    line-height: 1.68;
    margin-bottom: 16pt;
    text-align: justify;
  }}
  .p2-photo {{
    width: 384pt;
    height: 205.5pt;
    display: block;
    object-fit: cover;
  }}

  .p3 .content-pad {{
    padding: 15pt 20pt 8pt 20pt;
  }}
  .p3 .lesson-title {{
    font-size: 19pt;
    margin-bottom: 11pt;
  }}
  .p3 .body-p {{
    font-size: 10.3pt;
    line-height: 1.58;
    margin-bottom: 12pt;
    text-align: justify;
  }}
  .p3 .body-p strong {{
    font-weight: 800;
    color: #000000;
  }}
  .p3-photo {{
    width: 384pt;
    height: 189.75pt;
    display: block;
    object-fit: cover;
  }}

  .p4 .content-pad {{
    padding: 20pt 21pt 20pt 21pt;
  }}
  .p4 .lesson-title {{
    font-size: 20pt;
    margin-bottom: 16pt;
  }}
  .p4 .body-p {{
    font-size: 11.0pt;
    line-height: 1.66;
    margin-bottom: 15pt;
    text-align: justify;
  }}

  /* Page 5: Dark Teal Starry Sky */
  .p5 {{
    background: #063544;
    color: #ffffff;
  }}
  .p5-bg {{
    position: absolute;
    inset: 0;
    width: 384pt;
    height: 600pt;
    object-fit: cover;
  }}
  .p5-inner {{
    position: relative;
    z-index: 2;
    padding: 185pt 24pt 0 24pt;
  }}
  .p5 .lesson-title {{
    color: #ffffff;
    font-size: 20pt;
    margin-bottom: 14pt;
  }}
  .p5-list {{
    list-style: none;
    font-size: 10.8pt;
    line-height: 1.62;
    color: #ffffff;
  }}
  .p5-list li {{
    display: flex;
    align-items: flex-start;
    margin-bottom: 7pt;
  }}
  .p5-num {{
    flex: 0 0 16pt;
    font-weight: 500;
  }}
  .p5-txt {{
    flex: 1;
    text-align: left;
  }}
  .p5-code {{
    font-weight: 700;
    letter-spacing: 0.4pt;
  }}
  .p5-lotus-wrap {{
    margin-top: 16pt;
    text-align: center;
  }}
  .p5-lotus {{
    width: 86pt;
    height: auto;
  }}
</style>
</head>
<body>

  <!-- Page 1: Cover -->
  <section class="page p1">
    <img class="p1-bg" src="{cover_uri}" alt="cover" />
    <div class="p1-header">
      <div class="p1-line1">
        <span class="p1-kicker">{p1_kicker}</span>
        <span class="p1-main">{html.escape(p1_lines[0])}</span>
      </div>
      <div class="p1-main">{html.escape(p1_lines[1])}</div>
    </div>
    <img class="p1-lotus" src="{lotus_uri}" alt="logo" />
  </section>

  <!-- Page 2: Lesson 1 -->
  <section class="page white-page p2">
    <div class="content-pad">
      <h1 class="lesson-title">{html.escape(pages[2]["p2_b1"]["zh"])}</h1>
      <p class="body-p">{html.escape(pages[2]["p2_b2"]["zh"])}</p>
      <p class="body-p">{html.escape(pages[2]["p2_b3"]["zh"])}</p>
    </div>
    <img class="p2-photo" src="{p2_uri}" alt="beach meditation" />
  </section>

  <!-- Page 3: Lesson 2 -->
  <section class="page white-page p3">
    <div class="content-pad">
      <h1 class="lesson-title">{html.escape(pages[3]["p3_b1"]["zh"])}</h1>
      <p class="body-p">{html.escape(pages[3]["p3_b2"]["zh"])}</p>
      <p class="body-p">{p3_b3_html}</p>
      <p class="body-p">{html.escape(pages[3]["p3_b4"]["zh"])}</p>
    </div>
    <img class="p3-photo" src="{p3_uri}" alt="shadow exercise" />
  </section>

  <!-- Page 4: Lesson 3 -->
  <section class="page white-page p4">
    <div class="content-pad">
      <h1 class="lesson-title">{html.escape(pages[4]["p4_b1"]["zh"])}</h1>
      <p class="body-p">{html.escape(pages[4]["p4_b2"]["zh"])}</p>
      <p class="body-p">{html.escape(pages[4]["p4_b3"]["zh"])}</p>
      <p class="body-p">{html.escape(pages[4]["p4_b4"]["zh"])}</p>
      <p class="body-p">{html.escape(pages[4]["p4_b5"]["zh"])}</p>
    </div>
  </section>

  <!-- Page 5: Lesson 4 -->
  <section class="page p5">
    <img class="p5-bg" src="{p5_uri}" alt="starry sky" />
    <div class="p5-inner">
      <h1 class="lesson-title">{html.escape(pages[5]["p5_b1"]["zh"])}</h1>
      <ol class="p5-list">
        <li><span class="p5-num">1.</span><span class="p5-txt">{html.escape(pages[5]["p5_b2"]["zh"])}</span></li>
        <li><span class="p5-num">2.</span><span class="p5-txt">{html.escape(pages[5]["p5_b3"]["zh"])}</span></li>
        <li><span class="p5-num">3.</span><span class="p5-txt">{html.escape(pages[5]["p5_b4"]["zh"]).replace("IAMREADY", '<span class="p5-code">IAMREADY</span>')}</span></li>
        <li><span class="p5-num">4.</span><span class="p5-txt">{html.escape(pages[5]["p5_b5"]["zh"])}</span></li>
      </ol>
      <div class="p5-lotus-wrap">
        <img class="p5-lotus" src="{lotus_uri}" alt="logo" />
      </div>
    </div>
  </section>

</body>
</html>
"""


def find_browser() -> str:
    for p in EDGE_CANDIDATES:
        if os.path.exists(p):
            return p
    raise RuntimeError("Neither Microsoft Edge nor Chrome found for headless PDF export.")


def verify_output_pdf() -> None:
    try:
        from pypdf import PdfReader
    except ImportError as exc:
        raise ImportError(
            "pypdf is required to verify RadiantPathEbook_zh.pdf. Install it with: pip install pypdf"
        ) from exc

    reader = PdfReader(str(OUT_PDF))
    assert len(reader.pages) == 5, f"Expected 5 pages in output PDF, got {len(reader.pages)}"
    full_text = []
    for i, page in enumerate(reader.pages, 1):
        w = float(page.mediabox.width)
        h = float(page.mediabox.height)
        assert abs(w - 384.0) < 1.0 and abs(h - 600.0) < 1.0, f"Page {i} wrong size: {w}x{h}"
        t = page.extract_text() or ""
        full_text.append(t)
        print(f"  Page {i}: {w:.1f}x{h:.1f} pt, extracted_chars={len(t)}")
    joined = "\n".join(full_text)
    assert "IAMREADY" in joined, "Missing protected discount code IAMREADY in output PDF!"
    assert "光耀之路" in joined and "塞拉菲娜" in joined and "阴影练习" in joined, "Missing core glossary terms!"
    print(f"PDF verification PASSED: {OUT_PDF} ({OUT_PDF.stat().st_size} bytes)")


def main() -> int:
    zh_data = json.loads(EBOOK_ZH_JSON.read_text(encoding="utf-8"))
    pdf_assets = extract_pdf_xobjects()
    lotus = extract_lotus_logo()
    html_str = build_html(zh_data, pdf_assets, lotus)
    TMP_HTML.write_text(html_str, encoding="utf-8")

    browser = find_browser()
    cmd = [
        browser,
        "--headless=new",
        "--disable-gpu",
        "--no-pdf-header-footer",
        "--allow-file-access-from-files",
        f"--print-to-pdf={OUT_PDF}",
        TMP_HTML.as_uri(),
    ]
    res = subprocess.run(cmd, capture_output=True, text=True, timeout=60)
    if res.returncode != 0 or not OUT_PDF.exists():
        print("Browser stderr:", res.stderr)
        raise RuntimeError(f"Headless PDF generation failed (rc={res.returncode})")

    TMP_HTML.unlink(missing_ok=True)
    verify_output_pdf()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
