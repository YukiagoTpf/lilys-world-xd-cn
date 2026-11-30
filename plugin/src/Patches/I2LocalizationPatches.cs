using System;
using System.Reflection;
using HarmonyLib;
using I2.Loc;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Patches
{
    internal static class I2PatchHelper
    {
        private const string SimplifiedChineseLanguageName = "Chinese (Simplified)";

        // 直接读取私有静态字段 mCurrentLanguage，彻底规避 LocalizationManager.get_CurrentLanguage() 在 IL_0000 再次回调 InitializeIfNeeded()
        private static readonly FieldInfo CurrentLanguageField =
            AccessTools.Field(typeof(LocalizationManager), "mCurrentLanguage");

        private static readonly I2BootstrapState BootstrapState = new I2BootstrapState();
        private static readonly TermCycleReentryGate TryGetTranslationGate = new TermCycleReentryGate(maxDepth: 4);
        private static readonly ReentryGate OnLocalizeGate = new ReentryGate(maxDepth: 1);

        internal static bool ShouldSkipInitPostfix()
        {
            return BootstrapState.ShouldSkipInitPostfix();
        }

        internal static void ResetBootstrapState()
        {
            BootstrapState.ResetForReload();
        }

        internal static bool TryEnterTranslationScope(string term, out TermCycleReentryGate.Scope scope)
        {
            return TryGetTranslationGate.TryEnter(term, out scope);
        }

        internal static bool TryEnterOnLocalizeScope(out ReentryGate.Scope scope)
        {
            return OnLocalizeGate.TryEnter(out scope);
        }

        internal static string ReadCurrentLanguageRaw()
        {
            try
            {
                return CurrentLanguageField?.GetValue(null) as string;
            }
            catch
            {
                return null;
            }
        }

        internal static void FixI2ChineseLanguageMetadataAndEnsureChinese(
            TranslationRuntime rt,
            bool fromInitPostfix = false)
        {
            if (rt == null || !rt.IsActive)
            {
                return;
            }

            bool hasLoadedSources = LocalizationManager.Sources != null && LocalizationManager.Sources.Count > 0;
            string currentLangRaw = ReadCurrentLanguageRaw();
            bool hasCurrentLanguage = !string.IsNullOrEmpty(currentLangRaw);

            // 严格单线程非重入保护：确保 set_CurrentLanguage -> InitializeIfNeeded -> LocalizeAll -> OnLocalize -> get_CurrentLanguage -> InitializeIfNeeded
            // 绝对无法再次进入此方法导致栈溢出（StackOverflowException / ntdll 0xc0000005）
            BootstrapState.TryRunProtected(fromInitPostfix, hasLoadedSources, hasCurrentLanguage, () =>
            {
                try
                {
                    var sources = LocalizationManager.Sources;
                    bool sourcesReady = sources != null && sources.Count > 0;

                    // 1. 修复 resources.assets 中 I2Languages 中文列代码误设为 "av"（阿瓦尔语）的问题
                    if (sourcesReady && !BootstrapState.IsLanguageCodeFixed)
                    {
                        for (int s = 0; s < sources.Count; s++)
                        {
                            LanguageSourceData src = sources[s];
                            if (src?.mLanguages == null)
                            {
                                continue;
                            }

                            for (int i = 0; i < src.mLanguages.Count; i++)
                            {
                                LanguageData lang = src.mLanguages[i];
                                if (lang != null &&
                                    lang.Name != null &&
                                    lang.Name.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                    string.Equals(lang.Code, "av", StringComparison.OrdinalIgnoreCase))
                                {
                                    lang.Code = "zh-CN";
                                }
                            }
                        }

                        BootstrapState.MarkLanguageCodeFixed();
                    }

                    // 2. 首次 I2Languages 就绪（或显式场景刷新）时挂载动态中文字体回退，避免每次 InitializeIfNeeded 热路径反复全量扫描
                    if (!fromInitPostfix || !BootstrapState.IsFontsAttachedAfterInit)
                    {
                        rt.Fonts.AttachFallbacksToGlobalAndAllLoadedFonts(rt.Store);
                        if (sourcesReady)
                        {
                            BootstrapState.MarkFontsAttachedAfterInit();
                        }
                    }

                    // 3. 切到简体中文：initialize=false 绝不触发 InitializeIfNeeded；直接读取 mCurrentLanguage 字段绝不调用 get_CurrentLanguage()
                    if (sourcesReady && rt.Config.AutoSwitchI2ToChinese.Value)
                    {
                        bool hasChinese = LocalizationManager.HasLanguage(
                            SimplifiedChineseLanguageName,
                            AllowDiscartingRegion: true,
                            Initialize: false,
                            SkipDisabled: true);

                        string rawLang = ReadCurrentLanguageRaw();
                        if (hasChinese &&
                            !string.Equals(rawLang, SimplifiedChineseLanguageName, StringComparison.Ordinal))
                        {
                            // set_CurrentLanguage 内部会再次调用 InitializeIfNeeded/LocalizeAll，
                            // 由于当前正处于 BootstrapState 重入保护期内，所有嵌套回调会立即安全跳过
                            LocalizationManager.CurrentLanguage = SimplifiedChineseLanguageName;
                        }
                    }

                    if (sourcesReady && hasCurrentLanguage)
                    {
                        BootstrapState.MarkInitialBootstrapCompleted();
                    }
                }
                catch (Exception ex)
                {
                    rt.LogPatchException("I2PatchHelper.FixI2ChineseLanguageMetadataAndEnsureChinese", ex);
                }
            });
        }

        internal static bool IsKnownI2GarbagePlaceholder(string term, string translation)
        {
            if (!string.Equals(translation, "你好", StringComparison.Ordinal))
            {
                return false;
            }

            // 逆向实测：原版 I2Languages 中文列仅有 4 条正文且全是开发占位词 "你好"
            return string.Equals(term, "new year's resolutions!!", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(term, "IRIS I'M DELETING THIS", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(term, "Chinese", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(term, "english", StringComparison.OrdinalIgnoreCase);
        }
    }

    [HarmonyPatch(typeof(LocalizationManager), nameof(LocalizationManager.InitializeIfNeeded))]
    internal static class I2LocalizationManagerInitPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            // O(1) 快速短路：初始化引导完成后或处于重入调用栈内时立即返回，零开销且 100% 免疫栈溢出
            if (I2PatchHelper.ShouldSkipInitPostfix())
            {
                return;
            }

            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive)
            {
                return;
            }

            try
            {
                I2PatchHelper.FixI2ChineseLanguageMetadataAndEnsureChinese(rt, fromInitPostfix: true);
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(I2LocalizationManagerInitPatch), ex);
            }
        }
    }

    [HarmonyPatch(
        typeof(LocalizationManager),
        nameof(LocalizationManager.TryGetTranslation),
        new[]
        {
            typeof(string),
            typeof(string),
            typeof(bool),
            typeof(int),
            typeof(bool),
            typeof(bool),
            typeof(GameObject),
            typeof(string),
            typeof(bool)
        },
        new[]
        {
            ArgumentType.Normal,
            ArgumentType.Out,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal
        })]
    internal static class I2LocalizationManagerTryGetTranslationPatch
    {
        [HarmonyPostfix]
        private static void Postfix(
            string Term,
            ref string Translation,
            bool applyParameters,
            GameObject localParametersRoot,
            bool allowLocalizedParameters,
            ref bool __result)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || string.IsNullOrEmpty(Term))
            {
                return;
            }

            // 防止 ApplyLocalizationParams 回调 ILocalizationParamsManager 或参数嵌套查表形成无限递归
            if (!I2PatchHelper.TryEnterTranslationScope(Term, out TermCycleReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                // 跳过字体资源 SecondaryTerm（避免破坏 I2 字体对象查找）
                if (!string.IsNullOrEmpty(Translation) &&
                    (Translation.EndsWith(" SDF", StringComparison.OrdinalIgnoreCase) ||
                     Translation.IndexOf("NotoSansSC", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return;
                }

                // 若结果是原版残留的测试脏值 "你好"，回退查英文原文再查翻译包
                string sourceCandidate = Translation;
                if (I2PatchHelper.IsKnownI2GarbagePlaceholder(Term, Translation))
                {
                    sourceCandidate = Term;
                }

                if (rt.Store.TryTranslateI2(Term, sourceCandidate, out string translated) &&
                    !string.IsNullOrEmpty(translated))
                {
                    Translation = translated;
                    if (applyParameters)
                    {
                        try
                        {
                            LocalizationManager.ApplyLocalizationParams(ref Translation, localParametersRoot, allowLocalizedParameters);
                        }
                        catch
                        {
                            // 参数替换异常时保留安全译文
                        }
                    }
                    __result = true;
                }
                else if (I2PatchHelper.IsKnownI2GarbagePlaceholder(Term, Translation))
                {
                    // 即使翻译包暂未覆盖这 4 条，也绝不把开发测试占位词 "你好" 展示给玩家
                    Translation = Term;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(I2LocalizationManagerTryGetTranslationPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(Localize), nameof(Localize.OnLocalize), new[] { typeof(bool) })]
    internal static class I2LocalizeOnLocalizePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Localize __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            if (!I2PatchHelper.TryEnterOnLocalizeScope(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    TMP_Text tmp = __instance.GetComponent<TMP_Text>();
                    if (tmp != null)
                    {
                        rt.Fonts.EnsureFontForTmpText(tmp, rt.Store);
                    }

                    Text uiText = __instance.GetComponent<Text>();
                    if (uiText != null)
                    {
                        rt.Fonts.EnsureLegacyUiTextFont(uiText, uiText.text);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(I2LocalizeOnLocalizePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }
}
