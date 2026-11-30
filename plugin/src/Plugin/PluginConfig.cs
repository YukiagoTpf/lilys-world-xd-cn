using BepInEx.Configuration;
using UnityEngine;

namespace LilysWorldCN.Plugin
{
    public sealed class PluginConfig
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> AutoSwitchI2ToChinese { get; }
        public ConfigEntry<KeyboardShortcut> ReloadHotkey { get; }
        public ConfigEntry<KeyboardShortcut> DumpUntranslatedHotkey { get; }
        public ConfigEntry<bool> RecordUntranslated { get; }
        public ConfigEntry<bool> StrictPlaceholderValidation { get; }
        public ConfigEntry<bool> DebugLogging { get; }

        public ConfigEntry<bool> EnableFontFallback { get; }
        public ConfigEntry<bool> EnableExternalFontOverrides { get; }
        public ConfigEntry<bool> ForceDynamicFallback { get; }
        public ConfigEntry<bool> EnableLegacyUiFontFallback { get; }

        public ConfigEntry<bool> EnableTextureReplacement { get; }
        public ConfigEntry<bool> EnablePdfRedirect { get; }
        public ConfigEntry<string> ChinesePdfFileName { get; }

        public ConfigEntry<bool> EnableNotepadUnicodeFix { get; }
        public ConfigEntry<bool> EnableChineseTtsFix { get; }
        public ConfigEntry<bool> TtsPreferChineseVoice { get; }
        public ConfigEntry<int> TtsRate { get; }
        public ConfigEntry<float> TtsDurationMultiplier { get; }

        public PluginConfig(ConfigFile config)
        {
            Enabled = config.Bind("General", "Enabled", true,
                "是否启用《lily's world XD》简体中文汉化插件。");
            AutoSwitchI2ToChinese = config.Bind("General", "AutoSwitchI2ToChinese", true,
                "启动及切场景时自动确保 I2.Loc 语言处于简体中文（或通过插件层覆盖英文）。");
            ReloadHotkey = config.Bind("General", "ReloadHotkey", new KeyboardShortcut(KeyCode.F9),
                "热重载翻译包、外部字体与替换贴图的快捷键（默认 F9）。");
            DumpUntranslatedHotkey = config.Bind("General", "DumpUntranslatedHotkey", new KeyboardShortcut(KeyCode.F10),
                "将运行时捕获的未译文本导出到 translations/untranslated_dump.json 的快捷键（默认 F10）。");
            RecordUntranslated = config.Bind("General", "RecordUntranslated", false,
                "是否记录运行时未命中翻译包的英文文本，便于按 F10 导出查漏补缺。");
            StrictPlaceholderValidation = config.Bind("General", "StrictPlaceholderValidation", true,
                "严格校验译文是否保留原文中的 <link=\"...\">、{[PARAM]}、[adminname] 等关键交互占位符。");
            DebugLogging = config.Bind("General", "DebugLogging", false,
                "输出详细调试日志（命中来源、字体回退、贴图替换与特殊 Hook 触发信息）。");

            EnableFontFallback = config.Bind("Fonts", "EnableFontFallback", true,
                "为 TMP_Settings 与全游戏已加载的 TMP_FontAsset 挂载简体中文动态 SDF 回退字体。");
            EnableExternalFontOverrides = config.Bind("Fonts", "EnableExternalFontOverrides", true,
                "允许从插件目录 fonts/ 加载自定义 TTF/OTF 覆盖默认或指定风格的中文字体。");
            ForceDynamicFallback = config.Bind("Fonts", "ForceDynamicFallback", true,
                "优先从内置 NotoSansSC-Regular TTF 构建 Multi-Atlas Dynamic SDF，防止 Static 字库缺字出现方块。");
            EnableLegacyUiFontFallback = config.Bind("Fonts", "EnableLegacyUiFontFallback", true,
                "当旧版 UnityEngine.UI.Text 显示中文且原字体缺少汉字字形时自动切换到中文字体。");

            EnableTextureReplacement = config.Bind("Media", "EnableTextureReplacement", true,
                "允许从插件目录 textures/ 按贴图名加载外部中文 PNG 替换游戏内 Texture2D / Sprite。");
            EnablePdfRedirect = config.Bind("Media", "EnablePdfRedirect", true,
                "允许 PDFDownloader 自动重定向到插件目录 media/ 下的中文版电子书 PDF。");
            ChinesePdfFileName = config.Bind("Media", "ChinesePdfFileName", "RadiantPathEbook_zh.pdf",
                "位于 media/ 目录下的中文版电子书默认文件名。");

            EnableNotepadUnicodeFix = config.Bind("Special", "EnableNotepadUnicodeFix", true,
                "修复 NotepadTyper 向外部记事本发送中文字符时的 Unicode WM_CHAR 处理。");
            EnableChineseTtsFix = config.Bind("Special", "EnableChineseTtsFix", true,
                "修复 WindowsTTS 的中文 PowerShell UTF-8 朗读、中文语音选择与字数计时逻辑。");
            TtsPreferChineseVoice = config.Bind("Special", "TtsPreferChineseVoice", true,
                "WindowsTTS 朗读时优先选择系统已安装的中文（zh-*）SAPI 语音包。");
            TtsRate = config.Bind("Special", "TtsRate", 0,
                "WindowsTTS 语速调节（-10 到 10，0 为默认语速）。");
            TtsDurationMultiplier = config.Bind("Special", "TtsDurationMultiplier", 1.0f,
                "中文 TTS 预计时长倍率系数，用于微调字幕与朗读等待节拍。");
        }
    }
}
