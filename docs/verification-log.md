# 《lily's world XD》第一阶段独立核查与质量验收报告

- **核查角色**：独立核查与质量验收员（`verifier`）
- **验收日期**：2026-11-30
- **工作区目录**：`F:\Project\Localization`
- **只读基准目录**：`E:\SteamLibrary\steamapps\common\lily's world XD`（全程零修改）

---

## 一、整体验收结论与阶段就绪判定

**验收结论：第一阶段全部 4 项核心交付物（`reverse-analyst`、`extractor`、`plugin-dev`、`media-specialist`）及先导提交的术语表/文风规范（`terminologist` #23）均已通过独立复核与跨语言端到端联调，准予正式进入全量简体中文翻译与媒体重制阶段。**

| 成员 / 模块 | 交付物 | 初审问题 | 复核轮次 | 最终结论 |
|---|---|---|---|---|
| `reverse-analyst` | `docs/reverse-findings.md` | 18 处 DLL 类/字段/签名/默认值偏差（#13） | 2 轮（#17 闭环） | **通过** |
| `media-specialist` | `assets-media/pdf/ebook_source.json`、`ebook_plan.md`、`assets-media/textures/texture_audit.md` | 0 缺陷 | 1 轮（#14） | **通过** |
| `plugin-dev` | `plugin/`（BepInEx 5 插件与 28 项单测）、`docs/architecture.md` | 5 项联调与运行时缺陷（#19） | 2 轮（#20 闭环） | **通过** |
| `extractor` | `tools/*.py`、`data/extracted/*.json`（6 份提取源） | 保护词碰撞与校验覆盖（#19）、多行控制符校验与截断（#22）、`validate_pack` `exclude_ids` 失效（#25）、`dllHardcoded` 短串键缺失（#27） | 4 轮（#21/#24/#26/#28 闭环） | **通过** |
| `terminologist`（先导） | `docs/glossary.json`、`docs/style-guide.md` | 0 缺陷（全语料 2,742 条边界扫描 0 误报） | 1 轮（#23） | **通过** |

---

## 二、分模块独立核查证据

### 1. 逆向分析（`reverse-analyst`）

- **核查方式**：编写独立 `.NET Metadata + IL` 分析工具直读游戏 `Managed\*.dll`（`Assembly-CSharp.dll`、`Unity.TextMeshPro.dll`、`YarnSpinner.Unity.dll`），并编写只读 Unity 资产二进制流解析脚本直接抽检 `resources.assets`、`sharedassets2.assets`、`level2`、`level4`。
- **关键机制实证**：
  - `I2Languages` 资产（`resources.assets pid=1504`）：确认语言代码 `"av"` 与 4 条 `"你好"` 占位词条属实。
  - 字体资产：`NotoSansSC-Regular SDF`（`pid=1485`，Dynamic、`1024x1024`、`padding=9`、`m_IsMultiAtlasTexturesEnabled=0`、未注册至 `ResourceManager`）及内嵌 TTF（`pid=316`，`10,560,616 bytes`）完全属实；89 种 TMP 字体清单及 `level4 VoicePlayerThree pid=32824`（`enabled=1`、`chineseFont=(0,0)`）实测一致。
  - 关键场景覆写与系统交互：`PhoneDialer` 场景覆写 `"4242399559"`、`PDFDownloader` 场景覆写 `"RadiantPathIntro.pdf"`、`NotepadTyper`（`Game pid=37968` 含 Zalgo `_message` 与 4 条 `_messages`）及 `WindowsTTS`（默认 `"I can see you, {name}."`，场景 0 实例）均核实无误。
  - 硬编码音频字幕：独立扫描 IL 字符串字面量确认 6 个播放器共 **152 条**（58 + 44 + 27 + 8 + 8 + 7）与报告逐字一致。
- **缺陷闭环**：#13 指出 18 处 DLL 符号/细节偏差（含 `PhoneDialer`/`QuizManager`/`SimpleQuizManager`/`ForgotPasswordRadiant`/`WhereDidYouFind`/`UniversalLogin`/`PasswordEnter`/`PalsterUsernamePw`/`WrongPasswordOnSubmit`/`StartScreen`/`HowDidFindSystem`/`Yarn.Unity.Example`/`NotepadTyper`/`WindowsTTS`/`PDFDownloader`/`SystemNotification`/`VoiceNotePlayer`/`WifiTray`/`LocalizeManager`/`TMP_Settings.fallbackFontAssets` 只读属性/`ConsoleHackAnimationLocalized`）；作者于 #17 全部修正，自动文本校验确认残留旧错误符号 `0` 处、新正确符号全部落盘。

### 2. 全量文本提取与校验工具（`extractor`）

- **提取实跑与数据质量**：
  - 实跑 `F:\Project\Localization\tools\.venv\Scripts\python.exe F:\Project\Localization\tools\extract_all.py`（退出码 `0`）。
  - 全部 6 份产物（`i2_languages.json`、`yarn_dialogues.json`、`scene_tmp_texts.json`、`custom_components.json`、`dll_hardcoded.json`、`summary.json`）均为合法 UTF-8（无 BOM、0 处 `U+FFFD`），跨模块去重唯一待译文案 **2,511 条**（42,589 词 / 237,791 字符），覆盖 152/152 条音频字幕、739 条 Yarn 对话 + 9 条字节码 `SetHintMessage` 提示。
  - 独立复查真实场景序列化数据：确认 `WindowsTTS`（0 实例）、`FriendshipTest`（0 实例）、`PhoneObjectiveController`（`fallback=''`，走 `localizedTemplate`）、`ObjectiveManager`（9 步走 `localizedTemplate`）、`NotepadTyper`（1 实例）无有效文案漏提；抽查 `scene_tmp_texts.json` 跳过项无误排正常英文文案。
