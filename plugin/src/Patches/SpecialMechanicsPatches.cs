using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;

namespace LilysWorldCN.Patches
{
    internal static class WindowsTtsPatchHelper
    {
        private static readonly FieldInfo LinesField = AccessTools.Field(typeof(WindowsTTS), "_lines");

        // 记录已翻译文本对应的 ttsOverrides.durationSeconds（便于 EstimateSeconds/EstimateReadSeconds 在文本已原地替换后仍尊重显式时长）
        private static readonly ConcurrentDictionary<string, float> TranslatedLineDurationOverrides =
            new ConcurrentDictionary<string, float>(StringComparer.Ordinal);

        internal static void TranslateInstanceLines(WindowsTTS instance, TranslationRuntime rt)
        {
            if (instance == null || rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value)
            {
                return;
            }

            try
            {
                if (LinesField?.GetValue(instance) is WindowsTTS.VoiceLine[] lines)
                {
                    TranslateVoiceLines(lines, rt);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("WindowsTtsPatchHelper.TranslateInstanceLines", ex);
            }
        }

        internal static void TranslateVoiceLines(WindowsTTS.VoiceLine[] lines, TranslationRuntime rt)
        {
            if (lines == null || rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value)
            {
                return;
            }

            try
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    WindowsTTS.VoiceLine line = lines[i];
                    if (line == null || string.IsNullOrEmpty(line.text))
                    {
                        continue;
                    }

                    string translated = TranslateSingleText(line.text, rt, out TtsOverrideEntry ov);
                    if (!string.IsNullOrEmpty(translated) && !string.Equals(translated, line.text, StringComparison.Ordinal))
                    {
                        line.text = translated;
                    }

                    if (ov != null && ov.DurationSeconds > 0f && !string.IsNullOrEmpty(line.text))
                    {
                        TranslatedLineDurationOverrides[line.text] = ov.DurationSeconds;
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("WindowsTtsPatchHelper.TranslateVoiceLines", ex);
            }
        }

        internal static string TranslateSingleText(string sourceText, TranslationRuntime rt, out TtsOverrideEntry overrideEntry)
        {
            overrideEntry = null;
            if (string.IsNullOrEmpty(sourceText) || rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value)
            {
                return sourceText;
            }

            try
            {
                if (rt.Store.TryGetTtsOverride(sourceText, out TtsOverrideEntry ov) && ov != null)
                {
                    overrideEntry = ov;
                    if (!string.IsNullOrEmpty(ov.Text))
                    {
                        string safe = PuzzleCompatHelper.SanitizeForNotepadBmp(ov.Text);
                        if (ov.DurationSeconds > 0f)
                        {
                            TranslatedLineDurationOverrides[safe] = ov.DurationSeconds;
                        }
                        return safe;
                    }
                }

                if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketNotepadAndTts, "WindowsTTS", sourceText, out string zh) &&
                    !string.IsNullOrEmpty(zh))
                {
                    string safe = PuzzleCompatHelper.SanitizeForNotepadBmp(zh);
                    if (overrideEntry != null && overrideEntry.DurationSeconds > 0f)
                    {
                        TranslatedLineDurationOverrides[safe] = overrideEntry.DurationSeconds;
                    }
                    return safe;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("WindowsTtsPatchHelper.TranslateSingleText", ex);
            }

            return sourceText;
        }

        internal static void ApplyDurationOverrides(WindowsTTS.VoiceLine[] lines, TranslationRuntime rt, ref float estimatedSeconds)
        {
            if (lines == null || lines.Length == 0 || rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value)
            {
                return;
            }

            try
            {
                float explicitTotal = 0f;
                bool hasExplicit = false;

                for (int i = 0; i < lines.Length; i++)
                {
                    WindowsTTS.VoiceLine line = lines[i];
                    if (line == null || string.IsNullOrEmpty(line.text))
                    {
                        continue;
                    }

                    float gap = Math.Max(0f, line.gapAfter);
                    if (TranslatedLineDurationOverrides.TryGetValue(line.text, out float customDur) && customDur > 0f)
                    {
                        explicitTotal += customDur + gap;
                        hasExplicit = true;
                    }
                    else if (rt.Store.TryGetTtsOverride(line.text, out TtsOverrideEntry directOv) && directOv.DurationSeconds > 0f)
                    {
                        explicitTotal += directOv.DurationSeconds + gap;
                        hasExplicit = true;
                    }
                    else
                    {
                        explicitTotal += TtsTimingHelper.EstimateSpeechDurationSeconds(
                            line.text,
                            rt.Config.TtsRate.Value,
                            rt.Config.TtsDurationMultiplier.Value) + gap;
                    }
                }

                if (hasExplicit && explicitTotal > estimatedSeconds)
                {
                    estimatedSeconds = explicitTotal;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("WindowsTtsPatchHelper.ApplyDurationOverrides", ex);
            }
        }
    }

