# 《lily's world XD》BepInEx 5 无损简体中文汉化插件架构设计

- **目标游戏**：《lily's world XD》（Unity 2022.3.62f2，Mono 后端，64 位 Windows，`netstandard2.1`）
- **插件工程**：`plugin/LilysWorldCN.csproj` -> 单文件产物 `LilysWorldCN.dll`（`BepInEx.Core 5.4.21` / HarmonyX，零外部 DLL 拷贝依赖）
- **核心原则**：不修改游戏安装目录任何原始资产文件；所有文本、字体、贴图、PDF 电子书及特殊系统交互均在运行时无损注入；保留全部解谜输入、超链接 ID 与内部路由主键的零破坏兼容性。

---

## 1. 总体架构与模块划分

插件采用“**纯 C# 核心层（无 Unity 依赖） + BepInEx/Unity 运行时层 + 细分 Harmony Hook 层**”三层架构，保证核心查找、富文本保护、中文解谜/TTS/贴图消歧算法可直接运行于 .NET 8 xUnit 单元测试，并与真实插件共享 100% 同源源码。

```mermaid
flowchart LR
    Pack["translations/pack.json + overrides.json"] --> Store["Core.TranslationStore<br/>(无锁快照 / 热重载)"]
    FontsDir["fonts/ + I2Languages内置TTF"] --> FontMgr["Plugin.FontManager<br/>(2048x2048@48pt Dynamic SDF)"]
    TexDir["textures/*.png + texture_map.json"] --> TexMgr["Plugin.TextureReplacer<br/>(五级贴图消歧)"]
    MediaDir["media/RadiantPathEbook_zh.pdf"] --> PdfMgr["Plugin.PdfRedirectManager"]

    Store --> Runtime["Plugin.TranslationRuntime"]
    FontMgr --> Runtime
    TexMgr --> Runtime
    PdfMgr --> Runtime

    Runtime --> H1["I2LocalizationPatches"]
    Runtime --> H2["YarnLocalizationPatches<br/>(Yarn / PhoneChat / SecLink)"]
    Runtime --> H3["TmpAndUiTextPatches<br/>(TMP / UI.Text / Dropdown / Enforcer)"]
    Runtime --> H4["SubtitleAndMediaPatches<br/>(Video / 6大音频脚本152条 / PhoneDialer)"]
    Runtime --> H5["QuizAndInteractivePatches<br/>(Quiz / HackAnim / Tab / TaskBar / Journal)"]
    Runtime --> H6["DllHardcodedTextPatches<br/>(RadiantPath / Objective / Clock / Date / Calc / Wifi)"]
    Runtime --> H7["SpecialMechanicsPatches<br/>(NotepadTyper / WindowsTTS / PDF / OpenLink)"]
    Runtime --> H8["TextureHookPatches<br/>(Image / RawImage / SpriteRenderer)"]
```

### 源码目录结构

- `plugin/src/Core/`（纯 C#，`LilysWorldCN.csproj` 与 `LilysWorldCN.Tests.csproj` 共享编译）
  - `TranslationPackSchema.cs`：`pack.json` / `overrides.json` Schema v1 数据模型与叠加合并逻辑（13 个标准组件桶 + `[JsonExtensionData]` 扩展桶）
  - `TextNormalizer.cs`：换行/零宽字符/弯引号/省略号规范化、跨行空白折叠、CJK 检测、纯数字/时间/URL/邮箱跳过判定
  - `RichTextProtector.cs`：严格标签栈外层富文本标签剥离与无损还原 + `<link="ID">`、`[文](url)`、`{[PARAM]}`、`{0}`、`[adminname]`、`[date]`、`[party]`/`[watermelon]`/`[alien]` 完整性校验
  - `TranslationStore.cs`：不可变快照 + `volatile` 原子热重载多级翻译引擎（含 `prefab::<Path>||<En>` 去 `(Clone)` 段边界后缀匹配）、译文反查防二次翻译循环、未译文本采样导出
  - `HookSafetyGuards.cs`：零分配重入保护门 `ReentryGate`、I2 引导状态机、字体回退 DAG 环检测、异常限流器与 `ManagedTmpSkipGuard`（精准放行 RPSA 子树静态文本与禁用态 RPSA）
  - `ClockAndDateFormatHelper.cs`：任务栏 12 小时制 `h:mm[:ss] AM/PM` O(1) 零分配中文转换与自然语言日期格式（`MMM`/`MMMM`）安全中文化（保留 `MM/dd/yyyy` 等纯数字格式）
  - `PuzzleCompatHelper.cs`：内置 30 条严格技术字面量解谜白名单（不含 `"New Tab"`/`"History"`/`"Blog"` 等 UI 词）、CJK 整词匹配修复、`"帮助"`/`"提示"` 指令兼容、NotepadTyper 非 BMP 过滤、Yarn 说话人前缀保护、SAPI5 中文选音脚本注入与 UTF-16LE `-EncodedCommand` 编码
  - `TtsTimingHelper.cs`：中英混排等效词数与朗读时长估算（根治 Watchdog 掐断）
  - `InputTextHelper.cs`：记事本字符流规范化与非 ASCII 分类
  - `ResourceRedirectHelper.cs`：贴图五级消歧解析（防同名不同分辨率/同分辨率碰撞）、字体与 PDF 路径安全解析
