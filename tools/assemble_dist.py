r"""Release package assembler for Lily's World XD Simplified Chinese patch (BepInEx 5).

Responsibilities:
1. Verify all release inputs:
   - Built Release plugin DLL (plugin/bin/Release/LilysWorldCN.dll)
   - Localized textures (assets-media/textures/out/*.png) and mapping table
     (assets-media/textures/texture_overrides.json) with bare-key collision & PNG magic checks
   - Localized PDF ebook (assets-media/pdf/RadiantPathEbook_zh.pdf) with %PDF- header check
2. Sync texture_overrides.json -> data/translations/texture_overrides.json (skipped in --dry-run)
   and compile pack.json strictly via build_pack.py (pre-validation + post-pack validation, 0 errors).
3. Assemble clean release directory under F:\Project\Localization\dist\LilysWorldCN-Patch\:
     BepInEx/plugins/LilysWorldCN/
       LilysWorldCN.dll
       translations/pack.json
       textures/*.png
       media/RadiantPathEbook_zh.pdf
     安装与使用说明.md
     install.ps1        (UTF-8 with BOM + CRLF for Windows PowerShell 5.1 & 7)
     uninstall.ps1      (UTF-8 with BOM + CRLF for Windows PowerShell 5.1 & 7)
     MANIFEST.json      (SHA-256 manifest of every file in the release)

Usage:
  tools\.venv\Scripts\python.exe tools\assemble_dist.py --dry-run
  tools\.venv\Scripts\python.exe tools\assemble_dist.py
"""
from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import os
import shutil
import sys
import tempfile
from typing import Any, Dict, List, Optional, Set, Tuple

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(TOOLS_DIR, ".."))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from build_pack import (  # noqa: E402
    DEFAULT_OUT_PATH as DEFAULT_BUILD_PACK_PATH,
    compile_pack,
)
from validate_translations import (  # noqa: E402
    DEFAULT_EXTRACTED_DIR,
    DEFAULT_TRANSLATIONS_DIR,
    resolve_default_glossary_path,
    validate_directory,
    validate_pack,
)

# Canonical runtime constants verified against plugin/src/Plugin/*.cs
PLUGIN_GUID = "com.lilysworld.cn.localization"
PLUGIN_FOLDER_NAME = "LilysWorldCN"
PLUGIN_DLL_NAME = "LilysWorldCN.dll"
PACK_JSON_NAME = "pack.json"
DEFAULT_PDF_NAME = "RadiantPathEbook_zh.pdf"
GAME_NAME = "lily's world XD"
GAME_EXE_NAME = "lily's world XD.exe"
GAME_DATA_DIR_NAME = "lily's world XD_Data"
GAME_VERSION = "Unity 2022.3.62f2"
PACKAGE_NAME = "LilysWorldCN-Patch"

DEFAULT_DIST_DIR = os.path.join(REPO_ROOT, "dist", PACKAGE_NAME)
DEFAULT_PLUGIN_DLL = os.path.join(REPO_ROOT, "plugin", "bin", "Release", PLUGIN_DLL_NAME)
DEFAULT_MEDIA_DIR = os.path.join(REPO_ROOT, "assets-media")

PNG_MAGIC = b"\x89PNG\r\n\x1a\n"
PDF_MAGIC = b"%PDF-"
PE_MAGIC = b"MZ"