- **回归测试实跑**：
  - 命令：`F:\Project\Localization\tools\.venv\Scripts\python.exe -u F:\Project\Localization\tools\test_tools.py`
  - 结果：**19/19 全部通过（1.057s）**，涵盖数据完整性、校验规则、多行与控制符、默认术语表回退、保护词零 UI 碰撞、全区段 `validate_pack`、真实 `docs/glossary.json` `exclude_ids` 端到端打包，以及 `dllHardcoded` 短串键断言。

### 3. BepInEx 5 插件工程（`plugin-dev`）

- **构建与单测实跑**：
  - `dotnet build F:\Project\Localization\plugin\LilysWorldCN.sln -c Release --no-incremental` -> **0 警告，0 错误**。
  - `dotnet test F:\Project\Localization\plugin\tests\LilysWorldCN.Tests.csproj -c Release --no-build --verbosity normal` -> **28/28 通过（0.61s）**。
- **独立 Harmony Patch 签名全量核查**：
  - 编写基于 `System.Reflection.MetadataLoadContext` 的独立校验器，加载编译后的 `LilysWorldCN.dll` 与游戏真实 `Managed\*.dll` 逐一核对。
  - 结果：**84 个 `[HarmonyPatch]` 类、89 个 Prefix/Postfix 回调方法，目标类、方法名、参数重载、`__instance`/`__result` 类型及全部参数名/类型 100% 精确匹配，0 错误**。
- **字体回退与架构代码审查**：
  - `FontManager.cs`：已实现优先加载/修复游戏内置 `NotoSansSC-Regular SDF`（开启 `isMultiAtlasTexturesEnabled` 多图集防 1024×1024 满溢）并支持外部中文 TTF/SDF 覆盖，统一写入 `TMP_Settings.fallbackFontAssets`（通过反射安全操作列表）并为全部 89 种 TMP 字体资产及运行时 `TMP_Text` 挂载中文回退；旧版 `UI.Text` 挂载系统中文 OS 字体回退。
  - 全部 5 项缺陷（#19）于 #20 修复并完成源码逐项复核：收紧 `BuiltInProtectedTexts` 彻底消除 UI 词碰撞；补全 `ConsoleTransferInterrupted` 多行头与 `ConsoleHackAnimationLocalized` 全命令查表并去除硬编码译名；修正 `WindowsTTS` 3 处遗漏 `PrepareText` 的路径；补齐 `TextureReplacer` `IsSceneObject` 过滤、`_ownedReplacementIds` 防重入与 mip0 RGBA32 切片；修复 `ShooterScoreManager.Update` 覆写与 `DisplayDate` 中文系统区域月份解析。

### 4. PDF 电子书与贴图分级审计（`media-specialist`）

- **PDF 电子书独立核验**：
  - 直接解析 `StreamingAssets\RadiantPathEbook.pdf`：`2,523,940 bytes`、5 页、`384x600 pt`、0 可选文本、0 嵌入字体、纯 Canva 栅格图（512×800）+ 隐藏无字百合封面 `/X6`（855×1282）+ `radiantpathjustlogo`（`sharedassets2 pid=1070`，664×529 RGBA32），与 `ebook_plan.md` 100% 一致。
  - 导出原 PDF 全部 5 页高清渲染图并逐字视觉校对 `ebook_source.json` 全量 19 个文本块（729 词 / 4,191 字符、保护码 `IAMREADY`、第 3 页整句加粗标记）：**逐字 100% 吻合，0 遗漏、0 错拼**。
- **贴图审计独立核验**：
  - 复核核心 4 份 `.assets` 资产数：`sharedassets1`（42 Texture2D / 43 Sprite）、`sharedassets2`（1,056 / 918）、`sharedassets4`（85 / 85）、`resources`（148 / 28），合计 **1,331 Texture2D / 1,074 Sprite**，与 `texture_audit.md` 完全一致。
  - 逐行校验全部 **86 张 P0+P1 贴图**的名称、PathID、分辨率与压缩格式：**0 实质偏差**。
  - 复算双同名 `Group 181` 贴图底向上 mip0 RGBA32 SHA-256 哈希：`pid=414 -> 584dacce`、`pid=716 -> 0317620b`（均 `isReadable=False, mipCount=1, RGBA32`），与报告完全一致。
  - 导出 `sharedassets1` 全量 42 张、`sharedassets4` P2 全量 56 张、`sharedassets2` 可疑 P2 候选 219 张贴图拼图并逐张视觉审阅：**未发现漏检的关键含字贴图**。

### 5. 术语表与文风规范先导核查（`terminologist` #23）

- **兼容性与结构校验**：`docs/glossary.json` 为合法 UTF-8（0 处 `U+FFFD`），`validate_translations.load_glossary()` 成功加载 **191 条有效规则**，0 条非法规则，关键解谜保护词（`IAMREADY`、`4242399559`、`20030325`、`0140`、`radiantlilyhan@gmail.com` 等）与核心设定译名（`The Radiant Path -> 光耀之路`、`Holistic Living -> 全人生活` 等）齐全。
- **全语料边界扫描**：针对 5 份提取源全部 **2,742 条原文**执行交叉扫描：
  - URL / 路径 / 邮箱 / 账号手柄内术语误报：**0 处**（`Lily` 规则已正确配置 `exclude_ids: ['comp_0001', 'dll_0001', 'dll_0002', 'dll_0012']`，`Credits` 规则已正确配置 `exclude_ids: ['tmp_0839']`）。
  - 跨规则 `forbidden` 与 `zh`/`acceptable_zh` 冲突：**0 处**。
  - `docs/style-guide.md` 规范与 `docs/glossary.json` 规则完全一致。

### 6. 跨语言端到端全链路联调（Python `build_pack.py` + `docs/glossary.json` -> C# `TranslationStore`）