- `plugin/src/Plugin/`（BepInEx 5 + Unity 2022.3 运行时层）
  - `PluginInfo.cs` / `PluginConfig.cs` / `LilysWorldCNPlugin.cs`：插件入口、配置项、Additive 多场景监听（同时覆盖 `level2 Game` 与 `level4 GameDuplicate`）与新旧双 Input System 兼容热重载快捷键（`F9`/`F10`）
  - `TranslationRuntime.cs`：全局调度中心、重入保护（`EnterMutationScope`）、场景全量刷新与未译导出
  - `FontManager.cs` / `TextureReplacer.cs` / `PdfRedirectManager.cs` / `UnityHierarchyHelper.cs`
- `plugin/src/Patches/`（8 个按职责拆分的 Harmony Patch 模块，共 88 个精确目标 Hook）
- `plugin/tests/`（.NET 8 xUnit 单元测试 + `MetadataLoadContext` 真实游戏 DLL 签名与反射字段全量交叉验证）

---

## 2. 翻译包格式规范（`pack.json` Schema v1）

本规范与 `tools/build_pack.py`、`tools/validate_translations.py` 以及 `assets-media/textures/texture_audit.md` 100% 对齐。

### 运行时文件布局

```text
BepInEx/plugins/LilysWorldCN/
  LilysWorldCN.dll
  translations/
    pack.json                  # 主翻译包（最先加载，UTF-8）
    *.json                     # 可选分片包（按文件名字母序叠加，跳过 untranslated_dump.json）
    overrides.json             # 可选最高优先级覆盖包（最后加载，支持 F9 实时热重载）
  fonts/
    default.ttf / .otf         # 可选全局外部中文字体覆盖
    <OriginalFontName>.ttf     # 可选按原英文字体名定向覆盖风格字体
    font_map.json              # 可选 { "<原字体名或default>": "<字体文件名>" }
  textures/
    <TextureName>.png          # 无碰撞唯一贴图自动加载
    <TextureName>@@<W>x<H>.png # 同名不同分辨率精确消歧（如 Untitled design (12)@@241x187.png）
    <TextureName>@@<W>x<H>@@<sha256_8>.png # 同名同分辨率内容哈希消歧（如 Group 181@@1080x1946@@584dacce.png）
    texture_map.json           # 可选显式映射表（支持 Scene::Path / @@WxH / @@WxH@@hash8 / 纯名称）
  media/ (或兼容 assets/)
    RadiantPathEbook_zh.pdf    # PDFDownloader 与 OpenLink.OpenEbook 重定向目标
```

### `pack.json` 顶层字段说明

除 `meta` 外所有顶层字段均允许省略或为空集合：

