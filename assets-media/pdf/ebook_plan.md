# 《RadiantPathEbook.pdf》分析与高还原度中文重制方案

## 1. 原 PDF 技术体检结果

| 项目 | 实测结果 |
|---|---|
| 源文件路径 | `E:\SteamLibrary\steamapps\common\lily's world XD\lily's world XD_Data\StreamingAssets\RadiantPathEbook.pdf` |
| 文件体积 | `2,523,940 bytes`（约 2.52 MB / 2.41 MiB） |
| PDF 版本 / 元数据 | `%PDF-1.4`；Creator/Producer：`Canva`；Author：`Emily Zheng`；Title：`Gray Minimal Business Ebook Cover`；创建日期：`2025-01-01` |
| 总页数 / 目录大纲 | **5 页**；无 PDF Outline/书签（`[]`）；无页眉页脚与页码 |
| 页面物理尺寸 | `384.0 × 600.0 pt`（MediaBox `[0, 7.92, 384, 607.92]`，约 `5.333 × 8.333 in`，纵横比 `16:25`，对应 Canva `1600 × 2500 px` 画布） |
| 文本层 / 字体对象 | **不可直接提取文本**（`0 chars`）、**0 个内嵌字体**、`/StructTreeRoot` 无 `Alt`/`ActualText`；可见的 5 页均已被 Canva 导出时栅格化为 `512 × 800 px` RGB 位图（`/FlateDecode`，无 Alpha） |
| 原书内容统计 | 共 5 页、19 个文本块（含封面 2 块 + 4 节课程标题 + 10 段正文 + 4 条编号列表），经脚本核验总计 **729 词 / 4,191 字符**（详见 [ebook_source.json](./ebook_source.json)） |

### 关键底层资产发现（可直接用于高保真重制）
1. **封面无字高清底图（内置于原 PDF 第 1 页）**：第 1 页除了顶层栅格化的 `/X7`（512×800）外，底层仍完整保留了未压平的原始黑白百合封面照 `/X6`（**855 × 1282 px JPEG，完全无字无 Logo**），重制中文封面时可直接无损提取复用，无需任何涂抹去字！（另有一张 `/X4` 1344×2016 为 Canva 原模板残留隐藏图，重制时可剔除。）
2. **组织莲花 Logo 无损透明原图（位于游戏资产包内）**：封面左下角与第 5 页中下方的紫蓝渐变莲花 Logo，在 `sharedassets2.assets` 中存在 **664 × 529 px 无损透明 RGBA32 原图**（`Texture2D` 名：`radiantpathjustlogo`，`path_id=1070`），可直接提取为 PNG 叠入中文版第 1 页与第 5 页。
3. **第 2 页与第 3 页底部插图边界干净**：两页均为纯白 `#FFFFFF` 上半文区 + 底部全出血插图（第 2 页 `y=526..799`、第 3 页 `y=547..799`，基于 512×800 坐标系），文字与图片零重叠，可直接无损裁切原图保留。
4. **第 5 页深青星空背景**：文字与莲花直接烘焙在 `512 × 800` 背景上；因背景为平滑暗青色云雾渐变，只需对 `y=245..615` 区域做平滑梯度修补/低频填充（保留顶部星点与左下柔光），再叠加矢量白字与高清透明 `radiantpathjustlogo`。

---

## 2. 翻译注意事项与术语/解谜保护

1. **严禁翻译的解谜/折扣码**：
   - 第 5 页列表第 3 条：`IAMREADY`（`"special discount code IAMREADY for 10% off"`）——必须原样保留全大写英文 `IAMREADY`，避免影响游戏内可能存在的输入/折扣验证或彩蛋一致性。
2. **需等待全项目统一术语表锁定的核心专有名词**：
   - `The Radiant Path`（组织/课程名，须与游戏内网站、对话、海报完全统一）
   - `Seraphine`（创始人人名）
   - `The Shadow Exercise` / `shadow exercise`（核心练习名称）
   - `Challenger`（课程术语，首字母大写）
   - `8 week course`（8 周课程）
3. **版式与语气还原要点**：
   - 第 3 页第 2 段中的加粗核心句：`**Even in the brightest of days, there will always be a shadow that follows us.**` 必须保留**加粗**样式。
   - 第 4 页第 2 段首句 `Diet culture is fucked.` 带有刻意营造的直白犀利/伪科学营销口吻，中文应保持口语冲击力而非过度书面化。
   - 原文第 2~3 页含 3 处轻微英文语法笔误（`countless of lives`、`she was resented them`、`Then she, pictured`），已逐字记录于 `ebook_source.json`，中文按自然流畅表达翻译即可。

---

## 3. 中文字体与视觉风格匹配方案

为兼顾游戏内字体一致性（游戏 `resources.assets` 内置 `NotoSansSC-Regular`）与本机即用性（已验证 `C:\Windows\Fonts` 预装可变字重字体），选定以下排版字体组合：

