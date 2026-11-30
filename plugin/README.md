# LilysWorldCN ——《lily's world XD》BepInEx 5 简体中文无损汉化插件

面向 Unity 2022.3.62f2（Mono 64 位）游戏《lily's world XD》的 BepInEx 5 汉化运行时插件。所有翻译、字体、贴图与电子书重定向均在运行时无损注入，不修改任何游戏原始资产文件。

## 环境与构建要求

- 游戏版本：《lily's world XD》（Unity 2022.3.62f2 Mono x64）
- 框架依赖：BepInEx 5.4.x（x64，推荐 5.4.21+ / 5.4.23）
- 编译环境：.NET SDK 6.0 / 8.0 / 9.0

### 本地构建与测试

```powershell
# 编译 Release 版单文件插件（默认只读引用游戏 Managed 目录）
dotnet build F:\Project\Localization\plugin\LilysWorldCN.csproj -c Release

# 若游戏安装在其他盘符，可通过属性覆盖只读 Managed 目录：
dotnet build F:\Project\Localization\plugin\LilysWorldCN.csproj -c Release -p:GameManagedDir="D:\Games\lily's world XD\lily's world XD_Data\Managed"

# 运行全部单元测试（含真实游戏 DLL Harmony 签名交叉校验）
dotnet test F:\Project\Localization\plugin\tests\LilysWorldCN.Tests.csproj -c Release
```

构建产物：`plugin/bin/Release/LilysWorldCN.dll`（单个零外部拷贝依赖 DLL）。

## 安装与目录结构

1. 在游戏根目录安装 BepInEx 5 (x64) 并启动一次游戏以生成 `BepInEx/plugins/` 与 `BepInEx/config/`。
2. 在游戏目录 `BepInEx/plugins/` 下创建 `LilysWorldCN/` 文件夹，按如下结构部署：

```text
<游戏根目录>/
  BepInEx/
    plugins/
      LilysWorldCN/
        LilysWorldCN.dll                  # 编译产出的插件主体
        translations/
          pack.json                       # build_pack.py 生成的主翻译包 (UTF-8)
          overrides.json                  # 可选：本地修订/热重载增量覆盖包
        fonts/                            # 可选：外部中文字体覆盖（TTF/OTF）
          default.ttf                     # 可选：覆盖全局默认中文回退字体
          font_map.json                   # 可选：按原英文字体名映射外部字体文件
        textures/                         # 可选：按贴图名替换的中文 PNG（支持五级防碰撞消歧）
          <Texture2D.name>.png            # 无碰撞全局唯一贴图自动同名替换
          <Texture2D.name>@@<W>x<H>.png   # 同名不同分辨率精确消歧（如 Untitled design (12)@@241x187.png）
          <Name>@@<W>x<H>@@<Hash8>.png    # 同名同分辨率内容哈希消歧（如 Group 181@@1080x1946@@584dacce.png）
          texture_map.json                # 可选：显式映射表（支持 Scene::Path / @@WxH / @@WxH@@hash8 / 纯名称）
        media/                            # 可选：重定向的中文版外部媒体（也兼容 assets/ 目录）
          RadiantPathEbook_zh.pdf         # PDFDownloader 与 OpenLink.OpenEbook 双点重定向目标
```

> 若不放任何外部 `fonts/` 文件，插件会自动复用游戏 `resources.assets` 内置的 `NotoSansSC-Regular` 构建多图集 Dynamic SDF 回退字体并挂载到全部 TMP 字体与旧版 `UI.Text`，开箱即可完整显示简体中文。

## 热重载与快捷键

插件同时兼容 Unity 新版 Input System 与旧版 Legacy Input：

| 快捷键（默认） | 功能 |
| :--- | :--- |
| `F9` | 热重载 `translations/*.json`、`fonts/`、`textures/`，并立即刷新当前场景中所有文本与贴图 |
| `F10` | 将运行时采集到的未命中翻译包的英文文本导出到 `translations/untranslated_dump.json`（需开启 `RecordUntranslated = true`） |

### 热重载校对工作流

1. 保持游戏运行，修改 `translations/overrides.json`（或重新生成 `pack.json`），或在 `textures/` 中替换中文 PNG。
2. 切回游戏窗口按 `F9`，无需重启游戏即可看到最新译文与贴图。
3. 排查遗漏文本时，在 `BepInEx/config/com.lilysworld.cn.localization.cfg` 中将 `RecordUntranslated` 设为 `true`，游玩后按 `F10` 即可导出未译原文列表。

## 配置文件说明

首次运行后会在 `BepInEx/config/com.lilysworld.cn.localization.cfg` 生成配置文件，主要项包括：

- `[General]`
  - `Enabled`：总开关（默认 `true`）
  - `AutoSwitchI2ToChinese`：自动保持 I2.Loc 中文状态（默认 `true`）
  - `ReloadHotkey` / `DumpUntranslatedHotkey`：自定义热重载与导出按键
  - `RecordUntranslated`：是否收集运行时未命中文本（默认 `false`）
  - `StrictPlaceholderValidation`：严格保护 `<link="...">`、`{[PARAM]}`、`[adminname]` 等交互占位符（默认 `true`）
  - `DebugLogging`：输出详细调试日志（默认 `false`）
- `[Fonts]`
  - `EnableFontFallback`：挂载全局与全量 TMP 中文回退（默认 `true`）
  - `EnableExternalFontOverrides`：启用 `fonts/` 外部覆盖（默认 `true`）
  - `ForceDynamicFallback`：强制基于内置 TTF 构建 Multi-Atlas Dynamic SDF（默认 `true`）
  - `EnableLegacyUiFontFallback`：旧版 `UnityEngine.UI.Text` 缺字自动切中文字体（默认 `true`）
- `[Media]`
  - `EnableTextureReplacement`：启用 `textures/` 外部中文 PNG 替换（默认 `true`）
  - `EnablePdfRedirect` / `ChinesePdfFileName`：启用 `PDFDownloader` 自动重定向到中文版 PDF（默认 `true` / `RadiantPathEbook_zh.pdf`）
- `[Special]`
  - `EnableNotepadUnicodeFix`：修复 `NotepadTyper` 向外部记事本输入中文时的 Unicode 派发（默认 `true`）
  - `EnableChineseTtsFix` / `TtsPreferChineseVoice` / `TtsRate` / `TtsDurationMultiplier`：修复 `WindowsTTS` 中文 UTF-8 朗读、中文语音选择与等待计时（默认 `true`）

## 常见问题排查

- **出现方块（□）**：检查日志中 `[FontManager]` 输出，确认 `EnableFontFallback = true`；如系统缺失特定生僻字，可在 `fonts/` 放入 `default.ttf`（如思源黑体或霞鹜文楷）后按 `F9`。
- **某些解谜关键词未翻译**：属于保护机制（`protectedTexts` / `protectedPaths` / `TMP_InputField` 用户输入保护），避免破坏密码、邮箱、URL、超链接 ID 等解谜判定。
- **中文 TTS 无声或语速异常**：确认 Windows 已安装简体中文语音包（如 Microsoft Huihui / Xiaoxiao），并在配置中调整 `TtsRate`（-10~10）与 `TtsDurationMultiplier`。