def sha256_file(path: str) -> Tuple[str, int]:
    """Compute lowercase SHA-256 hex digest and exact byte size of a file."""
    h = hashlib.sha256()
    total = 0
    with open(path, "rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
            total += len(chunk)
    return h.hexdigest(), total


def _has_path_traversal(name: str) -> bool:
    return ".." in name or "/" in name or "\\" in name or ":" in name


def validate_plugin_dll(dll_path: str) -> List[str]:
    errors: List[str] = []
    if not os.path.isfile(dll_path):
        errors.append(f"Plugin DLL not found: {dll_path}")
        return errors
    size = os.path.getsize(dll_path)
    if size < 1024:
        errors.append(f"Plugin DLL is unexpectedly small ({size} bytes): {dll_path}")
        return errors
    with open(dll_path, "rb") as f:
        header = f.read(2)
    if header != PE_MAGIC:
        errors.append(f"Plugin DLL missing PE 'MZ' header: {dll_path}")
    return errors


def validate_media_inputs(
    texture_overrides_path: str,
    textures_dir: str,
    pdf_path: str,
    *,
    allow_missing_media: bool = False,
    allow_extra_textures: bool = False,
) -> Tuple[List[str], List[str], Dict[str, str], List[str], bool]:
    """Validate texture_overrides.json, textures/out/*.png, and RadiantPathEbook_zh.pdf.

    Returns:
      (errors, warnings, overrides_dict, verified_png_filenames, has_pdf)
    """
    errors: List[str] = []
    warnings: List[str] = []
    overrides: Dict[str, str] = {}
    png_files: List[str] = []
    has_pdf = False

    # 1. Texture overrides & PNGs
    if not os.path.isfile(texture_overrides_path):
        msg = f"Texture overrides file not found: {texture_overrides_path}"
        if allow_missing_media:
            warnings.append(msg)
        else:
            errors.append(msg)
    else:
        try:
            with open(texture_overrides_path, "r", encoding="utf-8") as f:
                raw = json.load(f)
        except Exception as exc:
            errors.append(f"Failed to parse texture_overrides.json ({texture_overrides_path}): {exc}")
            raw = None

        if raw is not None:
            if not isinstance(raw, dict):
                errors.append("texture_overrides.json must be a flat JSON object {key: filename.png}.")
            elif len(raw) == 0:
                msg = "texture_overrides.json is empty."
                if allow_missing_media:
                    warnings.append(msg)
                else:
                    errors.append(msg)
            else:
                disambiguated_bases: Set[str] = set()
                bare_keys_lower: Dict[str, str] = {}
                referenced_pngs: Set[str] = set()

                for k, v in raw.items():
                    if not isinstance(k, str) or not k.strip():
                        errors.append(f"Invalid empty key in texture_overrides.json: {k!r}")
                        continue
                    if not isinstance(v, str) or not v.strip():
                        errors.append(f"Invalid empty value for key {k!r} in texture_overrides.json")
                        continue
                    key = k.strip()
                    val = v.strip()
                    if _has_path_traversal(val):
                        errors.append(f"Path traversal forbidden in texture override value: {key!r} -> {val!r}")
                        continue
                    if not val.lower().endswith(".png"):
                        errors.append(f"Texture override target must be a .png file: {key!r} -> {val!r}")
                        continue
                    overrides[key] = val
                    referenced_pngs.add(val)

                    # Match ResourceRedirectHelper.BuildTextureDisambiguationIndex rules
                    if "::" not in key and "/" not in key and "\\" not in key:
                        if "@@" in key:
                            base = key.split("@@", 1)[0]
                            disambiguated_bases.add(base.lower())
                        else:
                            bare_keys_lower[key.lower()] = key

                # Check bare-name collision safety: a disambiguated base name must NEVER also appear bare
                for base_l in sorted(disambiguated_bases):
                    if base_l in bare_keys_lower:
                        errors.append(
                            f"Bare-name collision in texture_overrides.json: key {bare_keys_lower[base_l]!r} "
                            f"coexists with '@@' disambiguated key(s)"
                        )

                if not os.path.isdir(textures_dir):
                    errors.append(f"Textures directory not found: {textures_dir}")
                else:
                    disk_pngs = sorted(
                        fn for fn in os.listdir(textures_dir)
                        if fn.lower().endswith(".png") and os.path.isfile(os.path.join(textures_dir, fn))
                    )
                    disk_png_set = set(disk_pngs)

                    for req_png in sorted(referenced_pngs):
                        fpath = os.path.join(textures_dir, req_png)
                        if req_png not in disk_png_set or not os.path.isfile(fpath):
                            errors.append(f"Referenced PNG missing in {textures_dir}: {req_png}")
                            continue
                        with open(fpath, "rb") as pf:
                            sig = pf.read(len(PNG_MAGIC))
                        if sig != PNG_MAGIC:
                            errors.append(f"Invalid PNG signature in {fpath}")

                    extra_pngs = sorted(disk_png_set - referenced_pngs)
                    if extra_pngs:
                        msg = (
                            f"Found {len(extra_pngs)} unreferenced PNG(s) in {textures_dir}: "
                            + ", ".join(extra_pngs[:10])
                            + (f" (+{len(extra_pngs) - 10} more)" if len(extra_pngs) > 10 else "")
                        )
                        if allow_extra_textures:
                            warnings.append(msg)
                        else:
                            errors.append(msg)

                    png_files = sorted(referenced_pngs & disk_png_set) if not allow_extra_textures else disk_pngs

    # 2. Localized PDF ebook
    if not os.path.isfile(pdf_path):
        msg = f"Localized PDF not found: {pdf_path}"
        if allow_missing_media:
            warnings.append(msg)
        else:
            errors.append(msg)
    else:
        size = os.path.getsize(pdf_path)
        if size < 1024:
            errors.append(f"Localized PDF is unexpectedly small ({size} bytes): {pdf_path}")
        else:
            with open(pdf_path, "rb") as pf:
                sig = pf.read(len(PDF_MAGIC))
            if sig != PDF_MAGIC:
                errors.append(f"Invalid PDF header (expected %PDF-) in {pdf_path}")
            else:
                has_pdf = True

    return errors, warnings, overrides, png_files, has_pdf


def check_pack_no_carriage_return_keys(pack: Dict[str, Any]) -> List[str]:
    """Guard against raw '\\r' keys that would mismatch C# TextNormalizer.NormalizeLineEndings."""
    errors: List[str] = []
    for section in ("scenePaths", "exactTexts", "normalizedTexts", "ttsOverrides"):
        bad = [k for k in (pack.get(section) or {}) if "\r" in k]
        if bad:
            errors.append(f"pack.{section} contains {len(bad)} key(s) with raw \\r: {bad[:3]!r}")
    for bname, bmap in (pack.get("components") or {}).items():
        if isinstance(bmap, dict):
            bad = [k for k in bmap if "\r" in k]
            if bad:
                errors.append(f"pack.components.{bname} contains {len(bad)} key(s) with raw \\r: {bad[:3]!r}")
    return errors


def render_readme_md(
    pack_version: str,
    entry_counts: Dict[str, int],
    texture_count: int,
    has_pdf: bool,
) -> str:
    pdf_line = (
        f"- `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/media/{DEFAULT_PDF_NAME}`：简体中文重排 PDF 电子书"
        if has_pdf
        else f"- `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/media/`：中文电子书目录（当前包未附带 PDF）"
    )
    return f"""# 《lily's world XD》简体中文汉化补丁 v{pack_version} 安装与使用说明

本汉化补丁基于 **BepInEx 5 (x64)** 无损运行时插件实现，**全程不修改游戏任何原始 `.assets`、`Managed/*.dll` 或玩家存档**，可随时一键卸载恢复原版英文。

## 补丁内容概览

- **适用版本**：《lily's world XD》Steam PC 64 位版（{GAME_VERSION}，Mono 后端）
- **插件标识**：`{PLUGIN_GUID}`（v{pack_version}）
- **文本覆盖**：
  - I2Languages 词条：{entry_counts.get("i2Terms", 0)} 条
  - Yarn 剧情对话：{entry_counts.get("yarnLines", 0)} 句
  - 场景路径精确译文：{entry_counts.get("scenePaths", 0)} 条
  - 自定义组件与语音字幕桶：{entry_counts.get("components", 0)} 条
  - 全局精确/规范化兜底：{entry_counts.get("exactTexts", 0)} / {entry_counts.get("normalizedTexts", 0)} 条
  - 动态文本正则模式：{entry_counts.get("patterns", 0)} 条；中文 TTS 覆盖：{entry_counts.get("ttsOverrides", 0)} 条
- **美术与媒体资源**：
  - 重制简体中文贴图：{texture_count} 张（含同名分辨率/哈希精确消歧规则 {entry_counts.get("textureOverrides", 0)} 条）
  - 中文版《光耀之路》电子书 PDF：{"已内置离线重定向" if has_pdf else "未内置"}

### 发布包目录结构

```text
{PACKAGE_NAME}/
├── BepInEx/
│   └── plugins/
│       └── {PLUGIN_FOLDER_NAME}/
│           ├── {PLUGIN_DLL_NAME}              # 零外部依赖核心汉化插件
│           ├── translations/
│           │   └── {PACK_JSON_NAME}           # 编译后的完整中文翻译与映射包
│           ├── textures/                      # 重制中文贴图（{texture_count} 张 PNG）
│           └── media/
│               └── {DEFAULT_PDF_NAME}         # 中文版电子书（点击下载/打开自动重定向）
├── install.ps1                                # 一键安全安装脚本（自动校验哈希与 BepInEx 5）
├── uninstall.ps1                              # 一键无损卸载脚本
├── MANIFEST.json                              # 全部发布文件 SHA-256 校验清单
└── 安装与使用说明.md
```

---

## 第一步：安装前置框架 BepInEx 5 (x64)

> 注意：必须安装 **BepInEx 5.4.x（Windows x64 64 位）**，请勿使用 x86（32 位）或 BepInEx 6。

1. 前往 BepInEx 官方 GitHub Releases 页面下载最新版 5.4.x 64 位压缩包（例如 `BepInEx_win_x64_5.4.23.2.zip`）：
   - 官方地址：`https://github.com/BepInEx/BepInEx/releases`
2. 打开 Steam，右键《lily's world XD》-> **管理** -> **浏览本地文件**，打开游戏根目录（包含 `{GAME_EXE_NAME}`）。
3. 将 BepInEx 压缩包内的全部文件解压到游戏根目录，确认游戏根目录下已出现：
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `BepInEx/core/BepInEx.dll`

---

## 第二步：安装汉化补丁（任选一种方式）

### 方式一：使用安装脚本（推荐）

1. 在本目录空白处按住 `Shift` 右键 -> 打开 PowerShell 窗口（或右键 `install.ps1` 选择“使用 PowerShell 运行”）。
2. 执行：
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\\install.ps1
   ```
   （也可显式指定游戏目录：`powershell -ExecutionPolicy Bypass -File .\\install.ps1 -GameDir "E:\\SteamLibrary\\steamapps\\common\\lily's world XD"`）
3. 按提示确认游戏根目录。脚本会自动完成以下检查，不会擅自修改游戏原文件：
   - 核验 `{GAME_EXE_NAME}` 与 `{GAME_DATA_DIR_NAME}` 存在；
   - 检测 `winhttp.dll` 与 `BepInEx/core/BepInEx.dll` 是否已就绪；
   - 依据 `MANIFEST.json` 校验所有补丁文件的 SHA-256 哈希完整性；
   - 仅将文件复制至 `<游戏目录>/BepInEx/plugins/{PLUGIN_FOLDER_NAME}/`；
   - 若 `<游戏目录>/BepInEx/config/BepInEx.cfg` 已存在，自动将其中的 `HideManagerGameObject = false` 安全调整为 `true`（与插件内置静态保活构成双保险）。

### 方式二：手动复制安装

将本目录下的 `BepInEx` 文件夹直接复制到游戏根目录（与 `{GAME_EXE_NAME}` 同级）并选择合并覆盖即可。完成后目录中应包含：
- `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/{PLUGIN_DLL_NAME}`
- `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/translations/{PACK_JSON_NAME}`
- `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/textures/*.png`
{pdf_line}

---

## 游戏内功能与进阶配置

- **内置中文字体**：插件自动挂载游戏内置 `NotoSansSC-Regular` 并构建多图集动态 SDF 字体，无需额外安装字体即可避免缺字方块。如需替换个人喜好的字体，可将 `.ttf`/`.otf` 放入 `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/fonts/` 目录。
- **快捷键**：
  - `F9`：游戏运行中热重载翻译包、外部字体与替换贴图。
  - `F10`：将未命中译文的文本导出到 `translations/untranslated_dump.json`（需先在配置中开启 `RecordUntranslated = true`）。
- **配置文件**：首次启动游戏后自动生成 `BepInEx/config/{PLUGIN_GUID}.cfg`，可在其中：
  - 一键开关汉化（`Enabled`）；
  - 调整 Windows 中文语音朗读（TTS）语速与开关（`EnableChineseTtsFix`、`TtsRate`）；
  - 开启详细调试日志（`DebugLogging`）。
- **玩家自定义微调**：如需覆盖个别译文，可在 `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/translations/` 下新建 `overrides.json`（优先级高于 `pack.json`）。

---

## 卸载方法

- **脚本卸载**：运行 `powershell -ExecutionPolicy Bypass -File .\\uninstall.ps1`，按提示确认游戏目录即可安全移除 `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/`（可选一并删除插件配置文件）。
- **手动卸载**：直接删除 `<游戏目录>/BepInEx/plugins/{PLUGIN_FOLDER_NAME}` 文件夹即可 100% 还原原版英文，不影响游戏存档。

---

## 常见问题排查

1. **启动游戏后界面仍为英文**
   - 检查游戏根目录是否同时存在 `winhttp.dll` 与 `BepInEx/core/BepInEx.dll`，并确认安装的是 **BepInEx 5 x64**（不是 x86）。
   - 查看 `BepInEx/LogOutput.log` 中是否出现 `[LilysWorldCN]` 初始化日志及 `[LilysWorldCN] Scene 'Start screen' refreshed:` 场景刷新日志。
   - 插件已内置切场景静态保活与独立隐藏驱动对象双保险，即使 `BepInEx/config/BepInEx.cfg` 中 `HideManagerGameObject = false`（或尚未生成该配置文件）也能在切场景后持续生效；首次启动后重新运行 `install.ps1` 会自动开启 `HideManagerGameObject = true` 以获得更佳兼容性。
2. **部分剧情 Windows 语音朗读没有中文声音**
   - 打开 Windows **设置 -> 时间和语言 -> 语音**，确认系统已安装简体中文语音包（如 Microsoft Huihui / Yaoyao）。
3. **点击游戏内电子书未打开中文 PDF**
   - 确认 `BepInEx/plugins/{PLUGIN_FOLDER_NAME}/media/{DEFAULT_PDF_NAME}` 存在且未被杀毒软件拦截；插件会优先将其复制到当前用户的 `Downloads` 文件夹并以系统默认 PDF 阅读器打开。
4. **解谜密码/网址/账号输入说明**
   - 所有游戏内登录邮箱、密码、网址、验证码与解谜关键词均已按原版机制严格保护，遇到游戏内账号/网址/数字密码请照常按线索输入。
"""


def render_install_ps1(pack_version: str) -> str:
    """Render Windows PowerShell 5.1 & 7 compatible safe installer script.

    Uses a raw string template with explicit placeholders so PowerShell braces
    and backslashes are preserved verbatim.
    NOTE: Caller MUST write this string with encoding='utf-8-sig' and CRLF newlines!
    """
    template = r"""<#
.SYNOPSIS
    《lily's world XD》简体中文汉化补丁安全安装脚本（BepInEx 5 无损插件）
.DESCRIPTION
    - 要求用户传入或交互确认游戏根目录
    - 自动校验游戏主程序与 BepInEx 5 (x64) 前置环境（winhttp.dll 与 BepInEx/core/BepInEx.dll）
    - 依据 MANIFEST.json 校验全部补丁文件 SHA-256 哈希
    - 仅复制文件到 <GameDir>\BepInEx\plugins\__PLUGIN_FOLDER_NAME__\，绝不修改任何游戏原版 .assets 或 Managed\*.dll
    - 若已存在 BepInEx\config\BepInEx.cfg，自动将 [Chainloader] 中的 HideManagerGameObject = false 安全调整为 true（与插件内置保活构成双保险）
#>
[CmdletBinding()]
param(
    [string]$GameDir = "",
    [switch]$Force,
    [switch]$SkipHashCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$PatchVersion = '__PACK_VERSION__'
$GameName = "__GAME_NAME__"
$GameExeName = "__GAME_EXE_NAME__"
$GameDataDirName = "__GAME_DATA_DIR_NAME__"
$PluginFolderName = "__PLUGIN_FOLDER_NAME__"
$PluginRelPrefix = "BepInEx/plugins/__PLUGIN_FOLDER_NAME__/"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

function Remove-OuterQuotes([string]$Text) {
    if ($null -eq $Text) { return "" }
    $s = $Text.Trim()
    if ($s.Length -ge 2) {
        if (($s.StartsWith('"') -and $s.EndsWith('"')) -or ($s.StartsWith("'") -and $s.EndsWith("'"))) {
            return $s.Substring(1, $s.Length - 2).Trim()
        }
    }
    return $s
}

function Get-FileSha256Hex([string]$FilePath) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($FilePath)
        try {
            $hashBytes = $sha.ComputeHash($stream)
            return ([System.BitConverter]::ToString($hashBytes)).Replace('-', '').ToLowerInvariant()
        }
        finally {
            $stream.Dispose()
        }
    }
    finally {
        $sha.Dispose()
    }
}

function Find-CandidateGameDirs() {
    $candidates = New-Object System.Collections.Generic.List[string]
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    $addIfValid = {
        param([string]$DirPath)
        if ([string]::IsNullOrWhiteSpace($DirPath)) { return }
        $normalized = $DirPath.TrimEnd('\', '/')
        if ($seen.Contains($normalized)) { return }
        $exePath = [System.IO.Path]::Combine($normalized, $GameExeName)
        if ([System.IO.File]::Exists($exePath)) {
            $seen.Add($normalized) | Out-Null
            $candidates.Add($normalized) | Out-Null
        }
    }

    try {
        $steamReg = Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name 'SteamPath' -ErrorAction SilentlyContinue
        if ($null -ne $steamReg -and -not [string]::IsNullOrWhiteSpace($steamReg.SteamPath)) {
            $steamRoot = $steamReg.SteamPath.Replace('/', '\')
            & $addIfValid ([System.IO.Path]::Combine($steamRoot, 'steamapps', 'common', $GameName))

            $vdfPath = [System.IO.Path]::Combine($steamRoot, 'steamapps', 'libraryfolders.vdf')
            if ([System.IO.File]::Exists($vdfPath)) {
                $vdfText = [System.IO.File]::ReadAllText($vdfPath, [System.Text.Encoding]::UTF8)
                $vdfMatches = [regex]::Matches($vdfText, '"path"\s+"([^"]+)"')
                foreach ($m in $vdfMatches) {
                    $libRoot = $m.Groups[1].Value.Replace('\\', '\')
                    & $addIfValid ([System.IO.Path]::Combine($libRoot, 'steamapps', 'common', $GameName))
                }
            }
        }
    }
    catch {
        # 注册表不可用时继续尝试常见路径
    }

    foreach ($drive in @('C', 'D', 'E', 'F', 'G')) {
        & $addIfValid ("${drive}:\SteamLibrary\steamapps\common\" + $GameName)
        & $addIfValid ("${drive}:\Program Files (x86)\Steam\steamapps\common\" + $GameName)
        & $addIfValid ("${drive}:\Steam\steamapps\common\" + $GameName)
    }

    return $candidates
}

function Ensure-BepInExHideManagerGameObject([string]$GameRoot) {
    $cfgPath = [System.IO.Path]::Combine($GameRoot, 'BepInEx', 'config', 'BepInEx.cfg')
    if (-not [System.IO.File]::Exists($cfgPath)) {
        Write-Host "[提示] 尚未检测到 BepInEx\config\BepInEx.cfg（首次启动游戏时将自动生成）。" -ForegroundColor Yellow
        Write-Host "       本插件已内置切场景静态保活双保险，直接启动游戏即可生效；首次运行后可再次运行 install.ps1 自动开启 HideManagerGameObject = true。" -ForegroundColor Gray
        return
    }

    $rawText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
    $lines = [regex]::Split($rawText, '(?<=\n)')
    $inChainloader = $false
    $changed = $false
    $alreadyTrue = $false

    for ($i = 0; $i -lt $lines.Length; $i++) {
        $line = $lines[$i]
        $trimmed = $line.Trim()
        if ($trimmed.StartsWith('[') -and $trimmed.EndsWith(']')) {
            $inChainloader = ($trimmed -ieq '[Chainloader]')
            continue
        }

        if ($inChainloader) {
            if ($line -imatch '^(\s*HideManagerGameObject\s*=\s*)false(\s*)$') {
                $lines[$i] = $Matches[1] + 'true' + $Matches[2]
                $changed = $true
            }
            elseif ($line -imatch '^\s*HideManagerGameObject\s*=\s*true\s*$') {
                $alreadyTrue = $true
            }
        }
    }

    if ($changed) {
        $updated = [string]::Concat($lines)
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($cfgPath, $updated, $utf8NoBom)
        Write-Host "已自动更新 BepInEx\config\BepInEx.cfg：HideManagerGameObject = true（与插件内置保活构成双保险）。" -ForegroundColor Green
    }
    elseif ($alreadyTrue) {
        Write-Host "检查通过：BepInEx\config\BepInEx.cfg 已启用 HideManagerGameObject = true。" -ForegroundColor Green
    }
    else {
        Write-Host "[提示] BepInEx\config\BepInEx.cfg 中未找到 HideManagerGameObject = false，保持原配置不变（插件内置保活仍持续生效）。" -ForegroundColor Gray
    }
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " 《lily's world XD》简体中文汉化补丁 v$PatchVersion 安全安装程序" -ForegroundColor Cyan
Write-Host "  (仅部署 BepInEx 5 插件，绝不修改游戏原始 .assets / DLL)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

$explicitGameDirProvided = -not [string]::IsNullOrWhiteSpace($GameDir)
$resolvedGameDir = Remove-OuterQuotes $GameDir

if (-not $explicitGameDirProvided) {
    $detected = @(Find-CandidateGameDirs)
    if ($detected.Count -gt 0) {
        Write-Host "检测到可能的游戏安装目录：" -ForegroundColor Green
        Write-Host "  $($detected[0])" -ForegroundColor Yellow
        $userInput = Read-Host "直接按 Enter 使用上述目录，或输入/粘贴实际游戏根目录路径"
        $userInput = Remove-OuterQuotes $userInput
        if ([string]::IsNullOrWhiteSpace($userInput)) {
            $resolvedGameDir = $detected[0]
        }
        else {
            $resolvedGameDir = $userInput
        }
    }
    else {
        $userInput = Read-Host "请输入《lily's world XD》游戏根目录路径（包含 $GameExeName）"
        $resolvedGameDir = Remove-OuterQuotes $userInput
    }
}

if ([string]::IsNullOrWhiteSpace($resolvedGameDir)) {
    Write-Host "[错误] 未提供游戏目录，安装已取消。" -ForegroundColor Red
    exit 1
}

$resolvedGameDir = [System.IO.Path]::GetFullPath($resolvedGameDir)

if (-not [System.IO.Directory]::Exists($resolvedGameDir)) {
    Write-Host "[错误] 指定的目录不存在：$resolvedGameDir" -ForegroundColor Red
    exit 1
}

$gameExePath = [System.IO.Path]::Combine($resolvedGameDir, $GameExeName)
$gameDataPath = [System.IO.Path]::Combine($resolvedGameDir, $GameDataDirName)
if (-not [System.IO.File]::Exists($gameExePath) -or -not [System.IO.Directory]::Exists($gameDataPath)) {
    Write-Host "[错误] 目标目录中未找到 '$GameExeName' 或 '$GameDataDirName'。" -ForegroundColor Red
    Write-Host "请确认选择的是游戏根目录（可在 Steam 右键游戏 -> 管理 -> 浏览本地文件 查看）。" -ForegroundColor Yellow
    exit 1
}

# 检查前置框架 BepInEx 5 (x64)
$winhttpPath = [System.IO.Path]::Combine($resolvedGameDir, 'winhttp.dll')
$bepinexCorePath = [System.IO.Path]::Combine($resolvedGameDir, 'BepInEx', 'core', 'BepInEx.dll')
$doorstopIniPath = [System.IO.Path]::Combine($resolvedGameDir, 'doorstop_config.ini')

$missingBepInEx = New-Object System.Collections.Generic.List[string]
if (-not [System.IO.File]::Exists($winhttpPath)) {
    $missingBepInEx.Add('winhttp.dll') | Out-Null
}
if (-not [System.IO.File]::Exists($bepinexCorePath)) {
    $missingBepInEx.Add('BepInEx\core\BepInEx.dll') | Out-Null
}

if ($missingBepInEx.Count -gt 0) {
    Write-Host ""
    Write-Host "[前置检查未通过] 未检测到完整的 BepInEx 5 (x64) 运行环境！" -ForegroundColor Red
    Write-Host "缺少关键文件：$($missingBepInEx -join ', ')" -ForegroundColor Yellow
    Write-Host ""
    Write-Host "请先按以下步骤安装官方 BepInEx 5 (Windows x64 64位)：" -ForegroundColor Cyan
    Write-Host "  1. 打开官方发布页：https://github.com/BepInEx/BepInEx/releases"
    Write-Host "  2. 下载最新的 BepInEx 5.4.x 64位压缩包（文件名形如 BepInEx_win_x64_5.4.23.2.zip）。"
    Write-Host "     注意：请务必选择 5.4.x 的 x64 版本，不要下载 x86(32位) 或 BepInEx 6。"
    Write-Host "  3. 将压缩包内所有文件解压到游戏根目录："
    Write-Host "     $resolvedGameDir"
    Write-Host "  4. 确认解压后该目录已存在 winhttp.dll、doorstop_config.ini 与 BepInEx\core\BepInEx.dll。"
    Write-Host "  5. 重新运行本脚本 install.ps1 完成汉化安装。"
    Write-Host ""
    Write-Host "未对游戏目录做任何更改。" -ForegroundColor Gray
    exit 2
}

if (-not [System.IO.File]::Exists($doorstopIniPath)) {
    Write-Host "[警告] 未检测到 doorstop_config.ini，若游戏启动后插件未加载，请重新完整解压 BepInEx 5 x64。" -ForegroundColor Yellow
}

# 检查并校验 MANIFEST.json
$manifestPath = [System.IO.Path]::Combine($ScriptDir, 'MANIFEST.json')
if (-not [System.IO.File]::Exists($manifestPath)) {
    Write-Host "[错误] 补丁包缺少 MANIFEST.json，无法验证发布文件完整性。" -ForegroundColor Red
    exit 1
}

$manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$pluginEntries = @($manifest.files | Where-Object { $_.path.StartsWith($PluginRelPrefix, [System.StringComparison]::OrdinalIgnoreCase) })

if ($pluginEntries.Count -eq 0) {
    Write-Host "[错误] MANIFEST.json 中未找到任何插件部署文件。" -ForegroundColor Red
    exit 1
}

if (-not $SkipHashCheck) {
    Write-Host "正在校验补丁文件完整性（共 $($pluginEntries.Count) 个文件）..." -ForegroundColor Cyan
    foreach ($entry in $pluginEntries) {
        $relWin = $entry.path.Replace('/', '\')
        $srcFile = [System.IO.Path]::Combine($ScriptDir, $relWin)
        if (-not [System.IO.File]::Exists($srcFile)) {
            Write-Host "[错误] 补丁文件缺失：$($entry.path)" -ForegroundColor Red
            exit 3
        }
        $actualHash = Get-FileSha256Hex $srcFile
        $expectedHash = ([string]$entry.sha256).ToLowerInvariant()
        if ($actualHash -ne $expectedHash) {
            Write-Host "[错误] 文件 SHA-256 校验失败：$($entry.path)" -ForegroundColor Red
            Write-Host "  期望：$expectedHash" -ForegroundColor Yellow
            Write-Host "  实际：$actualHash" -ForegroundColor Yellow
            exit 3
        }
    }
    Write-Host "SHA-256 完整性校验全部通过。" -ForegroundColor Green
}

$targetPluginDir = [System.IO.Path]::Combine($resolvedGameDir, 'BepInEx', 'plugins', $PluginFolderName)

Write-Host ""
Write-Host "即将执行无损安装：" -ForegroundColor Cyan
Write-Host "  游戏根目录：$resolvedGameDir"
Write-Host "  目标插件目录：$targetPluginDir"
Write-Host "  待写入文件数：$($pluginEntries.Count) 个（绝不触碰 $GameDataDirName 内原版文件）"
Write-Host ""

if (-not ($Force -and $explicitGameDirProvided)) {
    $confirm = Read-Host "确认开始安装吗？输入 Y 继续，其他键取消"
    if ($confirm.Trim().ToUpperInvariant() -ne 'Y') {
        Write-Host "已取消安装，未修改任何文件。" -ForegroundColor Yellow
        exit 0
    }
}

# 仅复制清单中位于 BepInEx/plugins/LilysWorldCN/ 下的文件
$copied = 0
$guardPrefix = $targetPluginDir.TrimEnd('\') + '\'
foreach ($entry in $pluginEntries) {
    $relWin = $entry.path.Replace('/', '\')
    $srcFile = [System.IO.Path]::Combine($ScriptDir, $relWin)
    $dstFile = [System.IO.Path]::Combine($resolvedGameDir, $relWin)

    # 双重防越界守卫：确保目标路径严格位于 BepInEx\plugins\LilysWorldCN\ 下
    $dstFull = [System.IO.Path]::GetFullPath($dstFile)
    if (-not $dstFull.StartsWith($guardPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        Write-Host "[错误] 检测到异常目标路径，已中止：$dstFull" -ForegroundColor Red
        exit 4
    }

    $dstParent = [System.IO.Path]::GetDirectoryName($dstFull)
    if (-not [System.IO.Directory]::Exists($dstParent)) {
        [System.IO.Directory]::CreateDirectory($dstParent) | Out-Null
    }

    [System.IO.File]::Copy($srcFile, $dstFull, $true)
    $copied++
}

# 若 BepInEx.cfg 已存在，自动开启 HideManagerGameObject = true 作为与插件内置保活的双保险
Ensure-BepInExHideManagerGameObject $resolvedGameDir

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host " 安装完成！共部署 $copied 个补丁文件。" -ForegroundColor Green
Write-Host "  插件路径：$targetPluginDir" -ForegroundColor Green
Write-Host "  现在直接从 Steam 启动《lily's world XD》即可体验简体中文版。" -ForegroundColor Green
Write-Host "  游戏内按 F9 可热重载；如需卸载请运行 uninstall.ps1。" -ForegroundColor Gray
Write-Host "============================================================" -ForegroundColor Green
exit 0
"""
    return (
        template.replace("__PACK_VERSION__", pack_version)
        .replace("__GAME_NAME__", GAME_NAME)
        .replace("__GAME_EXE_NAME__", GAME_EXE_NAME)
        .replace("__GAME_DATA_DIR_NAME__", GAME_DATA_DIR_NAME)
        .replace("__PLUGIN_FOLDER_NAME__", PLUGIN_FOLDER_NAME)
    )


def render_uninstall_ps1(pack_version: str) -> str:
    """Render Windows PowerShell 5.1 & 7 compatible safe uninstaller script.

    Uses a raw string template with explicit placeholders so PowerShell braces
    and backslashes are preserved verbatim.
    NOTE: Caller MUST write this string with encoding='utf-8-sig' and CRLF newlines!
    """
    template = r"""<#
.SYNOPSIS
    《lily's world XD》简体中文汉化补丁无损卸载脚本
.DESCRIPTION
    仅移除 <GameDir>\BepInEx\plugins\__PLUGIN_FOLDER_NAME__\ 目录（可选移除插件配置文件），
    绝不修改游戏原始文件、BepInEx 框架或玩家存档。
#>
[CmdletBinding()]
param(
    [string]$GameDir = "",
    [switch]$RemoveConfig,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$PatchVersion = '__PACK_VERSION__'
$GameName = "__GAME_NAME__"
$GameExeName = "__GAME_EXE_NAME__"
$PluginFolderName = "__PLUGIN_FOLDER_NAME__"
$PluginCfgName = "__PLUGIN_GUID__.cfg"

function Remove-OuterQuotes([string]$Text) {
    if ($null -eq $Text) { return "" }
    $s = $Text.Trim()
    if ($s.Length -ge 2) {
        if (($s.StartsWith('"') -and $s.EndsWith('"')) -or ($s.StartsWith("'") -and $s.EndsWith("'"))) {
            return $s.Substring(1, $s.Length - 2).Trim()
        }
    }
    return $s
}

function Find-CandidateGameDirs() {
    $candidates = New-Object System.Collections.Generic.List[string]
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    $addIfValid = {
        param([string]$DirPath)
        if ([string]::IsNullOrWhiteSpace($DirPath)) { return }
        $normalized = $DirPath.TrimEnd('\', '/')
        if ($seen.Contains($normalized)) { return }
        $exePath = [System.IO.Path]::Combine($normalized, $GameExeName)
        if ([System.IO.File]::Exists($exePath)) {
            $seen.Add($normalized) | Out-Null
            $candidates.Add($normalized) | Out-Null
        }
    }

    try {
        $steamReg = Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name 'SteamPath' -ErrorAction SilentlyContinue
        if ($null -ne $steamReg -and -not [string]::IsNullOrWhiteSpace($steamReg.SteamPath)) {
            $steamRoot = $steamReg.SteamPath.Replace('/', '\')
            & $addIfValid ([System.IO.Path]::Combine($steamRoot, 'steamapps', 'common', $GameName))
            $vdfPath = [System.IO.Path]::Combine($steamRoot, 'steamapps', 'libraryfolders.vdf')
            if ([System.IO.File]::Exists($vdfPath)) {
                $vdfText = [System.IO.File]::ReadAllText($vdfPath, [System.Text.Encoding]::UTF8)
                $vdfMatches = [regex]::Matches($vdfText, '"path"\s+"([^"]+)"')
                foreach ($m in $vdfMatches) {
                    $libRoot = $m.Groups[1].Value.Replace('\\', '\')
                    & $addIfValid ([System.IO.Path]::Combine($libRoot, 'steamapps', 'common', $GameName))
                }
            }
        }
    }
    catch {
        # 忽略注册表探测失败
    }

    foreach ($drive in @('C', 'D', 'E', 'F', 'G')) {
        & $addIfValid ("${drive}:\SteamLibrary\steamapps\common\" + $GameName)
        & $addIfValid ("${drive}:\Program Files (x86)\Steam\steamapps\common\" + $GameName)
        & $addIfValid ("${drive}:\Steam\steamapps\common\" + $GameName)
    }

    return $candidates
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " 《lily's world XD》简体中文汉化补丁 v$PatchVersion 卸载程序" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

$explicitGameDirProvided = -not [string]::IsNullOrWhiteSpace($GameDir)
$resolvedGameDir = Remove-OuterQuotes $GameDir

if (-not $explicitGameDirProvided) {
    $detected = @(Find-CandidateGameDirs)
    if ($detected.Count -gt 0) {
        Write-Host "检测到游戏安装目录：" -ForegroundColor Green
        Write-Host "  $($detected[0])" -ForegroundColor Yellow
        $userInput = Read-Host "直接按 Enter 使用上述目录，或输入/粘贴实际游戏根目录路径"
        $userInput = Remove-OuterQuotes $userInput
        if ([string]::IsNullOrWhiteSpace($userInput)) {
            $resolvedGameDir = $detected[0]
        }
        else {
            $resolvedGameDir = $userInput
        }
    }
    else {
        $userInput = Read-Host "请输入《lily's world XD》游戏根目录路径（包含 $GameExeName）"
        $resolvedGameDir = Remove-OuterQuotes $userInput
    }
}

if ([string]::IsNullOrWhiteSpace($resolvedGameDir)) {
    Write-Host "[错误] 未提供游戏目录，卸载已取消。" -ForegroundColor Red
    exit 1
}

$resolvedGameDir = [System.IO.Path]::GetFullPath($resolvedGameDir)
$gameExePath = [System.IO.Path]::Combine($resolvedGameDir, $GameExeName)
if (-not [System.IO.File]::Exists($gameExePath)) {
    Write-Host "[错误] 目标目录中未找到 '$GameExeName'，已取消操作：$resolvedGameDir" -ForegroundColor Red
    exit 1
}

$targetPluginDir = [System.IO.Path]::Combine($resolvedGameDir, 'BepInEx', 'plugins', $PluginFolderName)
$targetCfgFile = [System.IO.Path]::Combine($resolvedGameDir, 'BepInEx', 'config', $PluginCfgName)

$hasPluginDir = [System.IO.Directory]::Exists($targetPluginDir)
$hasCfgFile = [System.IO.File]::Exists($targetCfgFile)

if (-not $hasPluginDir -and -not $hasCfgFile) {
    Write-Host "未检测到已安装的汉化插件目录或配置文件，无需卸载。" -ForegroundColor Yellow
    exit 0
}

Write-Host "将移除以下内容：" -ForegroundColor Cyan
if ($hasPluginDir) {
    Write-Host "  [目录] $targetPluginDir" -ForegroundColor Yellow
}
if ($hasCfgFile -and $RemoveConfig) {
    Write-Host "  [配置] $targetCfgFile" -ForegroundColor Yellow
}
Write-Host ""

if (-not ($Force -and $explicitGameDirProvided)) {
    $confirm = Read-Host "确认卸载汉化补丁吗？输入 Y 继续，其他键取消"
    if ($confirm.Trim().ToUpperInvariant() -ne 'Y') {
        Write-Host "已取消卸载。" -ForegroundColor Yellow
        exit 0
    }

    if ($hasCfgFile -and -not $RemoveConfig) {
        $rmCfg = Read-Host "是否一并删除插件配置文件 ($PluginCfgName)？(Y/N，默认 N)"
        if ($rmCfg.Trim().ToUpperInvariant() -eq 'Y') {
            $RemoveConfig = $true
        }
    }
}

if ($hasPluginDir) {
    $expectedSuffix = '\BepInEx\plugins\' + $PluginFolderName
    if (-not $targetPluginDir.EndsWith($expectedSuffix, [System.StringComparison]::OrdinalIgnoreCase)) {
        Write-Host "[错误] 路径安全守卫触发，拒绝删除：$targetPluginDir" -ForegroundColor Red
        exit 4
    }
    Remove-Item -LiteralPath $targetPluginDir -Recurse -Force
    Write-Host "已移除插件目录：$targetPluginDir" -ForegroundColor Green
}

if ($RemoveConfig -and [System.IO.File]::Exists($targetCfgFile)) {
    Remove-Item -LiteralPath $targetCfgFile -Force
    Write-Host "已移除配置文件：$targetCfgFile" -ForegroundColor Green
}

Write-Host ""
Write-Host "卸载完成！游戏原版文件与存档未受任何改动，重新启动即为原版英文。" -ForegroundColor Green
exit 0
"""
    return (
        template.replace("__PACK_VERSION__", pack_version)
        .replace("__GAME_NAME__", GAME_NAME)
        .replace("__GAME_EXE_NAME__", GAME_EXE_NAME)
        .replace("__PLUGIN_FOLDER_NAME__", PLUGIN_FOLDER_NAME)
        .replace("__PLUGIN_GUID__", PLUGIN_GUID)
    )


def _write_utf8_lf(path: str, text: str) -> None:
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text.replace("\r\n", "\n"))