    /// <summary>
    /// 特殊系统交互三大模块：
    /// 1. NotepadTyper：拦截 Localize(ScareMessage) 翻译记事本恐吓文案并过滤非 BMP 代理对字符，确保 PostMessageW(WM_CHAR) 安全输入汉字；
    /// 2. WindowsTTS：全链路翻译 VoiceLine.text（覆盖 RunSequence / HauntAfterQuit / Speak / WriteHauntScript / TypeAndSpeak / EstimateSeconds），
    ///    并彻底修复 CountWords 中文分词强杀、ttsOverrides.durationSeconds 尊重、WriteHauntScript UTF-8 BOM、Language=804 中文选音与 LaunchHidden -EncodedCommand；
    /// 3. PDFDownloader &amp; OpenLink.OpenEbook：双点拦截 Google Drive 下载/外链，直接重定向至本地中文版 PDF。
    /// </summary>
    [HarmonyPatch(typeof(NotepadTyper), "Localize", new[] { typeof(NotepadTyper.ScareMessage) })]
    internal static class NotepadTyperLocalizePatch
    {
        private static readonly MethodInfo ApplyParamsMethod =
            AccessTools.Method(typeof(NotepadTyper), "ApplyParams", new[] { typeof(string) });
        private static readonly ReentryGate LocalizeGate = new ReentryGate(maxDepth: 1);

        [HarmonyPrefix]
        private static bool Prefix(NotepadTyper __instance, NotepadTyper.ScareMessage m, ref string __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnableNotepadUnicodeFix.Value || __instance == null || m == null)
            {
                return true;
            }

            if (!LocalizeGate.TryEnter(out ReentryGate.Scope scope))
            {
                return true;
            }