```json
{
  "meta": {
    "schemaVersion": 1,
    "language": "zh-CN",
    "packVersion": "1.0.0",
    "gameVersion": "Unity 2022.3.62f2",
    "generatedAt": "2026-11-30T00:00:00Z",
    "entryCounts": {}
  },
  "i2Terms": { "<I2 Term 精确名>": "<中文译文>" },
  "yarnLines": { "<line:xxx>": "<中文译文>" },
  "yarnByProject": {
    "SeclinkChat": { "<line:xxx>": "<中文译文>" },
    "SteamChatProject": { "<line:xxx>": "<中文译文>" },
    "Phone Chat Program": { "<line:xxx>": "<中文译文>" },
    "AlexSeclink": { "<line:xxx>": "<中文译文>" }
  },
  "scenePaths": {
    "<SceneName>::<HierarchyPath>||<ExactEn>": "<中文译文>",
    "<SceneName>::<HierarchyPath>": "<中文译文>",
    "prefab::<PrefabHierarchyPath>||<ExactEn>": "<中文译文>"
  },
  "components": {
    "videoSubtitles": { "<ClipName>||<ExactEn> 或 <ExactEn>": "<中文译文>" },
    "subtitleEntries": { "<PlayerClassName>||<ExactEn> 或 <ExactEn>": "<中文译文>" },
    "quizzes": { "<ExactEn>": "<中文译文>" },
    "flavorTexts": { "<ExactEn>": "<中文译文>" },
    "consoleHack": { "<ExactEn>": "<中文译文>" },
    "emailErrors": { "<ExactEn>": "<中文译文>" },
    "dllHardcoded": { "<Class.Member>||<ExactEn> 或 <ExactEn>": "<中文译文>" },
    "notepadAndTts": { "<ExactEn>": "<中文译文>" },
    "journal": { "<ExactEn>": "<中文译文>" },
    "phoneDialer": { "<ExactEn>": "<中文译文>" },
    "notifications": { "<ExactEn>": "<中文译文>" },
    "uiMisc": { "<ExactEn>": "<中文译文>" },
    "yarnHints": { "<ExactEn>": "<中文译文>" }
  },
  "exactTexts": { "<完整原文（仅无歧义非保护长文本）>": "<中文译文>" },
  "normalizedTexts": { "<空白/标点规范化原文>": "<中文译文>" },
  "patterns": [
    { "id": "score", "regex": "^Score: (?<n>\\d+)$", "replacement": "得分：${n}", "scope": "global" }
  ],
  "protectedTexts": ["radiantlilyhan@gmail.com", "lilysworldxd", "20030325", "..."],
  "protectedPaths": ["Game::Canvas/SecretInput/*"],
  "protectedRegexes": ["^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}$"],
  "ttsOverrides": {
    "<ExactEn>": { "text": "<中文朗读文本>", "durationSeconds": 0.0, "rate": 0 }
  },
  "fontOverrides": { "<OriginalFontName 或 default>": "<fonts/下文件名>" },
  "textureOverrides": {
    "Untitled design (12)@@241x187": "Untitled_12_tab_zh.png",
    "Group 181@@1080x1946@@584dacce": "Group181_Trevor28_zh.png",
    "Game::Canvas/DatingApp/Card26/Photo": "Group181_Trevor26_zh.png"
  }
}
```

### 查找与保护优先级

1. **硬保护拦截**：`TMP_InputField`/`InputField` 用户输入组件、仅限处于激活启用态的 `RadiantPathSystemAwareness.displayText`（放行同子树静态标签如 `PopUpCanvas/IsThisYouText` 与禁用态 RPSA 如 `ScaryPopUpCanvas (1)`）、`protectedPaths`、`KnownTranslations`（O(1) 避免二次翻译）、内置 30 条严格技术字面量 + 外部 `protectedTexts`、`protectedRegexes`、纯数字/URL/邮箱字面量（组件元数据直查 `TryLookupComponentMetadata` 独立绕过，避免影响 `ChatKeyword||<en>` 映射）。
2. **数据层精确寻址**：I2 Term -> Yarn (`yarnByProject[YarnProject.name][lineId]` -> `yarnLines[lineId]`) -> 场景路径 (`Scene::Path||Text` -> `Scene::Path` -> `Path||Text` -> `Path` -> 剥离各段 `(Clone)` 后按 `/` 段边界从长到短匹配 `prefab::<Suffix>||Text` -> `prefab::<Suffix>`) -> 组件桶 (`itemKey||Text` -> `itemKey` -> `Text` -> 桶内规范化)。
3. **全局回退链**：`exactTexts` -> `normalizedTexts`（含自动由 `exactTexts` 派生的规范化索引）-> 外层空白与富文本标签严格剥离后查表再无损还原标签 -> 多行跨行空白折叠回退 -> `patterns` 正则模板。
4. **严格占位符与交互标签校验**（默认开启）：任何译文若丢失或篡改原文的 `<link="ID">`、`[文](url)` 目标、`{[PARAM]}`、`{0}`/`{name}`、`[adminname]`、`[date]`、`[party]`/`[watermelon]`/`[alien]`，在严格模式下拒绝替换以防卡关。