def _write_ps1_utf8_bom_crlf(path: str, text: str) -> None:
    """Write PowerShell script as UTF-8 with BOM + CRLF for Windows PowerShell 5.1 safety."""
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    normalized = text.replace("\r\n", "\n").replace("\r", "\n")
    with open(path, "w", encoding="utf-8-sig", newline="\r\n") as f:
        f.write(normalized)


def _build_manifest(
    root_dir: str,
    pack_version: str,
    entry_counts: Dict[str, int],
    texture_count: int,
    has_pdf: bool,
) -> Dict[str, Any]:
    entries: List[Dict[str, Any]] = []
    total_bytes = 0
    for dirpath, dirnames, filenames in os.walk(root_dir):
        dirnames.sort()
        for fname in sorted(filenames):
            fpath = os.path.join(dirpath, fname)
            rel = os.path.relpath(fpath, root_dir).replace("\\", "/")
            if rel == "MANIFEST.json":
                continue
            digest, size = sha256_file(fpath)
            total_bytes += size
            entries.append({"path": rel, "size": size, "sha256": digest})
    entries.sort(key=lambda x: x["path"])

    return {
        "schemaVersion": 1,
        "packageName": PACKAGE_NAME,
        "pluginGuid": PLUGIN_GUID,
        "packVersion": pack_version,
        "gameName": GAME_NAME,
        "gameVersion": GAME_VERSION,
        "generatedAt": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "summary": {
            "totalFiles": len(entries),
            "totalBytes": total_bytes,
            "textureCount": texture_count,
            "textureOverrideRules": entry_counts.get("textureOverrides", 0),
            "hasPdf": has_pdf,
            "entryCounts": entry_counts,
        },
        "files": entries,
    }


