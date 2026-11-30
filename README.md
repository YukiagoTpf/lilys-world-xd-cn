# 《lily's world XD》简体中文无损汉化补丁（LilysWorldCN）

面向 Steam PC 64 位版《lily's world XD》（Unity 2022.3.62f2，Mono 后端）的非官方完全简体中文无损本地化项目。

本项目基于 **BepInEx 5 (x64)** 运行时插件实现，**全程不修改任何游戏原始 `.assets`、`Managed/*.dll` 或玩家存档**，支持一键安装、游戏内热重载与两级完全可逆卸载。

- 最新正式补丁包下载：[GitHub Releases](https://github.com/YukiagoTpf/lilys-world-xd-cn/releases)（`LilysWorldCN-Patch-v1.0.0.zip`）
- 版本变更与修复记录：[CHANGELOG.md](CHANGELOG.md)
- 贡献与译文修订指南：[CONTRIBUTING.md](CONTRIBUTING.md)
- 权威术语表与文风规范：[docs/glossary.json](docs/glossary.json) / [docs/style-guide.md](docs/style-guide.md)

---

## 汉化覆盖范围（v1.0.0）

| 模块 | 规模与特性 |
| :--- | :--- |
| 全模块统一精翻文本 | **2,811 条**可译条目（跨模块唯一英文 2,589 条 / 约 4.5 万英文词），全部通过 191 条权威术语表与富文本/占位符零报错严格校验 |
| 文本细分覆盖 | `I2Languages` 316 条（自动修正原版中文列代码 `av` -> `zh-CN`）；`Yarn Spinner` 4 大聊天项目 739 句对话 + 9 条字节码提示；场景与预制体 `TMP_Text` 1,229 条（3,708 处实例，含 21 条顶层场景路径消歧与 73 条 `prefab::` 实例化路径规则）；自定义组件 296 条（含 138 条视频字幕）；`Assembly-CSharp.dll` 硬编码文本 222 条（含 6 大音频播放脚本全部 152 条语音字幕）；动态正则 31 条 |
| 运行时 Hook 架构 | **88 个**精确 Harmony Hook（全量目标签名与 63 个反射字段对照游戏真实 `Managed/*.dll` 100% 交叉验证），内置切场景静态保活双保险与 I2 非重入防栈溢出状态机 |
| 中文字体渲染 | 自动复用游戏 `resources.assets` 内置 `NotoSansSC-Regular` 构建多图集 Dynamic SDF 回退字体并挂载至全局 `TMP_Settings` 与全部 89 种 TMP 字体，同时为旧版 `UI.Text` 挂载系统中文回退；支持 `fonts/` 外部 TTF/OTF 自定义覆盖 |
| 中文电子书 PDF | 5 页高保真矢量重排简体中文版 `RadiantPathEbook_zh.pdf`（精确 384×600 pt，完整保留无字百合封面底图、无损透明莲花 Logo、第 3 页强调句与折扣码 `IAMREADY`），在 `PDFDownloader` 与 `OpenLink.OpenEbook` 双点自动离线重定向 |
| 中文重制贴图 | **83 张**简体中文重制贴图 PNG（91 条 `textureOverrides` 映射规则），具备五级防碰撞消歧（`Scene::Path` / 分辨率 `@@WxH` / 像素哈希 `@@WxH@@hash8` / 裸名），所有贴图内解谜网址、邮箱、账号与数字线索完整无损 |
| 中文机制深度适配 | 任务栏 12 小时制中文时钟（`上午/下午 h:mm[:ss]`）；52 处动态 `[date]` 中文日期（`yyyy年M月d日`，保护纯数字密码日期）；53 条聊天解谜中文同义词与“帮助/提示”指令双语兼容；470 条解谜保护字面量；`NotepadTyper` 外部记事本 Unicode (`WM_CHAR`) 输入与非 BMP 保护；`WindowsTTS` 中文 UTF-8 朗读、SAPI5 中文选音与时长估算 |

---

## 玩家安装指南

### 前置要求

- 正版 Steam《lily's world XD》（Windows 64 位）
- **BepInEx 5.4.x（Windows x64 64 位）**——请勿下载 x86（32 位）或 BepInEx 6

### 第一步：安装 BepInEx 5 (x64)

1. 前往 BepInEx 官方发布页下载最新 `5.4.x` 64 位版本（如 `BepInEx_win_x64_5.4.23.6.zip`）：
   - 官方地址：<https://github.com/BepInEx/BepInEx/releases>
2. 在 Steam 中右键 **lily's world XD** -> **管理** -> **浏览本地文件**，打开游戏根目录（包含 `lily's world XD.exe`）。
3. 将 BepInEx 压缩包内的全部文件解压到游戏根目录，确认根目录下已存在：
   - `winhttp.dll`
   - `doorstop_config.ini`
   - `BepInEx/core/BepInEx.dll`

### 第二步：安装汉化补丁包

1. 前往本仓库 [Releases 页面](https://github.com/YukiagoTpf/lilys-world-xd-cn/releases) 下载 `LilysWorldCN-Patch-v1.0.0.zip` 并解压到任意临时文件夹。
2. 任选以下两种方式之一完成安装：

#### 方式一：一键脚本安装（推荐）

进入解压后的 `LilysWorldCN-Patch` 目录，打开 PowerShell 执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

如需手动指定游戏路径：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "<你的游戏安装目录>"
```

脚本会自动完成以下安全校验，绝不改动任何原版游戏文件：
- 校验目标目录包含 `lily's world XD.exe` 与 `lily's world XD_Data`；
- 校验 BepInEx 5 x64（`winhttp.dll` 与 `BepInEx/core/BepInEx.dll`）已正确就位；
- 依据 `MANIFEST.json` 逐文件校验全部补丁文件的 SHA-256 哈希；
- 仅将 86 个补丁文件复制到 `<游戏根目录>/BepInEx/plugins/LilysWorldCN/`；
- 若 `<游戏根目录>/BepInEx/config/BepInEx.cfg` 已存在，自动将其中的 `HideManagerGameObject = false` 安全修改为 `true`（与插件内置静态保活形成双保险）。

#### 方式二：手动复制安装

直接将解压得到的 `LilysWorldCN-Patch/BepInEx` 文件夹复制到游戏根目录（与 `lily's world XD.exe` 同级）并选择合并即可。

---

## 两级可逆卸载指南

本汉化补丁全程无损，任何时候都可完整还原原版英文，且**不会影响游戏存档**：

### 第一级：仅卸载汉化补丁（保留 BepInEx 5 框架）

- **脚本卸载**：在补丁包目录运行：
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
  ```
  如需同时清理插件配置文件，可附加 `-RemoveConfig` 参数。
- **手动卸载**：直接删除 `<游戏根目录>/BepInEx/plugins/LilysWorldCN/` 文件夹。

### 第二级：彻底恢复纯净原版（连同 BepInEx 5 一并移除）

直接删除游戏根目录中由 BepInEx 引入的 5 个顶层项目：
- `.doorstop_version`
- `changelog.txt`
- `doorstop_config.ini`
- `winhttp.dll`
- `BepInEx/` 文件夹

原版游戏文件从未被改动；如需双重确认，可在 Steam 中对该游戏执行“验证游戏文件的完整性”。

---

## 游戏内快捷键与进阶配置

插件同时兼容 Unity 新版 Input System 与旧版 Legacy Input：

| 快捷键（默认） | 说明 |
| :--- | :--- |
| `F9` | 热重载 `translations/*.json`、`fonts/`、`textures/`，并立即刷新当前场景全部文本与贴图 |
| `F10` | 将运行时采集到的未命中译文导出至 `translations/untranslated_dump.json`（需先开启 `RecordUntranslated = true`） |

- **插件配置文件**：首次启动游戏后自动生成于 `BepInEx/config/com.lilysworld.cn.localization.cfg`，可随时开关汉化（`Enabled`）、调整中文 TTS 语速与开关（`EnableChineseTtsFix`、`TtsRate`）、启用详细调试日志（`DebugLogging`）。
- **玩家自定义译文微调**：在 `BepInEx/plugins/LilysWorldCN/translations/` 下新建 `overrides.json`（格式同 `pack.json`，优先级最高），改完后在游戏内按 `F9` 即刻生效。
- **自定义外部中文字体**：将 `.ttf` 或 `.otf` 字体文件重命名为 `default.ttf` 放入 `BepInEx/plugins/LilysWorldCN/fonts/`，按 `F9` 即可替换全局默认中文回退字体。

---

## 仓库目录结构

```text
.
├── plugin/                     # BepInEx 5 C# 汉化插件源码（netstandard2.1）与 .NET 8 xUnit 测试
│   ├── LilysWorldCN.sln
│   ├── LilysWorldCN.csproj
│   ├── README.md               # 插件级技术说明与配置项详情
│   ├── src/
│   │   ├── Core/               # 无 Unity 依赖核心逻辑（查表引擎、富文本保护、时钟/日期、解谜/TTS/消歧）
│   │   ├── Plugin/             # BepInEx 入口、字体多图集管理、贴图替换、PDF 重定向与生命周期驱动
│   │   └── Patches/            # 8 个职责模块的 88 个 Harmony Hook
│   └── tests/                  # 单元测试与真实游戏 DLL MetadataLoadContext 签名交叉验证
├── tools/                      # Python 资产提取、严格校验、编译打包、合表审计与发布组装工具链
│   ├── extract_all.py          # 只读提取游戏全量待译文本（UnityPy + TypeTreeGenerator + dnfile）
│   ├── validate_translations.py# 术语表、占位符、富文本、非 BMP、保护词碰撞严格校验器
│   ├── build_pack.py           # 将翻译目录编译为运行时单文件 pack.json
│   ├── merge_and_audit.py      # 场景分片合并与跨模块术语一致性审计
│   ├── assemble_dist.py        # 组装终版补丁目录、生成安装/卸载脚本与 MANIFEST.json
│   ├── unity_reader.py         # Unity 资产与序列化读取封装
│   ├── test_tools.py           # 工具链与安装/卸载脚本端到端回归测试
│   └── requirements.txt
├── data/
│   ├── extracted/
│   │   └── summary.json        # 全量模块统计摘要（原始英文全量提取 JSON 由 .gitignore 排除，开发者本地生成）
│   └── translations/           # 全部简体中文译文源文件（含场景分片、正则、TTS 与贴图映射）
├── assets-media/
│   ├── pdf/                    # 电子书原文结构、中文译文、重制方案与 Headless PDF 构建脚本
│   └── textures/               # 全量 1,331 张贴图分级审计清单与 91 条贴图覆盖消歧表
├── docs/                       # 架构设计、逆向分析、术语表、文风规范、零盲区审计与阶段验收报告
├── CHANGELOG.md
├── CONTRIBUTING.md
├── LICENSE
└── README.md
```

> 说明：大体积构建产物与衍生二进制（`plugin/bin/`、`plugin/obj/`、`tools/.venv/`、`data/build/`、`data/extracted/*.json` 原始提取集、`assets-media/textures/out/`、`assets-media/pdf/RadiantPathEbook_zh.pdf`、`dist/`）已通过 `.gitignore` 排除。玩家请直接从 [Releases](https://github.com/YukiagoTpf/lilys-world-xd-cn/releases) 下载成品补丁包；开发者按下方流程可在本地完整复现构建。

---

## 开发者构建与验证指南

### 环境依赖

- 本地已安装正版 Steam《lily's world XD》（仅只读访问，脚本与构建过程绝不写入游戏目录）
- Python 3.10+（推荐 3.11–3.14）
- .NET SDK 8.0+

### 1. 准备 Python 环境并从正版游戏只读提取原始数据

```powershell
python -m venv tools\.venv
tools\.venv\Scripts\pip.exe install -r tools\requirements.txt

# 从本机正版游戏只读提取原始英文基线到本地 data/extracted/
tools\.venv\Scripts\python.exe tools\extract_all.py `
  --game-data "<你的游戏目录>\lily's world XD_Data"
```

### 2. 校验全部译文并编译翻译包

```powershell
# 严格模式全量校验（自动加载 docs/glossary.json 191 条规则）
tools\.venv\Scripts\python.exe tools\validate_translations.py `
  --translations-dir data\translations

# 编译 pack.json（内置前置与后置双重校验）
tools\.venv\Scripts\python.exe tools\build_pack.py `
  --out data\build\pack.json
```

### 3. 编译插件与运行全量回归测试

```powershell
# 编译 Release 单文件插件（若游戏不在默认路径，用 -p:GameManagedDir 指定）
dotnet build plugin\LilysWorldCN.sln -c Release `
  -p:GameManagedDir="<你的游戏目录>\lily's world XD_Data\Managed"

# 运行全部 C# 单元测试与真实游戏 DLL Harmony 签名验证
dotnet test plugin\tests\LilysWorldCN.Tests.csproj -c Release `
  -p:GameManagedDir="<你的游戏目录>\lily's world XD_Data\Managed"

# 运行全部 Python 工具链与 PowerShell 安装/卸载模拟回归测试
tools\.venv\Scripts\python.exe tools\test_tools.py
```

### 4. 重新构建中文 PDF 与补丁发布包（可选）

```powershell
# 生成 5 页矢量中文 PDF（需额外安装 pypdf、Pillow 及系统 Edge/Chrome）
$env:LILYS_WORLD_GAME_DIR = "<你的游戏目录>"
tools\.venv\Scripts\python.exe assets-media\pdf\build_ebook_zh.py

# 组装完整发布包到 dist/LilysWorldCN-Patch/（若本地未放置重制贴图 PNG，可加 --allow-missing-media 仅组装插件与文本）
tools\.venv\Scripts\python.exe tools\assemble_dist.py
```

---

## 问题反馈

如游玩中发现漏译、错译、排版裁切、解谜卡关或运行时异常，欢迎提交 [GitHub Issue](https://github.com/YukiagoTpf/lilys-world-xd-cn/issues)，并尽量附带以下信息以便快速定位：
1. 触发场景名称、界面截图或原文片段；
2. `<游戏根目录>/BepInEx/LogOutput.log` 日志文件；
3. 补丁版本与 BepInEx 版本号。

如需协助定位漏译文本，可在 `BepInEx/config/com.lilysworld.cn.localization.cfg` 中将 `RecordUntranslated` 改为 `true`，复现界面后按 `F10` 导出 `translations/untranslated_dump.json` 一并附上。

---

## 开源协议与版权免责声明

- **开源协议**：本仓库包含的原创插件源码（`plugin/`）、本地化提取与校验工具（`tools/`）、简体中文译文数据（`data/translations/`）及技术文档（`docs/`）基于 **MIT License** 开源，详见 [LICENSE](LICENSE)。
- **版权声明**：游戏《lily's world XD》本体及其原始程序集、美术资源、音频、剧本、角色设定与商标等一切知识产权均归原开发者 **SonderingEmily** 及发行商 **Kwalee** 所有。
- **免责声明**：本项目为独立非官方社区本地化工程，与原开发者及发行商无任何官方关联或授权关系。本仓库不分发任何游戏本体、原始加密/未加密资产包或盗版资源；请通过 Steam 等正规渠道购买并支持正版游戏。