            try
            {
                string translatedTemplate = null;

                if (!string.IsNullOrEmpty(m.term) &&
                    rt.Store.TryTranslateI2(m.term, m.text, out string byTerm) &&
                    !string.IsNullOrEmpty(byTerm))
                {
                    translatedTemplate = byTerm;
                }
                else if (!string.IsNullOrEmpty(m.text) &&
                         rt.Store.TryTranslateComponent(ComponentTranslations.BucketNotepadAndTts, "NotepadTyper", m.text, out string byText) &&
                         !string.IsNullOrEmpty(byText))
                {
                    translatedTemplate = byText;
                }

                if (string.IsNullOrEmpty(translatedTemplate))
                {
                    return true;
                }

                string applied = translatedTemplate;
                if (ApplyParamsMethod != null)
                {
                    try
                    {
                        applied = ApplyParamsMethod.Invoke(__instance, new object[] { translatedTemplate }) as string ?? translatedTemplate;
                    }
                    catch
                    {
                        applied = translatedTemplate;
                    }
                }

                __result = PuzzleCompatHelper.SanitizeForNotepadBmp(applied);
                return false;
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(NotepadTyperLocalizePatch), ex);
                return true;
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), "RunSequence", new[] { typeof(bool) })]
    internal static class WindowsTtsRunSequencePatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS __instance)
        {
            // 先原地翻译 _lines，使 EstimateSeconds、BuildSequencePs 与 TypeAndSpeak 记事本打字 100% 同步使用中文
            WindowsTtsPatchHelper.TranslateInstanceLines(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), nameof(WindowsTTS.HauntAfterQuit))]
    internal static class WindowsTtsHauntAfterQuitPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS __instance)
        {
            WindowsTtsPatchHelper.TranslateInstanceLines(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), nameof(WindowsTTS.Speak), new[] { typeof(string), typeof(WindowsTTS.VoicePreset) })]
    internal static class WindowsTtsSpeakPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string text)
        {
            text = WindowsTtsPatchHelper.TranslateSingleText(text, TranslationRuntime.Instance, out _);
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), "EstimateSeconds", new[] { typeof(WindowsTTS.VoiceLine[]) })]
    internal static class WindowsTtsEstimateSecondsPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS.VoiceLine[] lines)
        {
            WindowsTtsPatchHelper.TranslateVoiceLines(lines, TranslationRuntime.Instance);
        }

        [HarmonyPostfix]
        private static void Postfix(WindowsTTS.VoiceLine[] lines, ref float __result)
        {
            WindowsTtsPatchHelper.ApplyDurationOverrides(lines, TranslationRuntime.Instance, ref __result);
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), "EstimateReadSeconds", new[] { typeof(WindowsTTS.VoiceLine[]) })]
    internal static class WindowsTtsEstimateReadSecondsPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS.VoiceLine[] lines)
        {
            WindowsTtsPatchHelper.TranslateVoiceLines(lines, TranslationRuntime.Instance);
        }

        [HarmonyPostfix]
        private static void Postfix(WindowsTTS.VoiceLine[] lines, ref float __result)
        {
            WindowsTtsPatchHelper.ApplyDurationOverrides(lines, TranslationRuntime.Instance, ref __result);
        }
    }

    [HarmonyPatch(typeof(WindowsTTS), "PrepareText", new[] { typeof(string) })]
    internal static class WindowsTtsPrepareTextPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string text)
        {
            text = WindowsTtsPatchHelper.TranslateSingleText(text, TranslationRuntime.Instance, out _);
        }
    }

    /// <summary>
    /// 修复 WindowsTTS.CountWords(string s) 按空格分词导致长中文句子被计为 1 词从而被 Watchdog 2 秒强杀的致命 Bug。
    /// </summary>
    [HarmonyPatch(typeof(WindowsTTS), "CountWords", new[] { typeof(string) })]
    internal static class WindowsTtsCountWordsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(string s, ref int __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value || string.IsNullOrEmpty(s))
            {
                return;
            }

            try
            {
                if (!TextNormalizer.ContainsCjk(s))
                {
                    return;
                }

                int equiv = TtsTimingHelper.EstimateEquivalentWordCount(s);
                float mult = Math.Max(0.25f, rt.Config.TtsDurationMultiplier.Value);
                int adjusted = Math.Max(1, (int)Math.Ceiling(equiv * mult));
                if (adjusted > __result)
                {
                    __result = adjusted;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(WindowsTtsCountWordsPatch), ex);
            }
        }
    }

    /// <summary>
    /// 修复 WindowsTTS.BuildSequencePs：自动注入 SAPI5 中文（Language=804）语音选择，避免英文默认语音静默跳过汉字。
    /// </summary>
    [HarmonyPatch(typeof(WindowsTTS), "BuildSequencePs", new[] { typeof(WindowsTTS.VoiceLine[]) })]
    internal static class WindowsTtsBuildSequencePsPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS.VoiceLine[] lines)
        {
            WindowsTtsPatchHelper.TranslateVoiceLines(lines, TranslationRuntime.Instance);
        }

        [HarmonyPostfix]
        private static void Postfix(ref string __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value || !rt.Config.TtsPreferChineseVoice.Value)
            {
                return;
            }

            try
            {
                if (!string.IsNullOrEmpty(__result))
                {
                    __result = PuzzleCompatHelper.InjectChineseSapiVoiceSelection(__result, rt.Config.TtsRate.Value);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(WindowsTtsBuildSequencePsPatch), ex);
            }
        }
    }

    /// <summary>
    /// 修复 WindowsTTS.LaunchHidden(string psCommand)：
    /// 当 PowerShell 命令包含中文等非 ASCII 字符时改用 UTF-16LE Base64 的 -EncodedCommand 启动，彻底免疫命令行 CP936 编码损耗。
    /// </summary>
    [HarmonyPatch(typeof(WindowsTTS), "LaunchHidden", new[] { typeof(string) })]
    internal static class WindowsTtsLaunchHiddenPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(string psCommand, ref Process __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value || string.IsNullOrEmpty(psCommand))
            {
                return true;
            }

            if (!InputTextHelper.ContainsNonAscii(psCommand))
            {
                return true;
            }

            try
            {
                string finalScript = rt.Config.TtsPreferChineseVoice.Value
                    ? PuzzleCompatHelper.InjectChineseSapiVoiceSelection(psCommand, rt.Config.TtsRate.Value)
                    : psCommand;
                string encoded = PuzzleCompatHelper.EncodePowerShellEncodedCommand(finalScript);

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand {encoded}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                __result = Process.Start(psi);
                return false;
            }
            catch (Exception ex)
            {
                rt.Logger.LogWarning($"[WindowsTTSPatch] EncodedCommand launch failed, falling back to default: {ex.Message}");
                return true;
            }
        }
    }

    /// <summary>
    /// 修复 WindowsTTS.WriteHauntScript：
    /// 1. Prefix 先翻译 lines 确保写入 haunt_line_*.txt 与语音脚本全部为 BMP 安全中文；
    /// 2. Postfix 向生成的 .ps1 注入 Language=804 中文 SAPI5 语音探测，并将 .ps1 与 haunt_line_*.txt 重写为带 BOM 的 UTF-8。
    /// </summary>
    [HarmonyPatch(typeof(WindowsTTS), "WriteHauntScript", new[] { typeof(WindowsTTS.VoiceLine[]), typeof(bool), typeof(int) })]
    internal static class WindowsTtsWriteHauntScriptPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WindowsTTS.VoiceLine[] lines)
        {
            WindowsTtsPatchHelper.TranslateVoiceLines(lines, TranslationRuntime.Instance);
        }

        [HarmonyPostfix]
        private static void Postfix(string __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnableChineseTtsFix.Value || string.IsNullOrEmpty(__result))
            {
                return;
            }

            try
            {
                var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

                if (File.Exists(__result))
                {
                    string content = File.ReadAllText(__result, Encoding.UTF8);
                    if (rt.Config.TtsPreferChineseVoice.Value)
                    {
                        content = PuzzleCompatHelper.InjectChineseSapiVoiceSelection(content, rt.Config.TtsRate.Value);
                    }
                    File.WriteAllText(__result, content, utf8Bom);

                    string dir = Path.GetDirectoryName(__result);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        foreach (string lineFile in Directory.GetFiles(dir, "haunt_line_*.txt", SearchOption.TopDirectoryOnly))
                        {
                            try
                            {
                                string txt = File.ReadAllText(lineFile, Encoding.UTF8);
                                File.WriteAllText(lineFile, txt, utf8Bom);
                            }
                            catch
                            {
                                // 忽略单文件访问冲突
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.Logger.LogWarning($"[WindowsTTSPatch] Failed to rewrite haunt script with UTF-8 BOM: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 双点拦截电子书入口 #1：PDFDownloader.OnDownloadButtonClick()
    /// 拦截 Google Drive 下载，自动复制到 Downloads 并直接打开本地中文版 PDF。
    /// </summary>
    [HarmonyPatch(typeof(PDFDownloader), nameof(PDFDownloader.OnDownloadButtonClick))]
    internal static class PdfDownloaderClickPatch
    {
        private static readonly FieldInfo FileNameField = AccessTools.Field(typeof(PDFDownloader), "fileName");
        private static readonly FieldInfo PdfUrlField = AccessTools.Field(typeof(PDFDownloader), "pdfUrl");

        [HarmonyPrefix]
        private static bool Prefix(PDFDownloader __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnablePdfRedirect.Value || __instance == null)
            {
                return true;
            }

            try
            {
                string fileName = FileNameField?.GetValue(__instance) as string;
                string pdfUrl = PdfUrlField?.GetValue(__instance) as string;

                if (rt.PdfRedirect.TryCopyToDownloadsAndOpen(fileName, pdfUrl))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(PdfDownloaderClickPatch), ex);
            }

            return true;
        }
    }

    /// <summary>
    /// 双点拦截电子书入口 #2：OpenLink.OpenEbook()
    /// 拦截浏览器打开 Google Drive 外链，直接打开本地中文版 PDF。
    /// </summary>
    [HarmonyPatch(typeof(OpenLink), nameof(OpenLink.OpenEbook))]
    internal static class OpenLinkOpenEbookPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || !rt.Config.EnablePdfRedirect.Value)
            {
                return true;
            }

            try
            {
                if (rt.PdfRedirect.TryCopyToDownloadsAndOpen("RadiantPathIntro_zh.pdf", "RadiantPathEbook.pdf"))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(OpenLinkOpenEbookPatch), ex);
            }

            return true;
        }
    }
}
