using System;
using System.Reflection;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Patches
{
    internal static class TextPatchHelper
    {
        internal static readonly ReentryGate SetFontGate = new ReentryGate(maxDepth: 1);
        internal static readonly ReentryGate DropdownGate = new ReentryGate(maxDepth: 1);

        internal static bool ShouldSkipManagedTmp(TMP_Text tmp)
        {
            if (tmp == null)
            {
                return true;
            }

            bool isInputDisplay = UnityHierarchyHelper.IsInputFieldDisplayText(tmp);
            if (isInputDisplay)
            {
                return true;
            }

            // 仅跳过处于激活启用状态的 RadiantPathSystemAwareness.displayText 本身，
            // 避免误伤其子树下的静态标签（如 PopUpCanvas/IsThisYouText）及禁用态 RPSA（如 ScaryPopUpCanvas (1)）。
            var rpsa = tmp.GetComponentInParent<RadiantPathSystemAwareness>(true);
            bool hasRpsa = rpsa != null;
            return ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: hasRpsa,
                isRpsaActiveAndEnabled: hasRpsa && rpsa.isActiveAndEnabled,
                rpsaDisplayText: hasRpsa ? rpsa.displayText : null,
                targetTmp: tmp);
        }

        internal static void TryTranslateTmpComponent(TMP_Text tmp)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || tmp == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    rt.Fonts.EnsureFontForTmpText(tmp, rt.Store);

                    if (ShouldSkipManagedTmp(tmp))
                    {
                        return;
                    }

                    string current = tmp.text;
                    if (string.IsNullOrEmpty(current))
                    {
                        return;
                    }

                    string scene = UnityHierarchyHelper.GetSceneName(tmp);
                    string path = UnityHierarchyHelper.GetHierarchyPath(tmp.transform);
                    if (rt.Store.TryTranslateSceneText(scene, path, current, out string translated) &&
                        !string.Equals(translated, current, StringComparison.Ordinal))
                    {
                        tmp.text = translated;
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("TextPatchHelper.TryTranslateTmpComponent", ex);
            }
        }

        internal static void TryTranslateTmpArgument(TMP_Text tmp, ref string value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || tmp == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    rt.Fonts.EnsureFontForTmpText(tmp, rt.Store);

                    if (string.IsNullOrEmpty(value) || ShouldSkipManagedTmp(tmp))
                    {
                        return;
                    }

                    string scene = UnityHierarchyHelper.GetSceneName(tmp);
                    string path = UnityHierarchyHelper.GetHierarchyPath(tmp.transform);
                    if (rt.Store.TryTranslateSceneText(scene, path, value, out string translated) &&
                        !string.IsNullOrEmpty(translated))
                    {
                        value = translated;
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("TextPatchHelper.TryTranslateTmpArgument", ex);
            }
        }

        internal static void TryTranslateLegacyUiText(Text uiText)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || uiText == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    if (UnityHierarchyHelper.IsInputFieldDisplayText(uiText))
                    {
                        return;
                    }

                    string current = uiText.text;
                    if (string.IsNullOrEmpty(current))
                    {
                        return;
                    }

                    string scene = UnityHierarchyHelper.GetSceneName(uiText);
                    string path = UnityHierarchyHelper.GetHierarchyPath(uiText.transform);
                    if (rt.Store.TryTranslateSceneText(scene, path, current, out string translated) &&
                        !string.Equals(translated, current, StringComparison.Ordinal))
                    {
                        uiText.text = translated;
                        rt.Fonts.EnsureLegacyUiTextFont(uiText, translated);
                    }
                    else
                    {
                        rt.Fonts.EnsureLegacyUiTextFont(uiText, current);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("TextPatchHelper.TryTranslateLegacyUiText", ex);
            }
        }
    }

    [HarmonyPatch(typeof(TMP_Text), "set_text", new[] { typeof(string) })]
    internal static class TmpTextSetTextPropertyPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_Text __instance, ref string value)
        {
            TextPatchHelper.TryTranslateTmpArgument(__instance, ref value);
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.SetText), new[] { typeof(string), typeof(bool) })]
    internal static class TmpTextSetTextMethodPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_Text __instance, ref string sourceText)
        {
            TextPatchHelper.TryTranslateTmpArgument(__instance, ref sourceText);
        }
    }

    [HarmonyPatch(typeof(TMP_Text), "set_font", new[] { typeof(TMP_FontAsset) })]
    internal static class TmpTextSetFontPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref TMP_FontAsset value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive)
            {
                return;
            }

            if (!TextPatchHelper.SetFontGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                if (value == null)
                {
                    // 防止 VoicePlayerThree (level4) 等未绑 chineseFont 的脚本将字体置为 null
                    TMP_FontAsset fallback = rt.Fonts.PrimaryChineseFallback;
                    if (fallback != null)
                    {
                        value = fallback;
                    }
                    return;
                }

                rt.Fonts.EnsureFallbackForFontAsset(value, rt.Store);
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TmpTextSetFontPatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(TextMeshProUGUI), "Awake")]
    internal static class TextMeshProUguiAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TextMeshProUGUI __instance)
        {
            TextPatchHelper.TryTranslateTmpComponent(__instance);
        }
    }

    [HarmonyPatch(typeof(TextMeshProUGUI), "OnEnable")]
    internal static class TextMeshProUguiOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TextMeshProUGUI __instance)
        {
            TextPatchHelper.TryTranslateTmpComponent(__instance);
        }
    }

    [HarmonyPatch(typeof(TextMeshPro), "Awake")]
    internal static class TextMeshPro3DAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TextMeshPro __instance)
        {
            TextPatchHelper.TryTranslateTmpComponent(__instance);
        }
    }

    [HarmonyPatch(typeof(TextMeshPro), "OnEnable")]
    internal static class TextMeshPro3DOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TextMeshPro __instance)
        {
            TextPatchHelper.TryTranslateTmpComponent(__instance);
        }
    }

    [HarmonyPatch(typeof(TMPFontEnforcer), nameof(TMPFontEnforcer.ForceFont))]
    internal static class TmpFontEnforcerForceFontPatch
    {
        private static readonly FieldInfo FontToForceField =
            AccessTools.Field(typeof(TMPFontEnforcer), "fontToForce");

        [HarmonyPostfix]
        private static void Postfix(TMPFontEnforcer __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null)
            {
                return;
            }

            try
            {
                if (FontToForceField?.GetValue(__instance) is TMP_FontAsset forced && forced != null)
                {
                    rt.Fonts.EnsureFallbackForFontAsset(forced, rt.Store);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TmpFontEnforcerForceFontPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(ButtonTextChanger), nameof(ButtonTextChanger.UpdateSelectedSongTitle))]
    internal static class ButtonTextChangerUpdateTitlePatch
    {
        private static readonly FieldInfo SelectedSongTitleField =
            AccessTools.Field(typeof(ButtonTextChanger), "selectedSongTitle");

        [HarmonyPostfix]
        private static void Postfix(ButtonTextChanger __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            try
            {
                if (SelectedSongTitleField?.GetValue(__instance) is TextMeshProUGUI title &&
                    !string.IsNullOrEmpty(title.text))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        if (rt.Store.TryTranslateComponent(
                                ComponentTranslations.BucketUiMisc,
                                "ButtonTextChanger",
                                title.text,
                                out string translated))
                        {
                            title.text = translated;
                        }
                        rt.Fonts.EnsureFontForTmpText(title, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(ButtonTextChangerUpdateTitlePatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.RefreshShownValue))]
    internal static class TmpDropdownRefreshShownValuePatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_Dropdown __instance)
        {
            TranslateDropdownOptions(__instance);
        }

        internal static void TranslateDropdownOptions(TMP_Dropdown dropdown)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || dropdown == null || dropdown.options == null)
            {
                return;
            }

            if (!TextPatchHelper.DropdownGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                for (int i = 0; i < dropdown.options.Count; i++)
                {
                    TMP_Dropdown.OptionData opt = dropdown.options[i];
                    if (opt == null || string.IsNullOrEmpty(opt.text))
                    {
                        continue;
                    }

                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TMP_Dropdown", opt.text, out string zh) &&
                        !string.IsNullOrEmpty(zh))
                    {
                        opt.text = zh;
                    }
                }

                using (TranslationRuntime.EnterMutationScope())
                {
                    if (dropdown.captionText != null)
                    {
                        rt.Fonts.EnsureFontForTmpText(dropdown.captionText, rt.Store);
                    }
                    if (dropdown.itemText != null)
                    {
                        rt.Fonts.EnsureFontForTmpText(dropdown.itemText, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(TmpDropdownRefreshShownValuePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.Show))]
    internal static class TmpDropdownShowPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TMP_Dropdown __instance)
        {
            TmpDropdownRefreshShownValuePatch.TranslateDropdownOptions(__instance);
        }
    }

    [HarmonyPatch(typeof(Text), "set_text", new[] { typeof(string) })]
    internal static class LegacyUiTextSetTextPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Text __instance, ref string value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || TranslationRuntime.IsInPluginMutation)
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    if (string.IsNullOrEmpty(value) || UnityHierarchyHelper.IsInputFieldDisplayText(__instance))
                    {
                        return;
                    }

                    string scene = UnityHierarchyHelper.GetSceneName(__instance);
                    string path = UnityHierarchyHelper.GetHierarchyPath(__instance.transform);
                    if (rt.Store.TryTranslateSceneText(scene, path, value, out string translated) &&
                        !string.IsNullOrEmpty(translated))
                    {
                        value = translated;
                    }

                    rt.Fonts.EnsureLegacyUiTextFont(__instance, value);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(LegacyUiTextSetTextPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(Text), "OnEnable")]
    internal static class LegacyUiTextOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Text __instance)
        {
            TextPatchHelper.TryTranslateLegacyUiText(__instance);
        }
    }
}
