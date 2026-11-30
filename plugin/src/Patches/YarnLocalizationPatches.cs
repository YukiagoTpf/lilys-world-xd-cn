using System;
using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using Yarn.Unity;
using Yarn.Unity.Example;

namespace LilysWorldCN.Patches
{
    internal static class YarnProjectRegistry
    {
        private static readonly ConcurrentDictionary<int, string> LocalizationToProjectName =
            new ConcurrentDictionary<int, string>();

        internal static void Register(Localization loc, string projectName)
        {
            if (loc != null && !string.IsNullOrWhiteSpace(projectName))
            {
                LocalizationToProjectName[loc.GetInstanceID()] = projectName;
            }
        }

        internal static string ResolveProjectName(Localization loc)
        {
            if (loc == null)
            {
                return string.Empty;
            }

            if (LocalizationToProjectName.TryGetValue(loc.GetInstanceID(), out string projectName))
            {
                return projectName;
            }

            return loc.name ?? string.Empty;
        }
    }

    [HarmonyPatch(typeof(YarnProject), nameof(YarnProject.GetLocalization), new[] { typeof(string) })]
    internal static class YarnProjectGetLocalizationPatch
    {
        [HarmonyPostfix]
        private static void Postfix(YarnProject __instance, Localization __result)
        {
            try
            {
                if (__instance != null && __result != null)
                {
                    YarnProjectRegistry.Register(__result, __instance.name);
                }
            }
            catch (Exception ex)
            {
                TranslationRuntime.Instance?.LogPatchException(nameof(YarnProjectGetLocalizationPatch), ex);
            }
        }
    }

    /// <summary>
    /// 拦截 Yarn.Unity.Localization.GetLocalizedString(string key)：
    /// 按所属 YarnProject.name 查 yarnByProject -> 全局 yarnLines -> 文本匹配，
    /// 并强制保护行首说话人前缀（Me: / Them: / Friend:）。
    /// </summary>
    [HarmonyPatch(typeof(Localization), nameof(Localization.GetLocalizedString), new[] { typeof(string) })]
    internal static class YarnLocalizationGetLocalizedStringPatch
    {
        private static readonly TermCycleReentryGate ReentryGate = new TermCycleReentryGate(maxDepth: 4);

        [HarmonyPostfix]
        private static void Postfix(Localization __instance, string key, ref string __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrEmpty(key))
            {
                return;
            }

            if (!ReentryGate.TryEnter(key, out TermCycleReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                string projectName = YarnProjectRegistry.ResolveProjectName(__instance);
                string original = __result;

                if (rt.Store.TryTranslateYarn(key, projectName, original, out string translated) &&
                    !string.IsNullOrEmpty(translated))
                {
                    __result = PuzzleCompatHelper.PreserveYarnSpeakerPrefix(original, translated);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(YarnLocalizationGetLocalizedStringPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    /// 修复 PhoneChatDialogueHelper.ContainsAsWholeWord 对中文无空格句子的分词致命 Bug：
    /// 当 keyword 包含 CJK 汉字时改用不区分大小写子串匹配，避免汉字被 char.IsLetterOrDigit 判为词边界导致卡关。
    /// </summary>
    [HarmonyPatch(typeof(PhoneChatDialogueHelper), "ContainsAsWholeWord", new[] { typeof(string), typeof(string) })]
    internal static class PhoneChatContainsAsWholeWordPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(string haystack, string keyword, ref bool __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive)
            {
                return true;
            }

            try
            {
                if (TextNormalizer.ContainsCjk(keyword))
                {
                    __result = PuzzleCompatHelper.ContainsAsWholeWordCjkSafe(haystack, keyword);
                    return false;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(PhoneChatContainsAsWholeWordPatch), ex);
            }

            return true;
        }
    }

    /// <summary>
    /// 拦截 PhoneChatDialogueHelper.SetHintMessage（来自编译后的 Yarn 命令字节码，绕过字符串表）。
    /// 优先查 pack.json 的 components.yarnHints，未命中再查 components.dllHardcoded / exactTexts。
    /// </summary>
    [HarmonyPatch(typeof(PhoneChatDialogueHelper), nameof(PhoneChatDialogueHelper.SetHintMessage), new[] { typeof(string) })]
    internal static class PhoneChatSetHintMessagePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string markdown)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrEmpty(markdown))
            {
                return;
            }