---

## 3. 字体回退与渲染策略

依据 `docs/reverse-findings.md` 第 2.5~2.6 节的二进制审计结论：

1. **内置源字体定位**：`NotoSansSC-Regular SDF`（`resources.assets pid=1485`）不在 `ResourceManager` 中，必须先经 `Resources.Load<LanguageSourceAsset>("I2Languages").mSource.Assets` 获取 `notoOrig`，再读取其 `sourceFontFile` 取得游戏内置的 10.56 MB 完整 `NotoSansSC-Regular` 源字体（`pid=316`）；异常时兜底系统 `Microsoft YaHei UI` / `Microsoft YaHei` / `SimHei`。
2. **高容量多图集 Dynamic SDF 构建**：原版 `notoOrig` 为 `1024x1024@90pt` 且 `m_IsMultiAtlasTexturesEnabled = false`（约百字即爆图集变方块）。插件使用内置 `pid=316` 源字体通过 `TMP_FontAsset.CreateFontAsset(sourceFont, 48, 5, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true)` 构建 `LilysWorldCN_NotoSansSC_Dynamic`（单张 2048×2048 可容 ~1200+ 汉字并自动多图集扩展），并同步开启 `notoOrig.isMultiAtlasTexturesEnabled = true`。
3. **全游戏 89 种 TMP 字体与 Shader 零报错兼容**：全游戏 89 种 `TMP_FontAsset` 全部采用 SDF Shader（84 个 `TextMeshPro/Distance Field` + 5 个 `TextMeshPro/Mobile/Distance Field`）。插件先确保 `TMP_Settings.fallbackFontAssets`（若底层 `m_fallbackFontAssets` 为 `null` 则经反射初始化）挂载中文动态回退，再遍历全部已加载 `TMP_FontAsset`、以及实时拦截 `TMP_Text.set_font` 与 `TMPFontEnforcer.ForceFont()` 补挂回退链。英文/数字仍保留原艺术字体风格，汉字经 `TMP_MaterialManager.GetFallbackMaterial` 自动克隆主材质实现零 Shader 报错并保留描边/阴影/Stencil 裁剪。
4. **修复 6 脚本 `chineseFont == null` 缺陷**：在 `TMP_Text.set_font` 拦截 `null` 赋值，并在 `AudioPlayer`、`VoicePlay`、`VoicePlayerThree`（特别修复 `level4 pid=32824` 未绑 `chineseFont`）、`VoicePlayIris`、`MeditationPlayer`、`VoiceNotePlayer`、`VideoSubtitles`、`PhoneDialer`、`Calculator` 中主动将 `null` 或旧 `notoOrig` 替换为多图集动态中文字体。
5. **旧版 `UnityEngine.UI.Text` 兼容**：当 `SimpleVideoPlayerUI.playPauseLabel`、`SimpleVideoPlayerUIScrubFix.playPauseLabel` 或预制体旧版 `UI.Text` 显示中文且原字体（如 `Arial`）缺字时，自动切换到内置 `NotoSansSC-Regular` `UnityEngine.Font`（或外部 `fonts/default.ttf`）。
6. **可选外部 `fonts/` 按风格覆盖**：支持 `fonts/default.ttf|otf` 覆盖全局中文回退，以及 `fonts/<OriginalFontName>.ttf` 或 `fonts/font_map.json` / `pack.json fontOverrides` 按原英文字体名定向指定手写/像素/黑体风格中文字体。

---

## 4. 全量 Harmony Hook 清单（共 88 个精确目标）

所有 88 个 Hook 目标均经 `GameAssemblySignatureTests` 使用 `MetadataLoadContext` 对照真实游戏 `Managed/*.dll` 100% 校验通过：