def assemble_dist(
    *,
    out_dir: str = DEFAULT_DIST_DIR,
    plugin_dll: str = DEFAULT_PLUGIN_DLL,
    extracted_dir: str = DEFAULT_EXTRACTED_DIR,
    translations_dir: str = DEFAULT_TRANSLATIONS_DIR,
    build_pack_out: Optional[str] = DEFAULT_BUILD_PACK_PATH,
    texture_overrides_path: Optional[str] = None,
    textures_dir: Optional[str] = None,
    pdf_path: Optional[str] = None,
    media_dir: str = DEFAULT_MEDIA_DIR,
    glossary_path: Optional[str] = None,
    no_glossary: bool = False,
    pack_version: str = "1.0.0",
    dry_run: bool = False,
    allow_missing_media: bool = False,
    allow_extra_textures: bool = False,
    sync_translations: bool = True,
) -> Dict[str, Any]:
    """Validate inputs, build final pack.json, and assemble dist/LilysWorldCN-Patch/.

    Returns a structured summary dictionary (with key 'ok': bool).
    """
    tex_overrides_src = texture_overrides_path or os.path.join(media_dir, "textures", "texture_overrides.json")
    tex_out_src = textures_dir or os.path.join(media_dir, "textures", "out")
    pdf_src = pdf_path or os.path.join(media_dir, "pdf", DEFAULT_PDF_NAME)

    errors: List[str] = []
    warnings: List[str] = []

    # 1. Validate plugin DLL
    errors.extend(validate_plugin_dll(plugin_dll))

    # 2. Validate media inputs (texture_overrides.json + PNGs + PDF)
    media_errors, media_warnings, overrides_map, png_files, has_pdf = validate_media_inputs(
        tex_overrides_src,
        tex_out_src,
        pdf_src,
        allow_missing_media=allow_missing_media,
        allow_extra_textures=allow_extra_textures,
    )
    errors.extend(media_errors)
    warnings.extend(media_warnings)

    if errors:
        return {
            "ok": False,
            "dry_run": dry_run,
            "errors": errors,
            "warnings": warnings,
        }

    resolved_glossary = resolve_default_glossary_path(
        translations_dir,
        explicit_glossary=glossary_path,
        disable_glossary=no_glossary,
    )

    # 3. Prepare working translations directory:
    #    - In dry_run or sync_translations=False, stage into a temporary directory so
    #      data/translations/ is NOT mutated.
    #    - In real run with sync_translations=True and overrides present, atomically sync
    #      assets-media/textures/texture_overrides.json -> data/translations/texture_overrides.json.
    with tempfile.TemporaryDirectory(prefix="lilysworld_assemble_") as work_tmp:
        if dry_run or not sync_translations:
            work_trans_dir = os.path.join(work_tmp, "translations")
            shutil.copytree(translations_dir, work_trans_dir)
            if overrides_map:
                _write_utf8_lf(
                    os.path.join(work_trans_dir, "texture_overrides.json"),
                    json.dumps(dict(sorted(overrides_map.items())), ensure_ascii=False, indent=2) + "\n",
                )
        else:
            work_trans_dir = translations_dir
            if overrides_map:
                synced_path = os.path.join(translations_dir, "texture_overrides.json")
                _write_utf8_lf(
                    synced_path,
                    json.dumps(dict(sorted(overrides_map.items())), ensure_ascii=False, indent=2) + "\n",
                )

        # 4. Strict pre-validation (allow_partial=False!)
        pre_report = validate_directory(
            extracted_dir,
            work_trans_dir,
            glossary_path=resolved_glossary,
            allow_partial=False,
        )
        if not pre_report["passed"]:
            pre_errors = [
                f"[PRE] ({iss['rule']}) {iss['module']}::{iss['entry_id']}: {iss['message']}"
                for iss in pre_report["issues"]
                if iss["severity"] == "ERROR"
            ]
            return {
                "ok": False,
                "dry_run": dry_run,
                "errors": pre_errors,
                "warnings": warnings,
            }

        # 5. Compile pack.json & verify textureOverrides + zero \r keys + post-pack validation
        pack = compile_pack(extracted_dir, work_trans_dir, pack_version=pack_version)
        cr_errors = check_pack_no_carriage_return_keys(pack)
        if cr_errors:
            return {
                "ok": False,
                "dry_run": dry_run,
                "errors": cr_errors,
                "warnings": warnings,
            }

        if overrides_map:
            compiled_tex_overrides = pack.get("textureOverrides") or {}
            if compiled_tex_overrides != overrides_map:
                return {
                    "ok": False,
                    "dry_run": dry_run,
                    "errors": [
                        f"Compiled pack.textureOverrides ({len(compiled_tex_overrides)}) "
                        f"does not match source texture_overrides.json ({len(overrides_map)})"
                    ],
                    "warnings": warnings,
                }

        staged_pack_path = os.path.join(work_tmp, PACK_JSON_NAME)
        pack_json_text = json.dumps(pack, ensure_ascii=False, indent=2) + "\n"
        _write_utf8_lf(staged_pack_path, pack_json_text)

        post_report = validate_pack(staged_pack_path, extracted_dir, glossary_path=resolved_glossary)
        if not post_report["passed"]:
            post_errors = [
                f"[POST] ({iss['rule']}) {iss['module']}::{iss['entry_id']}: {iss['message']}"
                for iss in post_report["issues"]
                if iss["severity"] == "ERROR"
            ]
            return {
                "ok": False,
                "dry_run": dry_run,
                "errors": post_errors,
                "warnings": warnings,
            }

        entry_counts = pack["meta"]["entryCounts"]

        planned_files: List[str] = [
            f"BepInEx/plugins/{PLUGIN_FOLDER_NAME}/{PLUGIN_DLL_NAME}",
            f"BepInEx/plugins/{PLUGIN_FOLDER_NAME}/translations/{PACK_JSON_NAME}",
        ]
        for fn in png_files:
            planned_files.append(f"BepInEx/plugins/{PLUGIN_FOLDER_NAME}/textures/{fn}")
        if has_pdf:
            planned_files.append(f"BepInEx/plugins/{PLUGIN_FOLDER_NAME}/media/{DEFAULT_PDF_NAME}")
        planned_files.extend(["安装与使用说明.md", "install.ps1", "uninstall.ps1", "MANIFEST.json"])

        if dry_run:
            return {
                "ok": True,
                "dry_run": True,
                "out_dir": os.path.abspath(out_dir),
                "synced_texture_overrides": False,
                "texture_count": len(png_files),
                "texture_override_rules": len(overrides_map),
                "has_pdf": has_pdf,
                "entry_counts": entry_counts,
                "pre_validation": {
                    "checked": pre_report["total_checked"],
                    "errors": pre_report["error_count"],
                    "warnings": pre_report["warning_count"],
                },
                "post_validation": {
                    "errors": post_report["error_count"],
                    "warnings": post_report["warning_count"],
                },
                "planned_files": planned_files,
                "warnings": warnings,
                "errors": [],
            }

        # 6. Assemble into a clean staging directory, then replace out_dir cleanly
        staging_dir = os.path.join(work_tmp, "stage_dist")
        plugin_root = os.path.join(staging_dir, "BepInEx", "plugins", PLUGIN_FOLDER_NAME)
        trans_dst_dir = os.path.join(plugin_root, "translations")
        tex_dst_dir = os.path.join(plugin_root, "textures")
        media_dst_dir = os.path.join(plugin_root, "media")
        os.makedirs(trans_dst_dir, exist_ok=True)
        os.makedirs(tex_dst_dir, exist_ok=True)
        os.makedirs(media_dst_dir, exist_ok=True)

        # Copy plugin DLL
        shutil.copy2(plugin_dll, os.path.join(plugin_root, PLUGIN_DLL_NAME))

        # Write final pack.json
        _write_utf8_lf(os.path.join(trans_dst_dir, PACK_JSON_NAME), pack_json_text)

        # Copy verified PNG textures
        for fn in png_files:
            shutil.copy2(os.path.join(tex_out_src, fn), os.path.join(tex_dst_dir, fn))

        # Copy localized PDF
        if has_pdf:
            shutil.copy2(pdf_src, os.path.join(media_dst_dir, DEFAULT_PDF_NAME))

        # Generate user-facing docs & PowerShell installer/uninstaller
        _write_utf8_lf(
            os.path.join(staging_dir, "安装与使用说明.md"),
            render_readme_md(pack_version, entry_counts, len(png_files), has_pdf),
        )
        _write_ps1_utf8_bom_crlf(
            os.path.join(staging_dir, "install.ps1"),
            render_install_ps1(pack_version),
        )
        _write_ps1_utf8_bom_crlf(
            os.path.join(staging_dir, "uninstall.ps1"),
            render_uninstall_ps1(pack_version),
        )

        # Generate SHA-256 MANIFEST.json last
        manifest = _build_manifest(staging_dir, pack_version, entry_counts, len(png_files), has_pdf)
        _write_utf8_lf(
            os.path.join(staging_dir, "MANIFEST.json"),
            json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
        )

        # Optionally keep data/build/pack.json synchronized with dist pack.json
        if build_pack_out:
            _write_utf8_lf(build_pack_out, pack_json_text)

        # Replace target out_dir cleanly
        abs_out_dir = os.path.abspath(out_dir)
        os.makedirs(os.path.dirname(abs_out_dir), exist_ok=True)
        if os.path.exists(abs_out_dir):
            shutil.rmtree(abs_out_dir)
        shutil.copytree(staging_dir, abs_out_dir)

        return {
            "ok": True,
            "dry_run": False,
            "out_dir": abs_out_dir,
            "build_pack_out": os.path.abspath(build_pack_out) if build_pack_out else None,
            "synced_texture_overrides": bool(sync_translations and overrides_map),
            "texture_count": len(png_files),
            "texture_override_rules": len(overrides_map),
            "has_pdf": has_pdf,
            "total_files_in_manifest": manifest["summary"]["totalFiles"],
            "total_bytes": manifest["summary"]["totalBytes"],
            "entry_counts": entry_counts,
            "pre_validation": {
                "checked": pre_report["total_checked"],
                "errors": pre_report["error_count"],
                "warnings": pre_report["warning_count"],
            },
            "post_validation": {
                "errors": post_report["error_count"],
                "warnings": post_report["warning_count"],
            },
            "warnings": warnings,
            "errors": [],
        }


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(
        description="Assemble Lily's World XD Simplified Chinese BepInEx 5 release package."
    )
    parser.add_argument("--out-dir", default=DEFAULT_DIST_DIR, help="Output release folder (default: dist/LilysWorldCN-Patch)")
    parser.add_argument("--plugin-dll", default=DEFAULT_PLUGIN_DLL, help="Path to Release LilysWorldCN.dll")
    parser.add_argument("--extracted-dir", default=DEFAULT_EXTRACTED_DIR, help="Path to data/extracted")
    parser.add_argument("--translations-dir", default=DEFAULT_TRANSLATIONS_DIR, help="Path to data/translations")
    parser.add_argument("--build-pack-out", default=DEFAULT_BUILD_PACK_PATH, help="Also write synchronized pack.json here")
    parser.add_argument("--no-update-build-pack", action="store_true", help="Do not overwrite data/build/pack.json")
    parser.add_argument("--media-dir", default=DEFAULT_MEDIA_DIR, help="Path to assets-media root")
    parser.add_argument("--texture-overrides", default=None, help="Override path to texture_overrides.json")
    parser.add_argument("--textures-dir", default=None, help="Override path to localized PNG directory")
    parser.add_argument("--pdf-path", default=None, help="Override path to RadiantPathEbook_zh.pdf")
    parser.add_argument("--glossary", default=None, help="Explicit glossary.json path")
    parser.add_argument("--no-glossary", action="store_true", help="Disable glossary check")
    parser.add_argument("--pack-version", default="1.0.0", help="Semantic patch version (default: 1.0.0)")
    parser.add_argument("--dry-run", action="store_true", help="Validate & plan without modifying translations or writing dist/")
    parser.add_argument("--allow-missing-media", action="store_true", help="Allow missing texture_overrides.json / PDF (for staging tests only)")
    parser.add_argument("--allow-extra-textures", action="store_true", help="Allow unreferenced PNGs in textures directory")
    parser.add_argument("--no-sync-translations", action="store_true", help="Do not copy texture_overrides.json into data/translations/")
    args = parser.parse_args(argv)

    result = assemble_dist(
        out_dir=args.out_dir,
        plugin_dll=args.plugin_dll,
        extracted_dir=args.extracted_dir,
        translations_dir=args.translations_dir,
        build_pack_out=None if args.no_update_build_pack else args.build_pack_out,
        texture_overrides_path=args.texture_overrides,
        textures_dir=args.textures_dir,
        pdf_path=args.pdf_path,
        media_dir=args.media_dir,
        glossary_path=args.glossary,
        no_glossary=args.no_glossary,
        pack_version=args.pack_version,
        dry_run=args.dry_run,
        allow_missing_media=args.allow_missing_media,
        allow_extra_textures=args.allow_extra_textures,
        sync_translations=not args.no_sync_translations,
    )

    for w in result.get("warnings") or []:
        print(f"[assemble_dist] [WARN] {w}")

    if not result["ok"]:
        for err in result.get("errors") or []:
            print(f"[assemble_dist] [ERROR] {err}")
        print("[assemble_dist] Assembly aborted due to errors.")
        return 1

    if result["dry_run"]:
        print(
            f"[assemble_dist] DRY-RUN OK -> {result['out_dir']} "
            f"(plannedFiles={len(result['planned_files'])}, textures={result['texture_count']}, "
            f"overrideRules={result['texture_override_rules']}, hasPdf={result['has_pdf']})"
        )
        print(f"[assemble_dist] entryCounts={json.dumps(result['entry_counts'], ensure_ascii=False)}")
        print(
            f"[assemble_dist] pre-validation={result['pre_validation']} "
            f"post-validation={result['post_validation']}"
        )
    else:
        print(
            f"[assemble_dist] SUCCESS -> {result['out_dir']} "
            f"(manifestFiles={result['total_files_in_manifest']}, bytes={result['total_bytes']:,}, "
            f"textures={result['texture_count']}, overrideRules={result['texture_override_rules']}, "
            f"hasPdf={result['has_pdf']}, syncedOverrides={result['synced_texture_overrides']})"
        )
        print(f"[assemble_dist] entryCounts={json.dumps(result['entry_counts'], ensure_ascii=False)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
