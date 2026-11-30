using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LilysWorldCN.Patches
{
    internal static class QuizAndUiPatchHelper
    {
        private static readonly FieldInfo QuizQuestionsField = AccessTools.Field(typeof(QuizManager), "questions");
        private static readonly FieldInfo QuizNextBtnTextField = AccessTools.Field(typeof(QuizManager), "nextButtonText");

        private static readonly FieldInfo SimpleQuizQuestionsField = AccessTools.Field(typeof(SimpleQuizManager), "questions");
        private static readonly FieldInfo SimpleQuizQuestionTextField = AccessTools.Field(typeof(SimpleQuizManager), "questionText");
        private static readonly FieldInfo SimpleQuizNextBtnTextField = AccessTools.Field(typeof(SimpleQuizManager), "nextButtonText");

        private static readonly FieldInfo FlavorTemplateField = AccessTools.Field(typeof(FlavorTextTrigger_UI), "localizedTemplate");
        private static readonly FieldInfo FlavorFallbackField = AccessTools.Field(typeof(FlavorTextTrigger_UI), "fallbackEnglish");

        private static readonly FieldInfo PhoneObjTemplateField = AccessTools.Field(typeof(PhoneObjectiveController), "subtitleLocalizedTemplate");
        private static readonly FieldInfo PhoneObjFallbackField = AccessTools.Field(typeof(PhoneObjectiveController), "subtitleFallbackEnglish");

        private static readonly FieldInfo EmailErrorMessageField = AccessTools.Field(typeof(EmailKeywordError), "errorMessage");
        private static readonly FieldInfo WhereDidYouFindKeywordsField = AccessTools.Field(typeof(WhereDidYouFind), "keywords");
        private static readonly FieldInfo FriendshipCongratsField = AccessTools.Field(typeof(FriendshipTest), "congratsMessage");

        private static readonly FieldInfo JournalMessagesField = AccessTools.Field(typeof(JournalController), "messages");
        private static readonly FieldInfo SystemNotifArrayField = AccessTools.Field(typeof(SystemNotification), "Notifications");

        internal static void TranslateQuizManagerQuestions(QuizManager qm, TranslationRuntime rt)
        {
            if (qm == null || rt == null || !rt.IsActive) return;
            try
            {
                if (QuizQuestionsField?.GetValue(qm) is string[] questions)
                {
                    for (int i = 0; i < questions.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(questions[i]) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, $"QuizManager[{i}]", questions[i], out string zh))
                        {
                            questions[i] = zh;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateQuizManagerQuestions", ex);
            }
        }

        internal static void TranslateQuizManagerNextButton(QuizManager qm, TranslationRuntime rt)
        {
            if (qm == null || rt == null || !rt.IsActive || TranslationRuntime.IsInPluginMutation) return;
            try
            {
                if (QuizNextBtnTextField?.GetValue(qm) is TextMeshProUGUI btnText && !string.IsNullOrEmpty(btnText.text))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, "QuizManager.NextBtn", btnText.text, out string zh))
                        {
                            btnText.text = zh;
                        }
                        rt.Fonts.EnsureFontForTmpText(btnText, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateQuizManagerNextButton", ex);
            }
        }

        internal static void TranslateSimpleQuizManager(SimpleQuizManager sqm, TranslationRuntime rt)
        {
            if (sqm == null || rt == null || !rt.IsActive) return;
            try
            {
                if (SimpleQuizQuestionsField?.GetValue(sqm) is QuizQuestion[] questions)
                {
                    for (int i = 0; i < questions.Length; i++)
                    {
                        QuizQuestion q = questions[i];
                        if (q == null) continue;

                        if (!string.IsNullOrEmpty(q.questionText) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, $"SimpleQuiz[{i}].q", q.questionText, out string zhQ))
                        {
                            q.questionText = zhQ;
                        }
                        if (!string.IsNullOrEmpty(q.yesLabel) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, $"SimpleQuiz[{i}].yes", q.yesLabel, out string zhY))
                        {
                            q.yesLabel = zhY;
                        }
                        if (!string.IsNullOrEmpty(q.maybeLabel) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, $"SimpleQuiz[{i}].maybe", q.maybeLabel, out string zhM))
                        {
                            q.maybeLabel = zhM;
                        }
                        if (!string.IsNullOrEmpty(q.noLabel) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, $"SimpleQuiz[{i}].no", q.noLabel, out string zhN))
                        {
                            q.noLabel = zhN;
                        }
                    }
                }

                if (!TranslationRuntime.IsInPluginMutation &&
                    SimpleQuizQuestionTextField?.GetValue(sqm) is TextMeshProUGUI qText &&
                    !string.IsNullOrEmpty(qText.text) &&
                    rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, "SimpleQuiz.Empty", qText.text, out string zhEmpty))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        qText.text = zhEmpty;
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateSimpleQuizManager", ex);
            }
        }

        internal static void TranslateSimpleQuizNextButton(SimpleQuizManager sqm, TranslationRuntime rt)
        {
            if (sqm == null || rt == null || !rt.IsActive || TranslationRuntime.IsInPluginMutation) return;
            try
            {
                if (SimpleQuizNextBtnTextField?.GetValue(sqm) is TextMeshProUGUI btnText && !string.IsNullOrEmpty(btnText.text))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, "SimpleQuiz.NextBtn", btnText.text, out string zh))
                        {
                            btnText.text = zh;
                        }
                        rt.Fonts.EnsureFontForTmpText(btnText, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateSimpleQuizNextButton", ex);
            }
        }

        internal static void TranslateFlavorTrigger(FlavorTextTrigger_UI trigger, TranslationRuntime rt)
        {
            if (trigger == null || rt == null || !rt.IsActive) return;
            try
            {
                if (!TranslationRuntime.IsInPluginMutation &&
                    FlavorTemplateField?.GetValue(trigger) is TextMeshProUGUI tpl &&
                    !string.IsNullOrEmpty(tpl.text))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketFlavorTexts, trigger.gameObject.name, tpl.text, out string zhTpl))
                    {
                        using (TranslationRuntime.EnterMutationScope())
                        {
                            tpl.text = zhTpl;
                        }
                    }
                }

                if (FlavorFallbackField?.GetValue(trigger) is string fb && !string.IsNullOrEmpty(fb))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketFlavorTexts, trigger.gameObject.name, fb, out string zhFb))
                    {
                        FlavorFallbackField.SetValue(trigger, zhFb);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateFlavorTrigger", ex);
            }
        }

        internal static void TranslatePhoneObjectiveSubtitle(PhoneObjectiveController ctrl, TranslationRuntime rt)
        {
            if (ctrl == null || rt == null || !rt.IsActive) return;
            try
            {
                if (!TranslationRuntime.IsInPluginMutation &&
                    PhoneObjTemplateField?.GetValue(ctrl) is TextMeshProUGUI tpl &&
                    !string.IsNullOrEmpty(tpl.text))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketFlavorTexts, "PhoneObjective", tpl.text, out string zhTpl))
                    {
                        using (TranslationRuntime.EnterMutationScope())
                        {
                            tpl.text = zhTpl;
                        }
                    }
                }

                if (PhoneObjFallbackField?.GetValue(ctrl) is string fb && !string.IsNullOrEmpty(fb))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketFlavorTexts, "PhoneObjective", fb, out string zhFb))
                    {
                        PhoneObjFallbackField.SetValue(ctrl, zhFb);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslatePhoneObjectiveSubtitle", ex);
            }
        }

        internal static void TranslateEmailKeywordError(EmailKeywordError eke, TranslationRuntime rt)
        {
            if (eke == null || rt == null || !rt.IsActive) return;
            try
            {
                // 仅翻译 errorMessage，绝不修改 keyword（radiantlilyhan@gmail.com）
                if (EmailErrorMessageField?.GetValue(eke) is string msg && !string.IsNullOrEmpty(msg))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketEmailErrors, "EmailKeywordError", msg, out string zh))
                    {
                        EmailErrorMessageField.SetValue(eke, zh);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateEmailKeywordError", ex);
            }
        }

        internal static void ExpandWhereDidYouFindKeywords(WhereDidYouFind comp, TranslationRuntime rt)
        {
            if (comp == null || rt == null || !rt.IsActive) return;
            try
            {
                string[] existing = WhereDidYouFindKeywordsField?.GetValue(comp) as string[];
                string[] merged = PuzzleCompatHelper.AppendUniqueKeywords(existing, PuzzleCompatHelper.WhereDidYouFindChineseKeywords);
                if (existing == null || merged.Length != existing.Length)
                {
                    WhereDidYouFindKeywordsField?.SetValue(comp, merged);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.ExpandWhereDidYouFindKeywords", ex);
            }
        }

        internal static void TranslateFriendshipCongrats(FriendshipTest ft, TranslationRuntime rt)
        {
            if (ft == null || rt == null || !rt.IsActive) return;
            try
            {
                if (FriendshipCongratsField?.GetValue(ft) is string msg && !string.IsNullOrEmpty(msg))
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketQuizzes, "FriendshipTest.Congrats", msg, out string zh))
                    {
                        FriendshipCongratsField.SetValue(ft, PuzzleCompatHelper.SanitizeForNotepadBmp(zh));
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateFriendshipCongrats", ex);
            }
        }

        internal static void TranslateJournalEntries(JournalController jc, TranslationRuntime rt)
        {
            if (jc == null || rt == null || !rt.IsActive) return;
            try
            {
                if (JournalMessagesField?.GetValue(jc) is IList messages)
                {
                    for (int i = 0; i < messages.Count; i++)
                    {
                        if (messages[i] is JournalController.LilyMessage m && !string.IsNullOrEmpty(m.message))
                        {
                            // 绝不修改 m.ID（如 "Default"），仅翻译 m.message
                            if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketJournal, m.ID, m.message, out string zh))
                            {
                                // 打字机模式下剥离 TMP 富文本标签防止逐字输出暴露标签源码
                                m.message = m.usesTypewriter ? PuzzleCompatHelper.StripTmpRichTextTags(zh) : zh;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateJournalEntries", ex);
            }
        }

        internal static void TranslateSystemNotifications(SystemNotification sn, TranslationRuntime rt)
        {
            if (sn == null || rt == null || !rt.IsActive) return;
            try
            {
                if (SystemNotifArrayField?.GetValue(sn) is Array arr)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr.GetValue(i) is SystemNotification.NotificationSettings item)
                        {
                            // 绝不修改 item.ID，仅翻译 Title 与 Message
                            if (!string.IsNullOrEmpty(item.Title) &&
                                rt.Store.TryTranslateComponent(ComponentTranslations.BucketNotifications, item.ID + ".Title", item.Title, out string zhT))
                            {
                                item.Title = zhT;
                            }
                            if (!string.IsNullOrEmpty(item.Message) &&
                                rt.Store.TryTranslateComponent(ComponentTranslations.BucketNotifications, item.ID + ".Message", item.Message, out string zhM))
                            {
                                item.Message = zhM;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("QuizAndUiPatchHelper.TranslateSystemNotifications", ex);
            }
        }
    }

    [HarmonyPatch(typeof(QuizManager), "Awake")]
    internal static class QuizManagerAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(QuizManager __instance)
        {
            QuizAndUiPatchHelper.TranslateQuizManagerQuestions(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(QuizManager), "UpdateUI")]
    internal static class QuizManagerUpdateUiPatch
    {
        [HarmonyPostfix]
        private static void Postfix(QuizManager __instance)
        {
            QuizAndUiPatchHelper.TranslateQuizManagerNextButton(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(SimpleQuizManager), "Start")]
    internal static class SimpleQuizManagerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleQuizManager __instance)
        {
            QuizAndUiPatchHelper.TranslateSimpleQuizManager(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(SimpleQuizManager), "UpdateUI")]
    internal static class SimpleQuizManagerUpdateUiPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleQuizManager __instance)
        {
            QuizAndUiPatchHelper.TranslateSimpleQuizNextButton(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(FlavorTextTrigger_UI), nameof(FlavorTextTrigger_UI.OnPointerClick), new[] { typeof(PointerEventData) })]
    internal static class FlavorTextTriggerClickPatch
    {
        [HarmonyPrefix]
        private static void Prefix(FlavorTextTrigger_UI __instance)
        {
            QuizAndUiPatchHelper.TranslateFlavorTrigger(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(PhoneObjectiveController), "ShowSubtitleLocalized")]
    internal static class PhoneObjectiveShowSubtitlePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PhoneObjectiveController __instance)
        {
            QuizAndUiPatchHelper.TranslatePhoneObjectiveSubtitle(__instance, TranslationRuntime.Instance);
        }
    }

    /// <summary>
    /// 修复 ConsoleHackAnimationLocalized.PlaySequence() 中 CurrentLanguage == "Chinese" 死分支 Bug：
    /// 完整还原原版两条命令行（connect --remote=... 与 upload --source=...），
    /// 优先查 pack.json 的 components.consoleHack（包含 promptEnglish），缺失时回退原版已内置的中文文案。
    /// </summary>
    [HarmonyPatch(typeof(ConsoleHackAnimationLocalized), "PlaySequence")]
    internal static class ConsoleHackAnimationLocalizedPatch
    {
        private static readonly FieldInfo ConsoleTextField = AccessTools.Field(typeof(ConsoleHackAnimationLocalized), "consoleText");
        private static readonly FieldInfo PromptEnglishField = AccessTools.Field(typeof(ConsoleHackAnimationLocalized), "promptEnglish");
        private static readonly FieldInfo PromptChineseField = AccessTools.Field(typeof(ConsoleHackAnimationLocalized), "promptChinese");

        private static readonly (string En, string BuiltinZh)[] Phase1Lines =
        {
            ("[+] Device found: LILY-PC", "[+] 已检测到设备: LILY-PC"),
            ("[+] Connecting to Radiant Path server...", "[+] 正在连接 Radiant Path 服务器..."),
            ("[+] Connection established.", "[+] 连接成功。"),
            ("[+] Radiant Path access granted.", "[+] Radiant Path 已获得访问权限。"),
            ("[+] Preparing to copy local files...", "[+] 准备复制本地文件...")
        };

        private static readonly (string En, string BuiltinZh)[] Phase2Lines =
        {
            ("[>] Reading Lily’s files...", "[>] 正在读取 Lily 的文件..."),
            ("[>] Photos...", "[>] 照片..."),
            ("[>] Documents...", "[>] 文档..."),
            ("[>] Messages...", "[>] 聊天记录..."),
            ("[>] Sending to Radiant Path...", "[>] 正在发送到 Radiant Path...")
        };

        [HarmonyPrefix]
        private static bool Prefix(ConsoleHackAnimationLocalized __instance, ref IEnumerator __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return true;
            }

            __result = RunChineseHackSequence(__instance, rt);
            return false;
        }

        private static IEnumerator RunChineseHackSequence(ConsoleHackAnimationLocalized inst, TranslationRuntime rt)
        {
            TextMeshProUGUI consoleText = ConsoleTextField?.GetValue(inst) as TextMeshProUGUI;
            if (consoleText == null)
            {
                yield break;
            }

            using (TranslationRuntime.EnterMutationScope())
            {
                rt.Fonts.EnsureFontForTmpText(consoleText, rt.Store);
            }

            string promptEn = PromptEnglishField?.GetValue(inst) as string;
            if (string.IsNullOrEmpty(promptEn))
            {
                promptEn = @"C:\Users\Lily>";
            }

            string promptBuiltinZh = PromptChineseField?.GetValue(inst) as string;
            if (string.IsNullOrEmpty(promptBuiltinZh))
            {
                promptBuiltinZh = @"C:\用户\Lily>";
            }

            string prompt = rt.Store.TryTranslateComponent(
                    ComponentTranslations.BucketConsoleHack,
                    "ConsoleHackAnimationLocalized.promptEnglish",
                    promptEn,
                    out string translatedPrompt)
                ? translatedPrompt
                : promptBuiltinZh;

            const string serverHost = "radiantpath-server.cn";
            string userFolder = prompt.EndsWith(">", StringComparison.Ordinal)
                ? prompt.Substring(0, prompt.Length - 1) + @"\"
                : @"C:\用户\Lily\";

            using (TranslationRuntime.EnterMutationScope())
            {
                consoleText.text = string.Empty;
            }

            // 还原原版第 1 条命令行：connect --remote=radiantpath-server.cn --target=LILY-PC
            string cmd1 = prompt + " connect --remote=" + serverHost + " --target=LILY-PC";
            yield return TypeLine(consoleText, cmd1, 0.025f);
            if (consoleText == null || inst == null) yield break;
            AppendRaw(consoleText, "\n\n");
            yield return new WaitForSeconds(0.4f);

            for (int i = 0; i < Phase1Lines.Length; i++)
            {
                if (consoleText == null || inst == null) yield break;
                string line = ResolveHackLine(rt, Phase1Lines[i].En, Phase1Lines[i].BuiltinZh);
                yield return TypeLine(consoleText, line, 0.02f);
                if (consoleText == null || inst == null) yield break;
                AppendRaw(consoleText, "\n");
                yield return new WaitForSeconds(0.35f);
            }

            if (consoleText == null || inst == null) yield break;
            AppendRaw(consoleText, "\n");

            // 还原原版第 2 条命令行：upload --source="C:\用户\Lily\" --destination="radiantpath-server.cn:/lily_backup"
            string cmd2 = prompt + " upload --source=\"" + userFolder + "\" --destination=\"" + serverHost + ":/lily_backup\"";
            yield return TypeLine(consoleText, cmd2, 0.025f);
            if (consoleText == null || inst == null) yield break;
            AppendRaw(consoleText, "\n\n");
            yield return new WaitForSeconds(0.4f);

            for (int i = 0; i < Phase2Lines.Length; i++)
            {
                if (consoleText == null || inst == null) yield break;
                string line = ResolveHackLine(rt, Phase2Lines[i].En, Phase2Lines[i].BuiltinZh);
                yield return TypeLine(consoleText, line, 0.02f);
                if (consoleText == null || inst == null) yield break;
                AppendRaw(consoleText, "\n");
                yield return new WaitForSeconds(0.35f);
            }
        }

        private static string ResolveHackLine(TranslationRuntime rt, string en, string builtinZh)
        {
            if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketConsoleHack, "ConsoleHackAnimationLocalized.MoveNext", en, out string zh))
            {
                return zh;
            }
            return builtinZh;
        }

        private static IEnumerator TypeLine(TextMeshProUGUI target, string line, float charDelay)
        {
            for (int c = 0; c < line.Length; c++)
            {
                if (target == null)
                {
                    yield break;
                }

                using (TranslationRuntime.EnterMutationScope())
                {
                    target.text += line[c];
                }
                yield return new WaitForSeconds(charDelay);
            }
        }

        private static void AppendRaw(TextMeshProUGUI target, string suffix)
        {
            if (target == null)
            {
                return;
            }

            using (TranslationRuntime.EnterMutationScope())
            {
                target.text += suffix;
            }
        }
    }

    /// <summary>
    /// 修复 ConsoleTransferInterrupted.PlaySequence() 中 CurrentLanguage == "Chinese" 死分支 Bug：
    /// 优先按 dll_hardcoded.json 提取的完整多行头字符串精确查 components.consoleHack（命中后按 \n 播映），
    /// 未命中再回退逐行查表与原版内置中文。
    /// </summary>
    [HarmonyPatch(typeof(ConsoleTransferInterrupted), "PlaySequence")]
    internal static class ConsoleTransferInterruptedPatch
    {
        private static readonly FieldInfo ConsoleTextField = AccessTools.Field(typeof(ConsoleTransferInterrupted), "consoleText");
        private static readonly FieldInfo LineDelayField = AccessTools.Field(typeof(ConsoleTransferInterrupted), "lineDelay");

        internal const string FullHeaderEn =
            "C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n" +
            "[+] Initializing secure handshake...\n" +
            "[+] Verifying encryption keys...\n" +
            "[+] Authentication successful.\n" +
            "[+] Preparing data stream...\n" +
            "[+] Transferring emails... (complete)\n\n" +
            "C:\\Users\\Lily>transfer_data --source=\"C:\\Users\\You\\Documents\" --recursive --stealth\n";

        internal const string FullHeaderBuiltinZh =
            "C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.cn --authkey=9X2-7TR-HQ1\n" +
            "[+] 正在初始化安全握手...\n" +
            "[+] 正在验证加密密钥...\n" +
            "[+] 身份验证成功。\n" +
            "[+] 正在准备数据流...\n" +
            "[+] 正在传输电子邮件...(完成)\n\n" +
            "C:\\Users\\Lily>transfer_data --source=\"C:\\Users\\You\\Documents\" --recursive --stealth\n";

        private static readonly (string En, string BuiltinZh)[] StreamingLines =
        {
            ("[Transfer] Copying: photo_gallery_01.jpg", "[Transfer] 正在复制: photo_gallery_01.jpg"),
            ("[Transfer] Copying: photo_gallery_02.jpg", "[Transfer] 正在复制: photo_gallery_02.jpg"),
            ("[Transfer] Copying: photo_gallery_03.jpg", "[Transfer] 正在复制: photo_gallery_03.jpg"),
            (string.Empty, string.Empty),
            ("[Error] Connection lost. Transfer aborted.", "[错误] 连接已丢失。传输已中止。")
        };

        [HarmonyPrefix]
        private static bool Prefix(ConsoleTransferInterrupted __instance, ref IEnumerator __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return true;
            }

            __result = RunChineseTransferSequence(__instance, rt);
            return false;
        }

        private static IEnumerator RunChineseTransferSequence(ConsoleTransferInterrupted inst, TranslationRuntime rt)
        {
            TextMeshProUGUI consoleText = ConsoleTextField?.GetValue(inst) as TextMeshProUGUI;
            if (consoleText == null)
            {
                yield break;
            }

            using (TranslationRuntime.EnterMutationScope())
            {
                rt.Fonts.EnsureFontForTmpText(consoleText, rt.Store);
            }

            float delay = 0.6f;
            if (LineDelayField?.GetValue(inst) is float configured && configured > 0.01f)
            {
                delay = configured;
            }

            // 1. 优先按完整多行头字符串精确查 components.consoleHack（与 dll_hardcoded.json dll_0012 100% 匹配）
            string header = ResolveHeader(rt);
            using (TranslationRuntime.EnterMutationScope())
            {
                consoleText.text = header;
            }
            yield return new WaitForSeconds(delay);

            // 2. 逐行播映文件复制与中断错误（与原版一致含空行分隔）
            for (int i = 0; i < StreamingLines.Length; i++)
            {
                if (consoleText == null || inst == null)
                {
                    yield break;
                }

                var (en, builtinZh) = StreamingLines[i];
                string line;
                if (string.IsNullOrEmpty(en))
                {
                    line = string.Empty;
                }
                else if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketConsoleHack, "ConsoleTransferInterrupted.MoveNext", en, out string zh))
                {
                    line = zh;
                }
                else
                {
                    line = builtinZh;
                }

                using (TranslationRuntime.EnterMutationScope())
                {
                    consoleText.text += line + "\n";
                }
                yield return new WaitForSeconds(delay);
            }
        }

        internal static string ResolveHeader(TranslationRuntime rt)
        {
            if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketConsoleHack, "ConsoleTransferInterrupted.MoveNext", FullHeaderEn, out string fullZh))
            {
                return fullZh.EndsWith("\n", StringComparison.Ordinal) ? fullZh : fullZh + "\n";
            }

            // 回退尝试逐行查表（兼容手动拆行覆盖）
            string[] enLines = FullHeaderEn.Split('\n');
            string[] builtinLines = FullHeaderBuiltinZh.Split('\n');
            bool anyLineHit = false;
            var rebuilt = new string[enLines.Length];
            for (int i = 0; i < enLines.Length; i++)
            {
                string src = enLines[i];
                if (!string.IsNullOrEmpty(src) &&
                    rt.Store.TryTranslateComponent(ComponentTranslations.BucketConsoleHack, "ConsoleTransferInterrupted.MoveNext", src, out string lineZh))
                {
                    rebuilt[i] = lineZh;
                    anyLineHit = true;
                }
                else
                {
                    rebuilt[i] = i < builtinLines.Length ? builtinLines[i] : src;
                }
            }

            return anyLineHit ? string.Join("\n", rebuilt) : FullHeaderBuiltinZh;
        }
    }

    [HarmonyPatch(typeof(EmailKeywordError), nameof(EmailKeywordError.CheckAndShow))]
    internal static class EmailKeywordErrorCheckPatch
    {
        [HarmonyPrefix]
        private static void Prefix(EmailKeywordError __instance)
        {
            QuizAndUiPatchHelper.TranslateEmailKeywordError(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(WhereDidYouFind), nameof(WhereDidYouFind.CheckAnswer))]
    internal static class WhereDidYouFindCheckAnswerPatch
    {
        [HarmonyPrefix]
        private static void Prefix(WhereDidYouFind __instance)
        {
            QuizAndUiPatchHelper.ExpandWhereDidYouFindKeywords(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(FriendshipTest), "Awake")]
    internal static class FriendshipTestAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(FriendshipTest __instance)
        {
            QuizAndUiPatchHelper.TranslateFriendshipCongrats(__instance, TranslationRuntime.Instance);
        }
    }

    /// <summary>
    /// TabManager.UpdateTabName(int index, string newName)：
    /// 严禁改写 Tab.pageName / Website.MainTabID 内部路由键，仅在写入按钮显示标题前翻译显示名 newName。
    /// </summary>
    [HarmonyPatch(typeof(TabManager), nameof(TabManager.UpdateTabName), new[] { typeof(int), typeof(string) })]
    internal static class TabManagerUpdateTabNamePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref string newName)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrEmpty(newName))
            {
                return;
            }

            try
            {
                if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TabManager", newName, out string zh) &&
                    !string.IsNullOrEmpty(zh))
                {
                    newName = zh;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TabManagerUpdateTabNamePatch), ex);
            }
        }
    }

    /// <summary>
    /// TaskBar.BuildButtons()：
    /// 严禁改写 windowName / groupId / id / defaultWindowName 内部主键，仅安全翻译显示字段 appName 与 displayName。
    /// </summary>
    [HarmonyPatch(typeof(TaskBar), "BuildButtons")]
    internal static class TaskBarBuildButtonsPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TaskBar __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            try
            {
                if (__instance.entries != null)
                {
                    for (int i = 0; i < __instance.entries.Count; i++)
                    {
                        TaskbarEntry entry = __instance.entries[i];
                        if (entry != null && !string.IsNullOrEmpty(entry.appName) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TaskBar.Entry", entry.appName, out string zh))
                        {
                            entry.appName = zh;
                        }
                    }
                }

                if (__instance.groups != null)
                {
                    for (int i = 0; i < __instance.groups.Count; i++)
                    {
                        TaskbarGroup group = __instance.groups[i];
                        if (group != null && !string.IsNullOrEmpty(group.displayName) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TaskBar.Group", group.displayName, out string zh))
                        {
                            group.displayName = zh;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TaskBarBuildButtonsPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(JournalController), "Start")]
    internal static class JournalControllerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(JournalController __instance)
        {
            QuizAndUiPatchHelper.TranslateJournalEntries(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(SystemNotification), "Awake")]
    internal static class SystemNotificationAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(SystemNotification __instance)
        {
            QuizAndUiPatchHelper.TranslateSystemNotifications(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(SystemNotification), nameof(SystemNotification.PlayNotificationByID), new[] { typeof(string) })]
    internal static class SystemNotificationPlayByIdPatch
    {
        [HarmonyPrefix]
        private static void Prefix(SystemNotification __instance)
        {
            QuizAndUiPatchHelper.TranslateSystemNotifications(__instance, TranslationRuntime.Instance);
        }
    }
}