- **测试场景**：不禁用术语表（默认自动发现 `docs/glossary.json` 191 条规则），构造覆盖 5 大提取源 + `ttsOverrides` 的联调译文（含 Yarn 说话人前缀 + TMP 富文本 `line:488e9d08`、多行 `dll_0012` 控制台头、`ObjectiveManager` 短串 `"You're next."`、`AudioPlayer` 字幕、曾碰撞的 UI 词 `New Tab`/`History`/`Blog`/`Evelyn Tan`/`Holistic Living`），由 Python `build_pack.py` 生成真实 `pack.json`，再交由 C# `LilysWorldCN.Core.TranslationStore.LoadFromJson` 真实加载并执行全部 49 处组件调用路径的键格式审计与查表断言。
- **实测结果**：
  - `build_pack.py` 退出码 `0`：前置校验 `passed=True, checked=2691, errors=0`；后置 `validate_pack` `passed=True, errors=0, warnings=0`；`protectedTexts=470`（严格技术字面量全收录，UI 词 0 泄露）。
  - C# `TranslationStore` 加载成功（`Success=true, Warnings=0`），所有查表断言（I2、Yarn 按项目 `SeclinkChat` 与全局、`scenePaths` 精确路径、`components` 多行/短串/字幕/提示、`ttsOverrides`）及严格技术保护词隔离断言 **100% 通过**。

---

## 三、核查发现缺陷与闭环台账

| 轮次 / 编号 | 责任模块 | 精确位置与缺陷描述 | 修复提交 | 复核结果 |
|---|---|---|---|---|
| #13 | `reverse-analyst` | `docs/reverse-findings.md` 中 18 处 DLL 类名/字段名/方法签名/默认值偏差 | #17 | 已闭环 |
| #19-A | `extractor` & `plugin-dev` | `build_pack.py` 与 `PuzzleCompatHelper.BuiltInProtectedTexts` 将 `"New Tab"`/`"History"`/`"Blog"`/`"Evelyn Tan"`/`"Holistic Living"` 等 UI/自然语言词列入全局保护词，导致运行时拦截正常 UI 翻译 | #20、#21 | 已闭环 |
| #19-B | `extractor` | `validate_pack` 漏检 `scenePaths`/`yarnByProject`/`normalizedTexts`/`ttsOverrides`/`protectedTexts` 碰撞；CLI 默认未回退查找 `docs/glossary.json` | #21 | 已闭环 |
| #19-C | `plugin-dev` | `ConsoleTransferInterrupted` 多行头键失配、`ConsoleHackAnimationLocalized` 漏命令与硬编码译名；`WindowsTTS` 3 处绕过 `PrepareText`；`TextureReplacer` 缺 `IsSceneObject`/防重入/mip0 切片；`ShooterScoreManager.Update` 覆写与 `DisplayDate` 中文月份解析 | #20 | 已闭环 |
| #22 | `extractor` | `validate_translations.py` L255 曾误写 `c not in (9, 10, 13)`（字符与整数比较），导致所有含 `\n`/`\r`/`\t` 的多行译文报 `control_chars` 错误；`build_pack.py` 报错截断前未先过滤 `ERROR` | #24 | 已闭环 |
| #25 | `extractor` | `validate_pack` 以截断原文作为 `entry_id`，导致 `docs/glossary.json` 的 `exclude_ids`（`dll_0001`/`dll_0002`/`dll_0012`/`comp_0001`/`tmp_0839`）在后置打包校验全部失效并中止打包 | #26 | 已闭环 |
| #27 | `extractor` | `build_pack.py` L369-372 对作用域隔离桶 `components.dllHardcoded` 误用 `is_safe_for_global_exact`，导致 `"You're next."`/`"2 members"`/`"3 members"`/`"Score: "`/`"<b>LOCAL TIME:</b> "` 等 12 条短串未写入桶内键，C# `DllHardcodedTextPatches` 查表 100% 漏命 | #28 | 已闭环 |

---

## 四、未验证项清单（实机部署阶段必测）

> 以下项目均依赖将编译后的 `LilysWorldCN.dll`、正式中文 `pack.json`、重制贴图与重制 PDF 部署到含 BepInEx 5 的真实 Steam 游戏进程中运行，当前阶段**未验证**，须在全量翻译与媒体重制完成后列入实机回归验收：

1. **游戏内中文字体渲染与排版（未验证）**：BepInEx 5 注入启动、内置 `NotoSansSC-Regular SDF` 动态多图集扩容与 89 种 TMP 字体（含 Outline/Underlay/Glow/像素字效果）及旧版 `UI.Text` 实际显示是否零方块、无裁切溢出。
2. **D3D11 贴图运行时像素哈希一致性（未验证）**：`TextureReplacer` 通过 `Graphics.Blit` 读取 `isReadable=False` 贴图（特别是同名双 `Group 181`：`pid=414`/`pid=716`）并计算底向上 mip0 RGBA32 SHA-256 哈希，确认与离线 `UnityPy` 哈希一致且无垂直翻转或色彩空间偏差。
3. **记事本 Unicode 输入（未验证）**：`NotepadTyper` 补丁通过 `WM_CHAR` 向真实 Windows `notepad.exe` 窗口逐字发送中文（含 Windows 11 新版多标签记事本窗口句柄查找与非 BMP 拦截）。
4. **Windows SAPI5 中文 TTS 播报与降级（未验证）**：系统安装/未安装中文 SAPI5 语音包两种环境下，`WindowsTTS` 实际发声、防弹窗与时长估算是否正常。
5. **PDF 重定向与外链打开（未验证）**：`PDFDownloader` 触发 `RadiantPathIntro.pdf` 时，是否准确打开重制版中文 PDF 且不破坏游戏目录只读结构。
6. **全流程解谜与结局实机回归（未验证）**：完整通关核查邮箱登录、密码门、电话拨号（`4242399559`）、隐藏标签（`404Tab`）、折扣码（`IAMREADY`）、Palster/Seclink 聊天与多结局触发无任何软锁。


---

## 五、第二阶段「全量文本层与完整版 `pack.json` 插件实载」独立验收（#66 -> #70）