| 模块文件 | 目标类型与精确方法签名 | 拦截作用与修复项 |
| :--- | :--- | :--- |
| `I2LocalizationPatches.cs` (3) | `I2.Loc.LocalizationManager.InitializeIfNeeded()`<br>`I2.Loc.LocalizationManager.TryGetTranslation(String, String&, Boolean, Int32, Boolean, Boolean, GameObject, String, Boolean)`<br>`I2.Loc.Localize.OnLocalize(Boolean)` | 修复 `I2Languages` 中文代码 `"av"`->`"zh-CN"`；拦截全部 367 条 Term 注入 `i2Terms` 并清除 4 条原生测试脏值 `"你好"`；触发 I2 字体抓取与 `ApplyLocalizationParams` 参数保留。 |
| `YarnLocalizationPatches.cs` (11) | `Yarn.Unity.YarnProject.GetLocalization(String)`<br>`Yarn.Unity.Localization.GetLocalizedString(String)`<br>`PhoneChatDialogueHelper.ContainsAsWholeWord(String, String)`<br>`PhoneChatDialogueHelper.SetHintMessage(String)` / `SecLinkDialogue.SetHintMessage(String)`<br>`PhoneChatDialogueHelper.SetCorrectAnswers(String)` / `StripForCorrectAnswers(String)`<br>`SecLinkDialogue.SetCorrectAnswers(String)` / `StripForCorrectAnswers(String)`<br>`PhoneChatDialogueHelper.TrySubmitAnswer()` / `SecLinkDialogue.SubmitAnswer()` | 建立 `Localization -> YarnProject.name` 映射覆盖全部 739 行并保护行首 `Me:`/`Them:`/`Friend:`；修复中文无空格句子 `ContainsAsWholeWord` 分词卡关 Bug；翻译绕过字符串表的 9 条 `SetHintMessage`（优先查 `components.yarnHints`）；保留英文并追加中文同义词；兼容输入 `"帮助"`/`"提示"` 等价于 `"help"`。 |
| `TmpAndUiTextPatches.cs` (13) | `TMP_Text.set_text(String)` / `SetText(String, Boolean)` / `set_font(TMP_FontAsset)`<br>`TextMeshProUGUI.Awake()` / `OnEnable()`<br>`TextMeshPro.Awake()` / `OnEnable()`<br>`TMPFontEnforcer.ForceFont()`<br>`ButtonTextChanger.UpdateSelectedSongTitle()`<br>`TMP_Dropdown.RefreshShownValue()` / `Show()`<br>`UnityEngine.UI.Text.set_text(String)` / `OnEnable()` | 覆盖 `level1~level5`（含 `level4 GameDuplicate`）与动态实例化的全部 TMP、下拉选项与旧版 `UI.Text`；拦截 `set_font(null)`；自动跳过 `TMP_InputField`/`InputField` 用户输入，以及仅限激活启用态的 `RadiantPathSystemAwareness.displayText`（不再误伤同子树静态文本与禁用态 RPSA）。 |
| `SubtitleAndMediaPatches.cs` (11) | `VideoSubtitles.Awake()`<br>`AudioPlayer.Start()` / `VoicePlay.Start()` / `VoicePlayerThree.Start()` / `VoicePlayIris.Start()` / `MeditationPlayer.Start()` / `VoiceNotePlayer.Awake()`<br>`PhoneDialer.Start()` / `PhoneDialer.Call()`<br>`SimpleVideoPlayerUI.UpdatePlayPauseVisuals()` / `SimpleVideoPlayerUIScrubFix.UpdatePlayPauseVisuals()` | 完整覆盖视频字幕、6 大音频脚本 **152 条** C# 硬编码字幕（清除首句脏值 `"这里记"`）、`VoicePlayIris.songTitles`、`PhoneDialer` 9 条语音信箱字幕与拨错号提示（绝不改 `targetNumber`）、旧版 `UI.Text` 播放/暂停文案，并彻底修复 6 脚本 `chineseFont == null`。 |
| `QuizAndInteractivePatches.cs` (16) | `QuizManager.Awake()` / `UpdateUI()`<br>`SimpleQuizManager.Start()` / `UpdateUI()`<br>`FlavorTextTrigger_UI.OnPointerClick(PointerEventData)`<br>`PhoneObjectiveController.ShowSubtitleLocalized()`<br>`ConsoleHackAnimationLocalized.PlaySequence()`<br>`ConsoleTransferInterrupted.PlaySequence()`<br>`EmailKeywordError.CheckAndShow()`<br>`WhereDidYouFind.CheckAnswer()`<br>`FriendshipTest.Awake()`<br>`TabManager.UpdateTabName(Int32, String)`<br>`TaskBar.BuildButtons()`<br>`JournalController.Start()`<br>`SystemNotification.Awake()` / `PlayNotificationByID(String)` | 修复 `ConsoleHackAnimationLocalized`（还原两条完整命令行 + 优先查 `components.consoleHack`）与 `ConsoleTransferInterrupted`（优先按完整多行头字符串精确查表）的 `== "Chinese"` 死分支 Bug；翻译测验题干/按钮/互动提示/邮箱报错（不动 `keyword`）；为 `WhereDidYouFind` 保留英文并追加中文同义词；仅翻译标签页与任务栏显示标题（绝不改 `pageName`/`windowName`/`ID`）；为日记打字机剥离 TMP 标签。 |
| `DllHardcodedTextPatches.cs` (17) | `RadiantPathSystemAwareness.ShowSystemInfo()` / `ShowObservedMessage()`<br>`ObjectiveManager.ShowGunOverlay()` / `ReshowGunOverlayFromSave()`<br>`SecretChatMemberUpdater.ApplyMemberText(GameObject, Boolean)`<br>`ShooterScoreManager.Start()` / `Update()` / `UpdateScore()`<br>`DisplayDate.Start()` / `DisplayDateMessenger.ApplyDate(DateTime)`<br>`TaskbarClock.Refresh()`<br>`AdminNameUpdater.UpdateTextWithAdminName()` / `DateUpdater.UpdateTextWithDate()` / `FutureDateUpdater.UpdateText()`<br>`Calculator.Start()` / `OnEqualsPressed()`<br>`WifiTray.SpawnRow(String, String, UInt32, Boolean)` | 整段替换 `RadiantPathSystemAwareness` 协程杜绝 `Substring` 越界崩溃；覆盖 `"You're next."`、成员数、每帧 `Score:` 得分、中英文区域月份兼容的邮件引用头与日期、任务栏 12 小时制中文时钟（`上午`/`下午 h:mm[:ss]`，O(1) 零分配短路防闪烁）、`[date]` 自然语言日期格式中文化（`"MMMM d, yyyy"` -> `"yyyy'年'M'月'd'日'"`，严格保留 `"MM/dd/yyyy"` 等数字格式）、计算器 `"Error"`（不动 `0140`/`140` 彩蛋）、Wi-Fi 状态文案（保留 SSID）。 |
| `SpecialMechanicsPatches.cs` (13) | `NotepadTyper.Localize(ScareMessage)`<br>`WindowsTTS.RunSequence(Boolean)` / `HauntAfterQuit()` / `Speak(String, VoicePreset)` / `EstimateSeconds(VoiceLine[])` / `EstimateReadSeconds(VoiceLine[])` / `PrepareText(String)` / `CountWords(String)` / `BuildSequencePs(VoiceLine[])` / `LaunchHidden(String)` / `WriteHauntScript(VoiceLine[], Boolean, Int32)`<br>`PDFDownloader.OnDownloadButtonClick()`<br>`OpenLink.OpenEbook()` | 修复记事本中文打字并过滤非 BMP 代理对；全链路翻译 `WindowsTTS.VoiceLine.text`（确保语音、记事本 `TypeAndSpeak` 与 `haunt_line_*.txt` 全为中文）并尊重 `ttsOverrides.durationSeconds`，同时修复 `CountWords` 中文分词强杀、`WriteHauntScript` UTF-8 BOM、注入 `Language=804` 中文选音与 `LaunchHidden` `-EncodedCommand`；双点拦截 Google Drive 电子书入口直接离线打开本地中文 PDF。 |
| `TextureHookPatches.cs` (4) | `UnityEngine.UI.Image.set_sprite(Sprite)` / `OnEnable()`<br>`UnityEngine.UI.RawImage.set_texture(Texture)`<br>`UnityEngine.SpriteRenderer.set_sprite(Sprite)` | 结合场景对象过滤、自建对象 `_ownedReplacementIds` 防重入与 mip0 RGBA32 精准哈希，按五级消歧优先级（`Scene::Path` -> `name@@WxH@@hash8` -> `name@@WxH` -> 纯名称）运行时无损替换外部中文 PNG，阻止同名不同分辨率贴图误覆写。 |