| 文本角色 | 原英文视觉特征 | 中文选定字体 | 字重 / 字号（384×600 pt 页） | 颜色 |
|---|---|---|---|---|
| 封面副标 (`Free`) | 白色花体手写衬线 | `Noto Serif SC` Italic（或手写体如 `KaiTi` / 细斜宋体） | 400 Italic / `24 pt` | `#FFFFFF` |
| 封面主标题 | 极粗几何无衬线居中两行 | `Noto Sans SC`（`NotoSansSC-VF.ttf`） | 800–900 Black / `28–30 pt`，紧凑行高 `1.18` | `#FFFFFF` |
| 课程标题 (`Lesson 1~4`) | 极粗几何无衬线居中 | `Noto Sans SC` | 800 ExtraBold / `18 pt` | `#000000`（P5 为 `#FFFFFF`） |
| 正文段落 / 编号列表 | 干净几何无衬线左对齐 | `Noto Sans SC` | 400 Regular / `10–10.5 pt`（P3 因字数较多微调至 `9.5 pt`），行高 `1.55` | `#000000`（P5 为 `#FFFFFF`） |
| 行内强调句（P3） | 同字体加粗 | `Noto Sans SC` | 700 Bold（内联 `<strong>`） | `#000000` |

> **优势**：重制后的 `RadiantPathEbook_zh.pdf` 采用真实矢量中文字体嵌入，比原 Canva 512×800 栅格版更清晰锐利，支持检索复制，且文件体积可控在 1.5–2.5 MB 以内。

---

## 4. 自动化生成脚本方案（术语表锁定后一键出书）

本机已验证同时具备 **Python 3.14 (`pypdf`)**、**Node.js** 与 **Microsoft Edge / Google Chrome Headless**，无需安装任何重量级第三方库，推荐采用 **HTML/CSS 精确分页 + Headless Edge/Chrome `--print-to-pdf`** 流水线：

### 目录规划（均位于 `assets-media/pdf/`）
- `ebook_source.json`：已提取的 5 页结构化原文（后续翻译阶段直接填入每块的 `translation_zh` 字段，或另存 `ebook_zh.json`）
- `resources/`（构建时自动从只读游戏文件提取并缓存）：
  - `cover_lily.jpg`：直接从原 PDF 第 1 页 `/X6` 提取（855×1282 无字原图）
  - `p2_beach.png`：从原 PDF 第 2 页 `/X4` 裁切 `y=526..799`（512×274）
  - `p3_collage.png`：从原 PDF 第 3 页 `/X4` 裁切 `y=547..799`（512×253）
  - `p5_bg_clean.png`：基于原 PDF 第 5 页 `/X4` 修补中段文字区后的深青星空底图
  - `lotus_logo.png`：从 `sharedassets2.assets` 无损解码导出的 `radiantpathjustlogo`（664×529 RGBA32 透明 PNG）
- `build_ebook_zh.py`（术语表与译文锁定后落地）：
  1. 读取填好译文的 `ebook_source.json`（校验 `IAMREADY` 未被篡改、19 个文本块均非空）。
  2. 生成单页精确尺寸的 `ebook_zh.html`：
     ```css
     @page { size: 384pt 600pt; margin: 0; }
     @font-face { font-family: "NotoSansSC"; src: url("file:///C:/Windows/Fonts/NotoSansSC-VF.ttf"); }
     .page { width: 384pt; height: 600pt; page-break-after: always; position: relative; overflow: hidden; }
     ```
     - 第 1 页：`cover_lily.jpg` 全出血 `object-fit: cover` + 顶部白色标题 + 左下角 `lotus_logo.png`（宽约 `88pt`）。
     - 第 2 页：白底上文（`padding: 20pt 22pt`）+ 底部固定高度 `205.5pt` 的 `p2_beach.png`。
     - 第 3 页：白底上文（含 `<strong>` 强调句）+ 底部固定高度 `189.75pt` 的 `p3_collage.png`。
     - 第 4 页：纯白全页 4 段正文，四周留白与原书一致。
     - 第 5 页：`p5_bg_clean.png` 全出血背景 + 垂直居中白色标题与 4 条悬挂缩进编号列表 + 下方居中 `lotus_logo.png`。
  3. 调用无头浏览器导出 PDF：
     ```powershell
     msedge --headless=new --disable-gpu --no-pdf-header-footer --print-to-pdf="F:\Project\Localization\assets-media\pdf\RadiantPathEbook_zh.pdf" "file:///.../ebook_zh.html"
     ```
  4. 自动验收：用 `pypdf` 断言生成文件恰好 **5 页**、每页尺寸为 **`384 × 600 pt`**、中文文本可完整提取且包含 `IAMREADY`，并用视觉渲染逐页检查有无溢出/截断/重叠。

### 插件运行时集成衔接
- 结合逆向组（#11）对 `Assembly-CSharp.dll` 的实测结论：游戏内并非直接复制 `StreamingAssets\RadiantPathEbook.pdf`，而是通过 `PDFDownloader.OnDownloadButtonClick()`（从 Google Drive 下载保存为 `RadiantPathIntro.pdf`）与 `OpenLink.OpenEbook()`（打开外链）获取电子书。
- 最终产物 `RadiantPathEbook_zh.pdf` 放入补丁包资源目录（例如 `BepInEx/plugins/LilysWorldCN/media/RadiantPathEbook_zh.pdf`），由 `plugin-dev` 在 `PDFDownloader.OnDownloadButtonClick()` 和 `OpenLink.OpenEbook()` 双点拦截，将保存/打开目标无损重定向至本地中文版 PDF（输出文件名可保持 `RadiantPathIntro.pdf` 或中文版命名，原游戏安装目录全程零改动）。