- **验收日期**：2026-11-30
- **验收结论**：**通过**。全游戏 5 大文本模块（2,691/2,691 全覆盖）、27 条动态正则、7 条 TTS 覆盖与 53 条 `ChatKeyword||` 中文同义词均已通过严格模式全量校验、完整版 `pack.json` 编译以及真实 C# `LilysWorldCN.Core.TranslationStore` 全量 2,691 条 + 3,429 处场景实例逐条压测（**0 ERROR、0 运行时真实漏命**）。

### 1. 严格模式校验与编译复测

- **全量严格校验**（无 `--allow-partial`，启用真实 `docs/glossary.json` 191 条规则）：
  - 命令：`F:\Project\Localization\tools\.venv\Scripts\python.exe -u F:\Project\Localization\tools\validate_translations.py --translations-dir F:\Project\Localization\data\translations`
  - 结果：**`passed=True checked=2691 errors=0 warnings=3 glossary_rules=191`**（exit code `0`；3 条 WARNING 均为非密码解谜词 `blog`/`History` 的预期 `puzzle_clue_review`）。
- **完整版 `pack.json` 编译与后置校验**：
  - 命令：`F:\Project\Localization\tools\.venv\Scripts\python.exe -u F:\Project\Localization\tools\build_pack.py --out F:\Project\Localization\data\build\pack.json`
  - 规模：`i2Terms=316`、`yarnLines=739`、`yarnByProject=739`、`scenePaths=1037`、`components=882`、`exactTexts=1419`、`normalizedTexts=341`、`patterns=27`、`protectedTexts=470`、`protectedRegexes=3`、`ttsOverrides=7`。
  - 后置校验：`passed=True errors=0 warnings=21`（全部 21 条 WARNING 逐条复核均为刻意保留原文的英文歌名/专辑名/艺人名、诱饵 Wi-Fi 名 `FBI Surveillance Van 4` 及 `@irislovesdogs` 连刷账号，**0 处真实漏译**）。
- **跨模块与分片一致性**：
  - `data/translations/_parts/scene_tmp_part1.json`（555）+ `part2.json`（554）与 `data/translations/scene_tmp_texts.json`（1,109）逐条比对 **0 差异**，`by_scene_path` 11/11 完全一致。
  - `data/build/cross_module_diff.json` 需统一项 0 残留（仅余 4 组经语境核实的合理保留项：`line:d894f6b1` 问全名、`History` 三语境、`Recovered\nFiles` 桌面图标换行、`Seekle`/`seekle` 大小写保留）。
- **工具与插件双端回归**：
  - `test_tools.py`：**20/20 通过（1.169s）**。
  - `dotnet build F:\Project\Localization\plugin\LilysWorldCN.sln -c Release --no-incremental`：**0 警告 0 错误**。
  - `dotnet test F:\Project\Localization\plugin\tests\LilysWorldCN.Tests.csproj -c Release --no-build`：**29/29 通过（0.59s）**。
  - 独立 `MetadataLoadContext` Harmony 签名复核：**84 个 `[HarmonyPatch]` 类 / 89 个回调，0 错误**。

### 2. 真实 C# `TranslationStore` 完整版 `pack.json` 全量压测

- **加载校验**：`LoadFromJson(pack.json)` -> **`Success=True, Errors=0, Warnings=0`**（`I2=316, Yarn=1478, ScenePaths=1037, Components=882, Exact=1419, Patterns=27, Protected=471`）；全量键 `\r` 计数：`scenePaths=0, components=0, exactTexts=0, normalizedTexts=0, ttsOverrides=0, i2Terms=0`。
- **全量逐条查表结果**：
  - `I2Terms`：**316/316 精确命中**（51 条免译项如 URL 已按预期跳过），0 漏命。
  - `YarnLines` + `YarnHints`：**739/739 对话精确命中 + 9/9 字节码提示精确命中**，0 漏命。
  - `SceneTMP`（全量 1,109 条 / 3,429 处真实场景实例）：首现命中 1,076（32 条 `keep_original`/原文相同、1 条保护跳过 `tmp_0796: throwawayyy23940`）、全实例命中 3,308/3,429，**`REAL_MISS_OR_SAFETY_DROP=0`**；全部 **11/11 `by_scene_path` 歧义消解覆写**精确命中预期译文。
  - `CustomComponents`（296 条，含 138 条视频字幕）：命中 281、免译/保护 15，**`REAL_MISS_OR_SAFETY_DROP=0`**。
  - `DllHardcoded`（222 条，含 152 条语音字幕、完整多行 `dll_0012` 控制台头、`ObjectiveManager` `"You're next."`、`ShooterScoreManager` `"Score: "`、`SecretChatMemberUpdater` `"2 members"`/`"3 members"`）：命中 217、免译/保护 5，**`REAL_MISS_OR_SAFETY_DROP=0`**。
  - `ChatKeyword||` 中文同义词：**53/53 精确命中 `BucketDllHardcoded` 元数据查表**（与 `YarnLocalizationPatches.cs` L298-301 完全对齐）。
  - 27 条动态正则：构造 **28/28 实测样本全通过**（含中文名 `亚历克斯 is typing...`、得分、成员数、12 月份日期、邮件引用头、系统监控行）。
  - 7 条 `ttsOverrides`：**7/7 精确命中**，全为 BMP 安全字符且 `durationSeconds > 0`、`rate ∈ [-10, 10]`。
  - 保护词边界：全部核心解谜字面量（`radiantlilyhan@gmail.com`、`20030325`、`4242399559`、`0140`、`Password123`、`404Tab`、`IAMREADY`、`FTANS`、`secretletter`、`LH-2834`、`CA-1947`、`ETAN8` 等）`IsProtectedText=true`；全部正常 UI/短串（`New Tab`/`History`/`Blog`/`Settings`/`Email`/`Evelyn Tan`/`Holistic Living`/`You're next.`/`Score: ` 等）`IsProtectedText=false`。

### 3. 高危解谜条目专项抽检