---

## 5. 特殊机制适配与防错细节

1. **多场景 Additive 加载（`level2` + `level4`）**：`SceneLoadManager.LoadSceneWithGates` 以 Additive 异步加载 `GameDuplicate.unity` (`level4`)。插件在 `SceneManager.sceneLoaded` 回调中每次独立执行 I2 状态同步、字体回退补挂、全部媒体播放器空字体修复与字幕刷新、场景文本与贴图扫描。
2. **贴图五级消歧防碰撞**：
   - 解决 `media-specialist` 审计出的 10 组同名不同分辨率碰撞（如 `Untitled design (12)` 241×187 标签缩略图 vs 1024×1024 人像照）及 1 组同名同分辨率碰撞（`Group 181` 1080×1946：`584dacce` vs `0317620b`）。
   - 只要某贴图基础名存在任意 `@@WxH` 或 `@@WxH@@hash8` 规则/文件，即自动禁止回退到无尺寸限定的纯名称；像素哈希仅对声明了 `@@hash8` 前缀的贴图惰性计算一次并按 `InstanceID` 缓存（兼容 `isReadable=false` GPU 纹理）。
3. **双 Input System 热重载**：`LilysWorldCNPlugin.Update()` 优先尝试 BepInEx `KeyboardShortcut.IsDown()`，若在仅启用新版 Input System 的环境下抛出 `InvalidOperationException`，自动切换为 `UnityEngine.InputSystem.Keyboard.current` 检测，确保 `F9`/`F10` 在任意场景均稳定可用。