            try
            {
                if ((rt.Store.TryTranslateComponent(
                         ComponentTranslations.BucketYarnHints,
                         "PhoneChatDialogueHelper.SetHintMessage",
                         markdown,
                         out string translated) ||
                     rt.Store.TryTranslateComponent(
                         ComponentTranslations.BucketDllHardcoded,
                         "PhoneChatDialogueHelper.SetHintMessage",
                         markdown,
                         out translated)) &&
                    !string.IsNullOrEmpty(translated))
                {
                    markdown = translated;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(PhoneChatSetHintMessagePatch), ex);
            }
        }
    }

    /// <summary>
    /// 拦截 SecLinkDialogue.SetHintMessage（同样来自 Yarn 命令字节码，绕过字符串表）。
    /// 优先查 pack.json 的 components.yarnHints，未命中再查 components.dllHardcoded / exactTexts。
    /// </summary>
    [HarmonyPatch(typeof(SecLinkDialogue), nameof(SecLinkDialogue.SetHintMessage), new[] { typeof(string) })]
    internal static class SecLinkSetHintMessagePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string message)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                if ((rt.Store.TryTranslateComponent(
                         ComponentTranslations.BucketYarnHints,
                         "SecLinkDialogue.SetHintMessage",
                         message,
                         out string translated) ||
                     rt.Store.TryTranslateComponent(
                         ComponentTranslations.BucketDllHardcoded,
                         "SecLinkDialogue.SetHintMessage",
                         message,
                         out translated)) &&
                    !string.IsNullOrEmpty(translated))
                {
                    message = translated;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SecLinkSetHintMessagePatch), ex);
            }
        }
    }

    /// <summary>
    /// PhoneChatDialogueHelper.SetCorrectAnswers / StripForCorrectAnswers：
    /// 保留所有英文原关键词，并按翻译包 components.dllHardcoded["ChatKeyword||<en>"] 追加中文同义词。
    /// </summary>
    [HarmonyPatch(typeof(PhoneChatDialogueHelper), nameof(PhoneChatDialogueHelper.SetCorrectAnswers), new[] { typeof(string) })]
    internal static class PhoneChatSetCorrectAnswersPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string keywordsCSV)
        {
            try
            {
                keywordsCSV = ChatKeywordCompatHelper.ExpandKeywords(keywordsCSV);
            }
            catch (Exception ex)
            {
                TranslationRuntime.Instance?.LogPatchException(nameof(PhoneChatSetCorrectAnswersPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(PhoneChatDialogueHelper), nameof(PhoneChatDialogueHelper.StripForCorrectAnswers), new[] { typeof(string) })]
    internal static class PhoneChatStripForCorrectAnswersPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string substringsCSV)
        {
            try
            {
                substringsCSV = ChatKeywordCompatHelper.ExpandKeywords(substringsCSV);
            }
            catch (Exception ex)
            {
                TranslationRuntime.Instance?.LogPatchException(nameof(PhoneChatStripForCorrectAnswersPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(SecLinkDialogue), nameof(SecLinkDialogue.SetCorrectAnswers), new[] { typeof(string) })]
    internal static class SecLinkSetCorrectAnswersPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string keywordsCSV)
        {
            try
            {
                keywordsCSV = ChatKeywordCompatHelper.ExpandKeywords(keywordsCSV);
            }
            catch (Exception ex)
            {
                TranslationRuntime.Instance?.LogPatchException(nameof(SecLinkSetCorrectAnswersPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(SecLinkDialogue), nameof(SecLinkDialogue.StripForCorrectAnswers), new[] { typeof(string) })]
    internal static class SecLinkStripForCorrectAnswersPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string substringsCSV)
        {
            try
            {
                substringsCSV = ChatKeywordCompatHelper.ExpandKeywords(substringsCSV);
            }
            catch (Exception ex)
            {
                TranslationRuntime.Instance?.LogPatchException(nameof(SecLinkStripForCorrectAnswersPatch), ex);
            }
        }
    }

    /// <summary>
    /// 让聊天输入框同时接受中文 "帮助" / "提示" 触发原版 "help" 提示功能（原版 "help" 依然有效）。
    /// </summary>
    [HarmonyPatch(typeof(PhoneChatDialogueHelper), "TrySubmitAnswer")]
    internal static class PhoneChatHelpCommandCompatPatch
    {
        private static readonly FieldInfo InputFieldInfo =
            AccessTools.Field(typeof(PhoneChatDialogueHelper), "inputField");
        private static readonly FieldInfo PendingSubmissionInfo =
            AccessTools.Field(typeof(PhoneChatDialogueHelper), "pendingSubmissionText");
        private static readonly ReentryGate SubmitGate = new ReentryGate(maxDepth: 1);

        [HarmonyPrefix]
        private static void Prefix(PhoneChatDialogueHelper __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            if (!SubmitGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                if (InputFieldInfo?.GetValue(__instance) is TMP_InputField input &&
                    PuzzleCompatHelper.IsHelpCommandInput(input.text) &&
                    !string.Equals(input.text.Trim(), "help", StringComparison.OrdinalIgnoreCase))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        input.text = "help";
                    }
                }

                if (PendingSubmissionInfo?.GetValue(__instance) is string pending &&
                    PuzzleCompatHelper.IsHelpCommandInput(pending) &&
                    !string.Equals(pending.Trim(), "help", StringComparison.OrdinalIgnoreCase))
                {
                    PendingSubmissionInfo.SetValue(__instance, "help");
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(PhoneChatHelpCommandCompatPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(SecLinkDialogue), nameof(SecLinkDialogue.SubmitAnswer))]
    internal static class SecLinkHelpCommandCompatPatch
    {
        private static readonly FieldInfo InputFieldInfo =
            AccessTools.Field(typeof(SecLinkDialogue), "inputField");
        private static readonly ReentryGate SubmitGate = new ReentryGate(maxDepth: 1);

        [HarmonyPrefix]
        private static void Prefix(SecLinkDialogue __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            if (!SubmitGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                if (InputFieldInfo?.GetValue(__instance) is TMP_InputField input &&
                    PuzzleCompatHelper.IsHelpCommandInput(input.text) &&
                    !string.Equals(input.text.Trim(), "help", StringComparison.OrdinalIgnoreCase))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        input.text = "help";
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SecLinkHelpCommandCompatPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    internal static class ChatKeywordCompatHelper
    {
        internal static string ExpandKeywords(string csv)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrWhiteSpace(csv))
            {
                return csv;
            }

            return PuzzleCompatHelper.ExpandCsvKeywords(csv, enKeyword =>
            {
                // 直接走组件元数据查表，不受 protectedTexts 拦截影响
                if (rt.Store.TryLookupComponentMetadata(
                        ComponentTranslations.BucketDllHardcoded,
                        "ChatKeyword||" + enKeyword,
                        out string zhSynonyms))
                {
                    return zhSynonyms;
                }

                // 常见解谜关键词内置兜底（如垃圾桶）
                if (string.Equals(enKeyword, "trash", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(enKeyword, "garbage", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(enKeyword, "dumpster", StringComparison.OrdinalIgnoreCase))
                {
                    return "垃圾桶,垃圾,垃圾箱";
                }

                return null;
            });
        }
    }
}