- **博客 `<sprite>` 字母密码（`alien`=b、`party`=o、`watermelon`=k -> `book`）**：核检 `i2_languages.json` 全部 8 处含密码精灵条目（含 `My favorite` `alien+party+party+watermelon` 与 7 处正文线索）及 `scene_tmp_texts.json` 精灵条目（`tmp_0864`）：**所有 `<sprite name="...">` 标签 100% 完整保留**，正文采用中文语义+括注原词嵌精灵（如 `上学（sch<sprite name="party">ol）`、`写博客（<sprite name="alien">log）`、`初吻（<sprite name="watermelon">iss）`），完整保持解谜可推理性。
- **8 首 `RED DRESS` 藏头歌单（-> `20030325`）**：全部 8 首曲目（`Reading This` / `Everything` / `Dancing On My Own` / `Dear Mama` / `Running Down a Dream` / `Elephant` / `Someday` / `Style`）**100% 原文保留**。
- **6 组括注英文人名线索**：`Evelyn Tan`（6 处档案/列表括注英文）、`Faustine Leigh`（1/1）、`Curtis Atherton`（1/1）、`Lily Han`（关键档案/列表 2 处括注）、`Mei Han`（关键档案 1 处括注）、`Peri Tan`（1/1）、`Ben Tan`（1/1）全部到位。
- **特殊运行时约束**：全库 2,691 条译文及 7 条 `ttsOverrides` 检出 **0 处非 BMP 字符/彩色 Emoji**；`JournalController` 3 段日记（`comp_0016`–`comp_0018`）检出 **0 处 TMP 富文本标签**；全部 `<link="ID">`、占位符与 Yarn 行首 `Me:`/`Them:`/`Friend:` 100% 完好。

### 4. 第二阶段文本层缺陷闭环补充

| 轮次 / 编号 | 责任模块 | 精确位置与缺陷描述 | 修复提交 | 复核结果 |
|---|---|---|---|---|
| #68 | `extractor` & `plugin-dev` | `build_pack.py` 未对 `scenePaths`/`components` 等键做 `\r`/`\r\n -> \n` 归一化，且 `TranslationStore.cs` 加载 `ScenePaths`/`Components`/`TtsOverrides` 时亦未归一化键，导致 `tmp_0816`（小游戏通关页 `\r<link="hosty.com/radiantpath/radiant-retreat">...Yes...`）在运行时 100% 漏命，并波及 5 个含 `\r` 的 `components` 键 | #69、#70 | 已双端闭环（`pack.json` 0 处 `\r` 键，全量 3,429 实例 0 漏命，双端回归全通过） |

### 5. 当前仍未验证项

- **第二阶段媒体层（待提测，未验证）**：中文电子书 `RadiantPathEbook_zh.pdf` 与 86 张 P0+P1 汉化贴图及 `texture_overrides.json` 尚待 `media-specialist` 交付后核查。
- **实机运行层（未验证）**：见第四节实机必测清单（BepInEx 5 实机注入、89 种 TMP 字体渲染、D3D11 纹理哈希、`NotepadTyper` `WM_CHAR`、`WindowsTTS` SAPI5、`PDFDownloader` 重定向、全流程通关回归）。


---

## 六、第二阶段媒体层与终版 `dist/LilysWorldCN-Patch/` 发布包总验收（#75 -> #81）

- **验收日期**：2026-11-30
- **总验收结论**：**全部通过（项目全链路离线验收闭环，可正式向用户交付 `F:\Project\Localization\dist\LilysWorldCN-Patch\`）**。全流程累计经历 7 轮缺陷捕获与闭环（#13、#19、#22、#25、#27、#68、#79），当前 0 未闭环缺陷；只读游戏目录 `E:\SteamLibrary\steamapps\common\lily's world XD` 全程零写入、零改动。

### 1. 中文电子书 PDF 独立核查（`RadiantPathEbook_zh.pdf`）

- **规格与二进制核验**：文件大小 `2,833,954 bytes`，5 页 `MediaBox` 逐页实测精确为 `[0 0 384 600]`（与原版完全一致），含可提取中文矢量文本层。
- **逐页视觉复检**：通过 `read_file` 直接渲染审阅全部 5 页——封面（无字高清百合底图 `/X6` + 无损透明莲花 + `免费 光耀之路 入门课程`）、第 2 页（第一课）、第 3 页（第二课，加粗名言“**即使在最明亮的日子里，也总有一道阴影如影随形。**”准确无误）、第 4 页（第三课）、第 5 页（第四课，专属优惠码 **`IAMREADY`** 醒目清晰）均零溢出、零裁切、零缺字方块；术语表审校（`terminologist` #77）19/19 段 `0 ERROR`。
- **插件重定向联调**：C# `ResourceRedirectHelper.ResolveRedirectedPdfPath("dist/.../media", "RadiantPathIntro.pdf", "RadiantPathEbook_zh.pdf")` 精确命中 `BepInEx\plugins\LilysWorldCN\media\RadiantPathEbook_zh.pdf`。

### 2. 83 张中文重制贴图与 91 条 `textureOverrides` 独立核查

- **资产尺寸与透明通道**：
  - 91 条映射规则 -> `out/` 全部 83 张唯一 PNG（覆盖 66 张 P0 + 17 张 P1；另 3 张仅含品牌词 `Palster` 的 P1 按 `docs/glossary.json` `keep_original=true` 保留原图），0 缺失、0 孤儿文件。
  - 91/91 条规则的 PNG 像素宽高与游戏真实 `.assets` `Texture2D` **100% 精确一致（0 偏差）**。
  - 5 张透明贴图（`WelcomeLily`、`The Radiant Path_SSa-R00a_Mil`、`Logo Yoga minimalista dorado 1`、`blair witch vhs1 1`、`final mp3`）均实测为 `RGBA` 模式且包含完整透明像素（`alpha_min=0, alpha_max=255`）。
