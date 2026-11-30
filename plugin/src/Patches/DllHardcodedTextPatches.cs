using System;
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using UnityEngine;

namespace LilysWorldCN.Patches
{
    /// <summary>
    /// 替换 RadiantPathSystemAwareness.ShowSystemInfo() 与 ShowObservedMessage() 整段协程：
    /// 彻底消除原版按字符下标 Substring 拼接刷新时长导致外部改字后 ArgumentOutOfRangeException 崩溃的高危陷阱。
    /// </summary>
    [HarmonyPatch(typeof(RadiantPathSystemAwareness), "ShowSystemInfo")]
    internal static class RadiantPathSystemInfoPatch
    {
        private static readonly FieldInfo DisplayTextField =
            AccessTools.Field(typeof(RadiantPathSystemAwareness), "displayText");

        [HarmonyPrefix]
        private static bool Prefix(RadiantPathSystemAwareness __instance, ref IEnumerator __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return true;
            }

            __result = SafeChineseSystemInfoRoutine(__instance, rt);
            return false;
        }

        private static IEnumerator SafeChineseSystemInfoRoutine(RadiantPathSystemAwareness inst, TranslationRuntime rt)
        {
            TextMeshProUGUI displayText = DisplayTextField?.GetValue(inst) as TextMeshProUGUI;
            if (displayText == null)
            {
                yield break;
            }

            using (TranslationRuntime.EnterMutationScope())
            {
                rt.Fonts.EnsureFontForTmpText(displayText, rt.Store);
            }

            string osLabel = ResolveLabel(rt, "<b>OPERATING SYSTEM:</b> ", "<b>操作系统：</b> ");
            string sessionLabel = ResolveLabel(rt, "<b>SESSION LENGTH:</b> ", "<b>会话时长：</b> ");
            string localTimeLabel = ResolveLabel(rt, "<b>LOCAL TIME:</b> ", "<b>本地时间：</b> ");
            string statusLine = ResolveLabel(rt, "<b>Status:</b> Active", "<b>状态：</b> 活跃");

            string osInfo = SystemInfo.operatingSystem;
            string lineOs = osLabel + osInfo + "\n";
            string lineTime = localTimeLabel + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n";

            using (TranslationRuntime.EnterMutationScope())
            {
                displayText.text = lineOs;
            }
            yield return new WaitForSeconds(0.5f);
            if (inst == null || displayText == null) yield break;

            using (TranslationRuntime.EnterMutationScope())
            {
                displayText.text = lineOs + sessionLabel + "00:00:00\n";
            }
            yield return new WaitForSeconds(0.5f);
            if (inst == null || displayText == null) yield break;

            using (TranslationRuntime.EnterMutationScope())
            {
                displayText.text = lineOs + sessionLabel + "00:00:00\n" + lineTime + statusLine;
            }

            // 安全每秒刷新会话时长与本地时间，绝不依赖脆弱的字符 Substring 下标
            while (inst != null && displayText != null && inst.isActiveAndEnabled)
            {
                TimeSpan elapsed = TimeSpan.FromSeconds(Time.realtimeSinceStartup);
                string formattedElapsed = string.Format("{0:D2}:{1:D2}:{2:D2}", (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds);
                string nowStr = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                using (TranslationRuntime.EnterMutationScope())
                {
                    displayText.text = lineOs + sessionLabel + formattedElapsed + "\n" + localTimeLabel + nowStr + "\n" + statusLine;
                }
                yield return new WaitForSeconds(1f);
            }
        }

        internal static string ResolveLabel(TranslationRuntime rt, string enKey, string fallbackZh)
        {
            return rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "RadiantPathSystemAwareness", enKey, out string zh)
                ? zh
                : fallbackZh;
        }
    }

    [HarmonyPatch(typeof(RadiantPathSystemAwareness), "ShowObservedMessage")]
    internal static class RadiantPathObservedMessagePatch
    {
        private static readonly FieldInfo DisplayTextField =
            AccessTools.Field(typeof(RadiantPathSystemAwareness), "displayText");

        [HarmonyPrefix]
        private static bool Prefix(RadiantPathSystemAwareness __instance, ref IEnumerator __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return true;
            }

            __result = SafeObservedRoutine(__instance, rt);
            return false;
        }

        private static IEnumerator SafeObservedRoutine(RadiantPathSystemAwareness inst, TranslationRuntime rt)
        {
            TextMeshProUGUI displayText = DisplayTextField?.GetValue(inst) as TextMeshProUGUI;
            if (displayText == null)
            {
                yield break;
            }

            string msg = RadiantPathSystemInfoPatch.ResolveLabel(
                rt,
                "<b>YOU ARE BEING OBSERVED</b>",
                "<b>你正在被监视</b>");

            using (TranslationRuntime.EnterMutationScope())
            {
                rt.Fonts.EnsureFontForTmpText(displayText, rt.Store);
                displayText.text = msg;
            }
            yield break;
        }
    }

    [HarmonyPatch(typeof(ObjectiveManager), "ShowGunOverlay")]
    internal static class ObjectiveManagerShowGunOverlayPatch
    {
        private static readonly FieldInfo OverlayCaptionField =
            AccessTools.Field(typeof(ObjectiveManager), "overlayCaption");

        [HarmonyPostfix]
        private static void Postfix(ObjectiveManager __instance)
        {
            TranslateCaption(__instance);
        }

        internal static void TranslateCaption(ObjectiveManager inst)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || inst == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                if (OverlayCaptionField?.GetValue(inst) is TextMeshProUGUI caption && !string.IsNullOrEmpty(caption.text))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "ObjectiveManager.GunOverlay", caption.text, out string zh))
                        {
                            caption.text = zh;
                        }
                        rt.Fonts.EnsureFontForTmpText(caption, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(ObjectiveManagerShowGunOverlayPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(ObjectiveManager), "ReshowGunOverlayFromSave")]
    internal static class ObjectiveManagerReshowGunOverlayPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectiveManager __instance)
        {
            ObjectiveManagerShowGunOverlayPatch.TranslateCaption(__instance);
        }
    }

    [HarmonyPatch(typeof(SecretChatMemberUpdater), "ApplyMemberText", new[] { typeof(GameObject), typeof(bool) })]
    internal static class SecretChatMemberUpdaterPatch
    {
        [HarmonyPostfix]
        private static void Postfix(GameObject secretChat)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || secretChat == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                TMP_Text[] texts = secretChat.GetComponentsInChildren<TMP_Text>(true);
                using (TranslationRuntime.EnterMutationScope())
                {
                    for (int i = 0; i < texts.Length; i++)
                    {
                        TMP_Text t = texts[i];
                        if (t == null || string.IsNullOrEmpty(t.text)) continue;

                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "SecretChatMemberUpdater", t.text, out string zh))
                        {
                            t.text = zh;
                            rt.Fonts.EnsureFontForTmpText(t, rt.Store);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SecretChatMemberUpdaterPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(ShooterScoreManager), nameof(ShooterScoreManager.UpdateScore))]
    internal static class ShooterScoreManagerPatch
    {
        private static readonly FieldInfo ScoreTextField = AccessTools.Field(typeof(ShooterScoreManager), "scoreText");

        [HarmonyPostfix]
        private static void Postfix(ShooterScoreManager __instance)
        {
            TranslateScoreText(__instance);
        }

        internal static void TranslateScoreText(ShooterScoreManager inst)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || inst == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                if (ScoreTextField?.GetValue(inst) is TextMeshProUGUI scoreText && !string.IsNullOrEmpty(scoreText.text))
                {
                    string cur = scoreText.text;
                    // Update() 每帧调用快速短路：若已含中文且不以英文 "Score: " 开头，直接跳过词库扫描
                    if (!cur.StartsWith("Score: ", StringComparison.Ordinal) && TextNormalizer.ContainsCjk(cur))
                    {
                        return;
                    }

                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "ShooterScoreManager", cur, out string zh))
                    {
                        using (TranslationRuntime.EnterMutationScope())
                        {
                            scoreText.text = zh;
                        }
                    }
                    else if (cur.StartsWith("Score: ", StringComparison.Ordinal))
                    {
                        string prefix = rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "ShooterScoreManager.Prefix", "Score: ", out string zhPrefix)
                            ? zhPrefix
                            : "得分：";
                        using (TranslationRuntime.EnterMutationScope())
                        {
                            scoreText.text = prefix + cur.Substring("Score: ".Length);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(ShooterScoreManagerPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(ShooterScoreManager), "Start")]
    internal static class ShooterScoreManagerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ShooterScoreManager __instance)
        {
            ShooterScoreManagerPatch.TranslateScoreText(__instance);
        }
    }

    [HarmonyPatch(typeof(ShooterScoreManager), "Update")]
    internal static class ShooterScoreManagerUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ShooterScoreManager __instance)
        {
            ShooterScoreManagerPatch.TranslateScoreText(__instance);
        }
    }

    /// <summary>
    /// 翻译 DisplayDate.Start() 构造的英文邮件引用头：
    /// "<b>On {date}, {name} <color=#0000FF><u><{email}></u></color> wrote:</b>"
    /// 兼容英文与中文 Windows 下 DateTime.ToString("MMMM d, yyyy") 产生的月份文本，保留发件人名、邮箱地址与完整蓝色下划线样式标签。
    /// </summary>
    [HarmonyPatch(typeof(DisplayDate), "Start")]
    internal static class DisplayDateStartPatch
    {
        private static readonly FieldInfo MessageTextField = AccessTools.Field(typeof(DisplayDate), "messageText");
        private static readonly Regex QuoteHeaderRegex = new Regex(
            @"^<b>On\s+(?<date>[^,]+,\s*\d{4}),\s+(?<sender>.+?)\s+(?<emailTag><color=[^>]+><u><[^>]+></u></color>)\s+wrote:</b>$",
            RegexOptions.Compiled | RegexOptions.Singleline);

        [HarmonyPostfix]
        private static void Postfix(DisplayDate __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                if (MessageTextField?.GetValue(__instance) is TextMeshProUGUI msg && !string.IsNullOrEmpty(msg.text))
                {
                    string cur = msg.text;
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketDllHardcoded, "DisplayDate", cur, out string directZh))
                    {
                        using (TranslationRuntime.EnterMutationScope())
                        {
                            msg.text = directZh;
                            rt.Fonts.EnsureFontForTmpText(msg, rt.Store);
                        }
                        return;
                    }

                    Match m = QuoteHeaderRegex.Match(cur);
                    if (m.Success)
                    {
                        string dateRaw = m.Groups["date"].Value.Trim();
                        string dateZh = TryFormatDateChinese(dateRaw);
                        string sender = m.Groups["sender"].Value;
                        string emailTag = m.Groups["emailTag"].Value;

                        using (TranslationRuntime.EnterMutationScope())
                        {
                            msg.text = $"<b>于 {dateZh}，{sender} {emailTag} 写道：</b>";
                            rt.Fonts.EnsureFontForTmpText(msg, rt.Store);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(DisplayDateStartPatch), ex);
            }
        }

        private static string TryFormatDateChinese(string dateRaw)
        {
            if (DateTime.TryParse(dateRaw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime dt) ||
                DateTime.TryParse(dateRaw, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.DateTimeStyles.None, out dt))
            {
                return dt.ToString("yyyy年M月d日");
            }

            try
            {
                var zhCn = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
                if (DateTime.TryParse(dateRaw, zhCn, System.Globalization.DateTimeStyles.None, out dt))
                {
                    return dt.ToString("yyyy年M月d日");
                }
            }
            catch
            {
                // 忽略区域文化不可用
            }

            return dateRaw;
        }
    }

    [HarmonyPatch(typeof(DisplayDateMessenger), "ApplyDate", new[] { typeof(DateTime) })]
    internal static class DisplayDateMessengerPatch
    {
        private static readonly FieldInfo DateTextField = AccessTools.Field(typeof(DisplayDateMessenger), "dateText");

        [HarmonyPostfix]
        private static void Postfix(DisplayDateMessenger __instance, DateTime date)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                if (DateTextField?.GetValue(__instance) is TextMeshProUGUI dateText)
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        dateText.text = date.ToString("yyyy年M月d日");
                        rt.Fonts.EnsureFontForTmpText(dateText, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(DisplayDateMessengerPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(Calculator), nameof(Calculator.Start))]
    internal static class CalculatorStartPatch
    {
        private static readonly FieldInfo ChineseFontField = AccessTools.Field(typeof(Calculator), "chineseFont");

        [HarmonyPostfix]
        private static void Postfix(Calculator __instance)
        {
            SubtitlePatchHelper.RepairChineseFontField(__instance, ChineseFontField, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(Calculator), nameof(Calculator.OnEqualsPressed))]
    internal static class CalculatorEqualsPatch
    {
        private static readonly FieldInfo DisplayTextField = AccessTools.Field(typeof(Calculator), "displayText");
        private static readonly FieldInfo ChineseFontField = AccessTools.Field(typeof(Calculator), "chineseFont");

        [HarmonyPrefix]
        private static void Prefix(Calculator __instance)
        {
            // 确保切中文彩蛋前 chineseFont 永不为 null
            SubtitlePatchHelper.RepairChineseFontField(__instance, ChineseFontField, TranslationRuntime.Instance);
        }

        [HarmonyPostfix]
        private static void Postfix(Calculator __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation) return;

            try
            {
                if (DisplayTextField?.GetValue(__instance) is TextMeshProUGUI display &&
                    string.Equals(display.text, "Error", StringComparison.Ordinal))
                {
                    string zh = rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "Calculator.Error", "Error", out string mapped)
                        ? mapped
                        : "错误";
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        display.text = zh;
                        rt.Fonts.EnsureFontForTmpText(display, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(CalculatorEqualsPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(WifiTray), "SpawnRow", new[] { typeof(string), typeof(string), typeof(uint), typeof(bool) })]
    internal static class WifiTraySpawnRowPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string ssid, ref string status)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive) return;

            try
            {
                // 保留真实与诱饵 Wi-Fi SSID 名，仅翻译有线连接名称与状态标签（如 "Connected" / "Local Area Connection"）
                if (string.Equals(ssid, "Local Area Connection", StringComparison.OrdinalIgnoreCase) &&
                    rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "WifiTray.LAN", ssid, out string zhLan))
                {
                    ssid = zhLan;
                }

                if (!string.IsNullOrEmpty(status) &&
                    rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "WifiTray.Status", status, out string zhStatus))
                {
                    status = zhStatus;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(WifiTraySpawnRowPatch), ex);
            }
        }
    }

    /// <summary>
    /// 将任务栏时钟 TaskbarClock.Refresh() 输出的英文 12 小时制 "h:mm AM/PM" 或 "h:mm:ss AM/PM"
    /// 安全转为中文 "上午 h:mm" / "下午 h:mm"（含可选秒）。
    /// 对已含中文或已转换的文本首字符 O(1) 零分配短路返回，绝不修改 _lastTime 导致闪烁。
    /// </summary>
    [HarmonyPatch(typeof(TaskbarClock), "Refresh")]
    internal static class TaskbarClockRefreshPatch
    {
        private static readonly ReentryGate RefreshGate = new ReentryGate(maxDepth: 1);

        [HarmonyPostfix]
        private static void Postfix(TaskbarClock __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            if (!RefreshGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                TMP_Text timeLabel = __instance.timeLabel;
                if (timeLabel == null)
                {
                    return;
                }

                string cur = timeLabel.text;
                if (ClockAndDateFormatHelper.TryFormatChineseClock(cur, out string zhTime) &&
                    !string.Equals(zhTime, cur, StringComparison.Ordinal))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        timeLabel.text = zhTime;
                        rt.Fonts.EnsureFontForTmpText(timeLabel, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TaskbarClockRefreshPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    /// 中文化 AdminNameUpdater.UpdateTextWithAdminName() 中的自然语言英文日期格式（如 "MMMM d, yyyy" -> "yyyy'年'M'月'd'日'"）。
    /// 保留数字格式与已中文化格式，不破坏密码或紧凑数字日期。
    /// </summary>
    [HarmonyPatch(typeof(AdminNameUpdater), nameof(AdminNameUpdater.UpdateTextWithAdminName))]
    internal static class AdminNameUpdaterDateFormatPatch
    {
        [HarmonyPrefix]
        private static void Prefix(AdminNameUpdater __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            try
            {
                if (ClockAndDateFormatHelper.TryLocalizeDateFormat(__instance.dateFormat, out string zhFormat))
                {
                    __instance.dateFormat = zhFormat;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(AdminNameUpdaterDateFormatPatch), ex);
            }
        }
    }

    /// <summary>
    /// 中文化 DateUpdater.UpdateTextWithDate() 中的自然语言英文日期格式（如 "MMMM d, yyyy" -> "yyyy'年'M'月'd'日'"）。
    /// </summary>
    [HarmonyPatch(typeof(DateUpdater), nameof(DateUpdater.UpdateTextWithDate))]
    internal static class DateUpdaterDateFormatPatch
    {
        [HarmonyPrefix]
        private static void Prefix(DateUpdater __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            try
            {
                if (ClockAndDateFormatHelper.TryLocalizeDateFormat(__instance.dateFormat, out string zhFormat))
                {
                    __instance.dateFormat = zhFormat;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(DateUpdaterDateFormatPatch), ex);
            }
        }
    }

    /// <summary>
    /// 中文化 FutureDateUpdater.UpdateText() 中的自然语言英文日期格式（如 "MMMM d, yyyy" -> "yyyy'年'M'月'd'日'"）。
    /// 游戏内现有 6 处紧凑收件箱预览行使用 "MM/dd/yyyy" 纯数字格式，会按设计原样保留以防排版溢出。
    /// </summary>
    [HarmonyPatch(typeof(FutureDateUpdater), nameof(FutureDateUpdater.UpdateText))]
    internal static class FutureDateUpdaterDateFormatPatch
    {
        [HarmonyPrefix]
        private static void Prefix(FutureDateUpdater __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            try
            {
                if (ClockAndDateFormatHelper.TryLocalizeDateFormat(__instance.dateFormat, out string zhFormat))
                {
                    __instance.dateFormat = zhFormat;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(FutureDateUpdaterDateFormatPatch), ex);
            }
        }
    }
}