---

## 6. 构建与自动化验证

```powershell
# 1. 构建单文件插件与测试工程（Release）
dotnet build F:\Project\Localization\plugin\LilysWorldCN.sln -c Release

# 2. 运行全量单元测试（核心算法 + 真实游戏 DLL 签名与反射字段交叉验证）
dotnet test F:\Project\Localization\plugin\tests\LilysWorldCN.Tests.csproj -c Release --no-build
```

当前自动化测试覆盖 8 大测试类共 **88 项测试**：
- `TranslationStoreTests`（10 项）：I2/Yarn 优先级、场景路径消歧、预制体 `prefab::` 去 `(Clone)` 段边界最长后缀匹配与优先级、保护词/路径/正则拦截、规范化与外层富文本还原、严格 `<link>` 校验、`overrides.json` 目录热重载叠加、13 个标准组件桶与动态扩展桶、`ScenePaths`/`Components`/`TtsOverrides` 含 `\r`/`\r\n` 换行键归一化命中。
- `ClockAndDateFormatTests`（44 项，4 组 `[Theory]`）：任务栏 12 小时制 `h:mm[:ss] AM/PM` 中文转换、幂等 O(1) 短路与非法输入拒识；`MMMM`/`MMM` 自然语言日期格式跨区域中文化与纯数字/引号字面量格式严格保留。
- `ReentryAndCrashGuardTests`（9 项）：`ReentryGate`、`I2BootstrapState` 递归防抖、`TermCycleReentryGate`、字体回退 DAG 环检测、`PatchExceptionRateLimiter`、`ManagedTmpSkipGuard` 仅跳过激活态 `RPSA.displayText`，以及编译后 DLL PE MemberRef 检查。
- `PluginLifecycleTests`（4 项）：宿主销毁保活、延迟刷新令牌覆盖、未激活前取消重试与编译产物静态场景监听校验。
- `RichTextAndPlaceholderTests`（5 项）：嵌套标签剥离、并列同名标签保护、`<link>`/占位符校验、纯数字/URL/邮箱跳过。
- `PuzzleCompatTests`（8 项）：CJK 无空格分词修复、`"帮助"`/`"提示"` 与英文关键词扩展、Notepad 非 BMP 过滤、Yarn 说话人前缀与 Markdown `(url)` 保护、SAPI5 中文选音注入与 `-EncodedCommand`、严格技术字面量白名单保护且不误伤 UI 词、元数据直查与多行黑客头精准命中、日记打字机标签剥离。
- `SpecialHelpersTests`（5 项）：中文 TTS 等效词数与时长估算、UTF-8 Base64 命令编码、Notepad 步骤构建、资源路径安全解析、贴图同名同分辨率/不同分辨率防碰撞五级消歧。
- `GameAssemblySignatureTests`（3 项）：使用 `System.Reflection.MetadataLoadContext` 读取游戏真实只读 `Managed/*.dll`，自动验证 **`LilysWorldCN.dll` 全部 88 个 `[HarmonyPatch]` 目标签名**、**63 个关键反射/访问字段** 以及 RB-03/04/05 目标字段类型与方法签名 100% 匹配。