- **多级消歧与跨包碰撞审计**：
  - 8 条 `Group 181` Level-1 精确路径键（`Scene::HierarchyPath@@Group 181`）经真实 `level2`（`Game`）与 `level4`（`GameDuplicate`）二进制 `PPtr` 反查 **8/8 精确命中对应哈希（`584dacce` 特雷弗 28 / `0317620b` 特雷弗 26），0 多余**。
  - 全量扫描 66 条裸名规则对照游戏全部 `.assets` 时，捕获 **1 处跨包同名误覆写 Bug（#79）**：`sharedassets2.assets pid=668`（`646×836`）实为艾瑞丝画室作画的无字照片，原裸名 `"Group 1000007288"` 会误将 `1441×2048` 的招募海报覆写到照片上；经 `media-specialist`（#80）重命名为 `Group 1000007288@@1441x2048.png` 并由 `extractor`（#81）重打包后复测：全 `.assets` 裸名碰撞归零（**0/65**），真实 C# `ResourceRedirectHelper.ResolveTextureFilePathDisambiguated` 实证 `(Group 1000007288, 646×836)` 返回 `NULL`（安全保护照片）、`(Group 1000007288, 1441×2048)` 精确命中 `Group 1000007288@@1441x2048.png`。
- **全量视觉审核**：生成 6 张总览拼图逐张复检全部 83 张 PNG，并对 8 张最高危解谜贴图（`1dd2c768...`、`prescription correct age`、`business card paper`、`letter secret message FINAL FINAL`、`s3`、`s4`、`s5`、`Yes, it’s true...`）执行全分辨率人工细查，确认所有激活码（`ETAN8`）、网址（`findthisiris.com`、`oberonplasticsurgery.com`、`theradiantpath.com`、`seclink.com/`、`lifeaftercults.com`）、邮箱（`radiantlilyhan@hotmail.com`、`lilypad088@hotmail.com`、`melaniegreenwork@gmail...`）、密词（`secretletter`）、电话（`(424) 239-9559`、`(805) 806-9860`）、数字线索（`0140`、`2834`、`35.739-284`、`04/08/1968`）及双版本招募海报/讣告细节均 100% 准确无损、无文字溢出或残影。

### 3. 终版发布包 `F:\Project\Localization\dist\LilysWorldCN-Patch\` 完整性与安装脚本验收

- **清单与字节一致性**：`MANIFEST.json` 所列全部 **89/89 个文件**（总计 `77,984,329 bytes`，含插件 DLL、终版 `pack.json`、83 张 PNG、中文 PDF、`install.ps1`、`uninstall.ps1`、`安装与使用说明.md`）独立复算大小与 SHA-256 **100% 匹配（0 缺失、0 篡改、0 未登记多余文件）**；`dist` 内 `LilysWorldCN.dll`（149,504 bytes）与 `pack.json`（1,265,734 bytes）分别与 `plugin/bin/Release/LilysWorldCN.dll` 和 `data/build/pack.json` 逐字节一致。
- **终版 `dist/.../pack.json` 全量 C# 实载复测**：
  - `TranslationStore.LoadFromJson` -> **`Success=True, Errors=0, Warnings=0`**（`I2=316, Yarn=1478, ScenePaths=1037, Components=882, Exact=1419, Patterns=27, Protected=471, TextureOverrides=91`）；全量 2,691 条逐条查表 **`REAL_MISS_OR_SAFETY_DROP=0`**。
  - `ResourceRedirectHelper` 消歧索引（11 组尺寸消歧基名 + 1 组哈希前缀 `Group 181@@1080x1946`）与 PDF 路径解析全部断言通过。
- **安装/卸载脚本与回归测试**：
  - 逐行审查 `install.ps1`、`uninstall.ps1` 与 `安装与使用说明.md`：包含严格路径防越界守卫（仅操作 `<GameDir>\BepInEx\plugins\LilysWorldCN\`）、BepInEx 5 x64 缺失拦截指引、全量 SHA-256 校验、交互确认，绝不触碰 `lily's world XD_Data`。
  - `tools/test_tools.py` 实跑：**24/24 PASS（24.367s，含 PowerShell 5.1 模拟安装/缺 BepInEx 拦截/哈希篡改拦截/卸载端到端测试）**。
  - 只读游戏目录核验：`E:\SteamLibrary\steamapps\common\lily's world XD` 时间戳与文件列表零变化。

### 4. 媒体与发布阶段缺陷闭环补充

| 轮次 / 编号 | 责任模块 | 精确位置与缺陷描述 | 修复提交 | 复核结果 |
|---|---|---|---|---|
| #79 | `media-specialist` & `extractor` | `assets-media/textures/texture_overrides.json` L29 对 `Group 1000007288` 使用裸名映射，导致与 `sharedassets2.assets pid=668`（`646×836` 艾瑞丝画室照片）发生跨包同名碰撞，真实 C# `ResourceRedirectHelper` 实测会误用 `1441×2048` 招募海报覆盖照片 | #80、#81 | 已闭环（改用 `Group 1000007288@@1441x2048`，C# 复测 `646×836` 返回 `NULL` 保护、全资产裸名碰撞 0 处、`dist/` 与 `MANIFEST.json` 刷新通过） |

### 5. 最终遗留未验证项（需用户在实机部署 BepInEx 5 启动游戏后验证）

以下实机运行项因当前处于离线只读环境，**均未验证**，请用户在按 `安装与使用说明.md` 安装 BepInEx 5 x64 并部署 `dist/LilysWorldCN-Patch/` 后重点实测：
1. **游戏内中文字体与 89 种 TMP / `UI.Text` 渲染排版（未验证）**；
2. **D3D11 下 `TextureReplacer` 对 `isReadable=False` 纹理的 `Graphics.Blit` 哈希与替换渲染效果（未验证）**；
3. **`NotepadTyper` `WM_CHAR` 真实 Windows 记事本中文打字输出（未验证）**；
4. **`WindowsTTS` 中文 SAPI5 语音包播报及无中文语音包降级表现（未验证）**；
5. **`PDFDownloader` 点击触发 `Process.Start` 打开中文电子书 `RadiantPathEbook_zh.pdf`（未验证）**；
6. **全流程解谜机制与多结局实机通关回归（未验证）**。


---

## 七、第三阶段「零盲区审计漏翻闭环、端到端 C# 实载复验与终版无损重部署」总验收（#96 -> #102）

- **核查角色**：最终合包、部署与端到端复验员（`qa-recheck`）
- **验收日期**：2026-11-30
- **总验收结论**：**全部通过**。外部零盲区覆盖率审计（`docs/claude-coverage-audit.md` / `docs/claude-missing-items.json`）定位的 **RB-01 至 RB-05** 已由 `gap-translator`（#102）与 `plugin-fixer`（#101）彻底修复；终版补丁包已重新组装并通过全量真实 C# `TranslationStore` 实载压测（**0 ERROR、0 漏命**），并已无损重新部署至游戏目录（86/86 文件 SHA-256 100% 一致、原版 4 核心文件零改动）。

### 1. 终版发布包重组装与双端测试回归

- **发布包组装**：运行 `tools/assemble_dist.py` 重建 `F:\Project\Localization\dist\LilysWorldCN-Patch\`，产出 **`89` 个清单文件**（含 `86` 个插件部署文件及 `install.ps1`、`uninstall.ps1`、`安装与使用说明.md`），总大小 **`78,087,760 bytes`**；独立复算 `MANIFEST.json` 全部 **89/89 文件大小与 SHA-256 100% 匹配（0 缺失、0 篡改）**。
- **核心产物指纹**（与构建源产物逐字节一致）：
  - `LilysWorldCN.dll`：`179,712 bytes`，SHA-256 `49820A636F8C3854E55F6F2359B3C9C63633E98A8F404BA5DD97A372D68EB95E`
  - `pack.json`：`1,335,789 bytes`，SHA-256 `5B0B3F089A9F47D26B02D8FD8A1D46D193681F72B2E271A5C68408016D4B4F6C`
  - 词条规模：`i2Terms=316`、`yarnLines=739`、`yarnByProject=739`、`scenePaths=1,104`（含 `prefab::` 73 条、不可达 `*.assets::` 脏键 **`0` 条**）、`components=882`、`exactTexts=1,515`、`normalizedTexts=368`、`patterns=31`（含 4 条任务栏 AM/PM 时钟动态正则）、`protectedTexts=470`、`protectedRegexes=3`、`ttsOverrides=7`、`textureOverrides=91`（83 张 PNG）+ 中文 PDF；全表 `\r` 键 `0` 处、非 BMP 字符 `0` 处。
- **严格校验与双端回归**：
  - `tools/validate_translations.py`（严格模式，含 191 条 `docs/glossary.json`）：**`passed=True checked=2811 errors=0 warnings=3`**（3 条 WARNING 均为 `blog`/`History` 预期 `puzzle_clue_review`）。
  - `tools/test_tools.py`：**27/27 PASS（27.434s）**，涵盖 RB-01/RB-02/RB-04 回归测试与 PowerShell 5.1 安装/卸载端到端测试。
  - `dotnet test F:\Project\Localization\plugin\tests\LilysWorldCN.Tests.csproj -c Release`：**88/88 PASS（0.48s，0 警告 0 错误）**，含 88/88 HarmonyPatch 目标签名与 63/63 反射字段对照真实游戏 `Managed/*.dll` 100% 匹配。

### 2. 针对 `docs/claude-missing-items.json` 的真实 C# 编译产物端到端实载复验

直接引用 `dist\LilysWorldCN-Patch\BepInEx\plugins\LilysWorldCN\LilysWorldCN.dll` 加载 `dist\...\translations\pack.json`，实测结果如下：

- **翻译包实载**：`TranslationStore.LoadFromJson` -> **`Success=True, Errors=0, Warnings=0`**（`I2=316, Yarn=1478, ScenePaths=1104, Components=882, Exact=1515, Normalized=1775, Patterns=31, Protected=471`）。
- **RB-01（86 条 `scene_text_disabled_i2_localize` / 202 个节点）**：**86/86 全部合规闭环（`unexpectedMiss=0, nodesFailed=0`）**——其中 **79 条**直接命中中文译文，**3 条**真实作曲者署名（`Nicholas Venuti`、`Casey Edwards, Ali Edwards`、`David McKee (ViRiX Dreamcore)`）显式标记 `keep_original: true`，**4 条**合规纯文件名（`seraphine_truth.zip`、`ovfuim.txt`、`ArtShowInvite.png`、`FinalPiece.png`）按 `pure_filename` 保持原名。
- **RB-02（31 条 `prefab_scenepath_key_unreachable` / 68 个节点）**：逐条模拟实例化后的 `Game::Canvases/RuntimeHost/DynamicContainer/<Root>(Clone)/...` 与嵌套 `GameDuplicate::.../<Root>(Clone)/<Child>(Clone)/...` 路径压测：**31/31 条目、68/68 单层 `(Clone)` 节点、68/68 多层 `(Clone)` 节点与 31/31 `exactTexts` 兜底 100% 双保险命中中文**（0 漏命）。
- **RB-03（2 条 `skipped_by_ShouldSkipManagedTmp_rpsa` + 守卫逻辑）**：`ManagedTmpSkipGuard.ShouldSkip` 4/4 断言通过（仅跳过激活态 `rpsa.displayText` 与 `InputField` 输入正文）；`PopUpCanvas/PopUpParent/BeigeBG/IsThisYouText`（`see you soon :)` -> `很快再见 :)`）与禁用态 `ScaryPopUpCanvas (1)/ScaryPopUpParent/BeigeBG/Text (TMP)`（`THIS IS THE RADIANT PATH` -> `这就是光耀之路`）**2/2 精确命中**。
- **RB-04（任务栏 12 小时制时钟 AM/PM）**：7 组实测样本（`8:15 PM`、`12:00 AM`、`3:42 PM`、`9:05 AM`、`8:15:09 AM`、`11:59:59 PM`、`1:00 AM`）经 `ClockAndDateFormatHelper.TryFormatChineseClock` 与 `TranslationStore`（`patterns.json`）**7/7 双通道输出一致**（`上午/下午 h:mm[:ss]`），已中文化文本（`下午 8:15`）与 24 小时制（`20:15`）安全短路返回 `false`。
- **RB-05（动态 `[date]` 格式中文化）**：`ClockAndDateFormatHelper.TryLocalizeDateFormat("MMMM d, yyyy")` 转为 `"yyyy'年'M'月'd'日'"`（输出 `2026年11月30日`），严格放行紧凑数字/密码格式（`MM/dd/yyyy`、`yyyyMMdd`）及已中文化格式。
- **全量 2,811 条回归与术语/解谜完整性**：
  - `I2Languages` **316/316**、`YarnDialogues` **739/739 对话 + 9/9 提示**、`SceneTMP` **1,229 条**（1,191 命中 + 38 免译/保护，0 真实漏命）/ **3,708 处实例**（3,582 命中 + 126 免译/保护，0 真实漏命）+ **21/21 顶层 `by_scene_path` 场景路径消歧**（含 `CultWebsite` `Email`->`电子邮箱`、`Next`->`下一步` 与测验 `Next`->`下一题` 精准区分）、`CustomComponents` **296 条**（281 命中 + 15 免译/保护，0 漏命）、`DllHardcoded` **222 条**（217 命中 + 5 免译/保护，0 漏命）、`ttsOverrides` **7/7**、`ChatKeyword||` **53/53**、`textureOverrides` **91 条**（`Group 1000007288` `646×836` 照片保护返回 `NULL`、`1441×2048` 招募海报精确命中）与 PDF 重定向 **0 失败**。
  - `_parts/scene_tmp_part1~3.json`（1,229 条）与合表 **0 差异**；跨模块术语 **0 冲突**；新增 120 条（`tmp_1110..tmp_1229`）中全部 `<sprite name="...">` 解谜字符（如 `tmp_1163`）、`teleportation` 线索（`tmp_1141`）及保护词边界（`IAMREADY`/`4242399559`/`20030325`/`0140`/`ETAN8` 等）100% 完好。
- **审计清单其余非漏翻项说明**：`scene_text_not_in_pack`（1 条：`Holes.png`）与 `i2_term_present_but_not_packed`（7 条：`Notes.txt`/`3-4.txt` 等日记文件名）均为纯文件名；`texture_with_english_text`（12 张）均为 P2 远景/摄影背景图或克罗地亚语素材图，按规范保持原样。

### 3. 无损重部署与原版完整性核验

- **部署执行**：运行 `powershell -ExecutionPolicy Bypass -File "F:\Project\Localization\dist\LilysWorldCN-Patch\install.ps1" -GameDir "E:\SteamLibrary\steamapps\common\lily's world XD" -Force`（退出码 `0`，成功部署 86 个补丁文件）。
- **已部署目录核验**：独立复算 `E:\SteamLibrary\steamapps\common\lily's world XD\BepInEx\plugins\LilysWorldCN\` 下全部 **86/86 补丁文件**字节大小与 SHA-256，与 `dist\LilysWorldCN-Patch\` **100% 一致**，目录内 **0 个未登记/残留多余文件**。
- **BepInEx 配置核验**：`BepInEx\config\BepInEx.cfg` `[Chainloader]` 保持 `HideManagerGameObject = true`。
- **游戏原版无损核验**：对照 `F:\Project\Localization\dist\install_manifest.json` 独立复算原版 4 个核心文件 SHA-256 **4/4 100% 一致**：
  - `lily's world XD.exe`（`900,680 bytes`，`8ffabc052b5927237f99e51917335c614ccc4380ca6f7495907dbad1989d1941`）
  - `UnityPlayer.dll`（`31,100,840 bytes`，`a8dcc8f6f4cbee3da56552a4adbe56724228a0efcc2fcd737b516933f0418081`）
  - `lily's world XD_Data/resources.assets`（`35,022,184 bytes`，`fe63ff12688dab74a5d3173dbbe49eb58b39f1b3fd44a5ab16a8686e054a868d`）
  - `lily's world XD_Data/Managed/Assembly-CSharp.dll`（`2,363,904 bytes`，`d38da087e123ec5f636f12f1f8b5039828c7d0386dab69ecac72e6ba5da19657`）
- **可逆还原验证**：实跑 `F:\Project\Localization\dist\restore_vanilla.ps1 -GameDir "E:\SteamLibrary\steamapps\common\lily's world XD" -WhatIf -VerifyBaseline`（退出码 `0`），白名单精确识别 5 项顶层新增（`.doorstop_version`、`changelog.txt`、`doorstop_config.ini`、`winhttp.dll`、`BepInEx`）且 4 核心原版基线哈希 100% 一致。

### 4. 实机待验证项（未验证）

本次复验为离线全量编译实载与部署核验，未启动 Steam 游戏进程，以下实机界面表现需用户在游戏内重启确认（**未验证**）：
1. 新增补翻页面实机排版：一进桌面 `OpeningCanvas` 光敏癫痫警告弹窗、`SeziureWarningCanvas`、设置窗口 `Resolution`/`Music Volume`、GirlsOnly 星座/测验预制体页、邮件/Palster/博客/日记长文渲染与换行；
2. 动态运行时 Hook 实机表现：任务栏右下角中文时钟（`上午/下午 h:mm`）、52 处动态 `[date]` 中文日期（`yyyy年M月d日`）及 `PopUpCanvas`/`ScaryPopUpCanvas (1)` 弹窗文本；
3. 前述第四节/第六节所列 89 种 TMP 字体渲染、D3D11 贴图哈希、`NotepadTyper` 中文输入、`WindowsTTS` 语音播报、`PDFDownloader` 电子书跳转与全流程解谜通关回归。
