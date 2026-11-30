using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Patches
{
    /// <summary>
    /// 统一处理全部视频字幕、6 大硬编码音频播放器字幕（152 条）、PhoneDialer 语音信箱字幕（9 条）
    /// 以及 6 个脚本的 chineseFont == null 空指针修复（特别是 level4 的 VoicePlayerThree）。
    /// </summary>
    internal static class SubtitlePatchHelper
    {
        private static readonly FieldInfo VideoSubtitlesListField = AccessTools.Field(typeof(VideoSubtitles), "subtitles");
        private static readonly FieldInfo VideoSubtitlesChineseFontField = AccessTools.Field(typeof(VideoSubtitles), "chineseFont");
        private static readonly FieldInfo VideoSubtitlesPlayerField = AccessTools.Field(typeof(VideoSubtitles), "videoPlayer");

        private static readonly FieldInfo AudioPlayerDictField = AccessTools.Field(typeof(AudioPlayer), "subtitleDictionary");
        private static readonly FieldInfo AudioPlayerChineseFontField = AccessTools.Field(typeof(AudioPlayer), "chineseFont");

        private static readonly FieldInfo VoicePlayDictField = AccessTools.Field(typeof(VoicePlay), "subtitleDictionary");
        private static readonly FieldInfo VoicePlayChineseFontField = AccessTools.Field(typeof(VoicePlay), "chineseFont");

        private static readonly FieldInfo VoicePlayerThreeDictField = AccessTools.Field(typeof(VoicePlayerThree), "subtitleDictionary");
        private static readonly FieldInfo VoicePlayerThreeChineseFontField = AccessTools.Field(typeof(VoicePlayerThree), "chineseFont");

        private static readonly FieldInfo VoicePlayIrisDictField = AccessTools.Field(typeof(VoicePlayIris), "subtitleDictionary");
        private static readonly FieldInfo VoicePlayIrisChineseFontField = AccessTools.Field(typeof(VoicePlayIris), "chineseFont");
        private static readonly FieldInfo VoicePlayIrisSongTitlesField = AccessTools.Field(typeof(VoicePlayIris), "songTitles");

        private static readonly FieldInfo MeditationDictField = AccessTools.Field(typeof(MeditationPlayer), "subtitleDictionary");
        private static readonly FieldInfo MeditationChineseFontField = AccessTools.Field(typeof(MeditationPlayer), "chineseFont");

        private static readonly FieldInfo VoiceNoteSet1Field = AccessTools.Field(typeof(VoiceNotePlayer), "subtitlesSet1");
        private static readonly FieldInfo VoiceNoteSet2Field = AccessTools.Field(typeof(VoiceNotePlayer), "subtitlesSet2");
        private static readonly FieldInfo VoiceNoteSet3Field = AccessTools.Field(typeof(VoiceNotePlayer), "subtitlesSet3");
        private static readonly FieldInfo VoiceNoteChineseFontField = AccessTools.Field(typeof(VoiceNotePlayer), "chineseFont");

        private static readonly FieldInfo PhoneDialerSubtitlesField = AccessTools.Field(typeof(PhoneDialer), "voicemailSubtitles");
        private static readonly FieldInfo PhoneDialerChineseFontField = AccessTools.Field(typeof(PhoneDialer), "chineseFont");
        private static readonly FieldInfo PhoneDialerErrorTextField = AccessTools.Field(typeof(PhoneDialer), "errorText");

        private static readonly FieldInfo VideoUiPlayPauseLabelField = AccessTools.Field(typeof(SimpleVideoPlayerUI), "playPauseLabel");
        private static readonly FieldInfo VideoUiScrubPlayPauseLabelField = AccessTools.Field(typeof(SimpleVideoPlayerUIScrubFix), "playPauseLabel");

        internal static void RepairChineseFontField(object instance, FieldInfo chineseFontField, TranslationRuntime rt)
        {
            if (instance == null || chineseFontField == null || rt == null)
            {
                return;
            }

            try
            {
                TMP_FontAsset cur = chineseFontField.GetValue(instance) as TMP_FontAsset;
                TMP_FontAsset safe = rt.Fonts.ResolveSafeChineseFont(cur, rt.Store);
                if (safe != null && !ReferenceEquals(cur, safe))
                {
                    chineseFontField.SetValue(instance, safe);
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.RepairChineseFontField", ex);
            }
        }

        internal static void PatchVideoSubtitles(VideoSubtitles vs, TranslationRuntime rt)
        {
            if (vs == null || rt == null || !rt.IsActive)
            {
                return;
            }

            try
            {
                RepairChineseFontField(vs, VideoSubtitlesChineseFontField, rt);

                if (VideoSubtitlesListField?.GetValue(vs) is VideoSubtitleEntry[] entries)
                {
                    UnityEngine.Video.VideoPlayer vp = VideoSubtitlesPlayerField?.GetValue(vs) as UnityEngine.Video.VideoPlayer;
                    string clipKey = (vp != null && vp.clip != null && !string.IsNullOrEmpty(vp.clip.name))
                        ? vp.clip.name
                        : UnityHierarchyHelper.GetHierarchyPath(vs.transform);

                    for (int i = 0; i < entries.Length; i++)
                    {
                        VideoSubtitleEntry e = entries[i];
                        if (e == null || string.IsNullOrEmpty(e.englishText))
                        {
                            continue;
                        }

                        if (rt.Store.TryTranslateComponent(
                                ComponentTranslations.BucketVideoSubtitles,
                                clipKey,
                                e.englishText,
                                out string zh) &&
                            !string.IsNullOrEmpty(zh))
                        {
                            e.chineseText = zh;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchVideoSubtitles", ex);
            }
        }

        internal static void PatchAudioPlayer(AudioPlayer ap, TranslationRuntime rt)
        {
            if (ap == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(ap, AudioPlayerChineseFontField, rt);
                PatchSubtitleDictionary(AudioPlayerDictField?.GetValue(ap) as IDictionary, "AudioPlayer", rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchAudioPlayer", ex);
            }
        }

        internal static void PatchVoicePlay(VoicePlay vp, TranslationRuntime rt)
        {
            if (vp == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(vp, VoicePlayChineseFontField, rt);
                PatchSubtitleDictionary(VoicePlayDictField?.GetValue(vp) as IDictionary, "VoicePlay", rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchVoicePlay", ex);
            }
        }

        internal static void PatchVoicePlayerThree(VoicePlayerThree vp3, TranslationRuntime rt)
        {
            if (vp3 == null || rt == null || !rt.IsActive) return;
            try
            {
                // 重点修复 level4 pid=32824 未绑定 chineseFont 的空指针与缺字问题
                RepairChineseFontField(vp3, VoicePlayerThreeChineseFontField, rt);
                PatchSubtitleDictionary(VoicePlayerThreeDictField?.GetValue(vp3) as IDictionary, "VoicePlayerThree", rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchVoicePlayerThree", ex);
            }
        }

        internal static void PatchVoicePlayIris(VoicePlayIris iris, TranslationRuntime rt)
        {
            if (iris == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(iris, VoicePlayIrisChineseFontField, rt);
                PatchSubtitleDictionary(VoicePlayIrisDictField?.GetValue(iris) as IDictionary, "VoicePlayIris", rt);

                if (VoicePlayIrisSongTitlesField?.GetValue(iris) is string[] titles)
                {
                    for (int i = 0; i < titles.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(titles[i]) &&
                            rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "VoicePlayIris", titles[i], out string zh))
                        {
                            titles[i] = zh;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchVoicePlayIris", ex);
            }
        }

        internal static void PatchMeditationPlayer(MeditationPlayer mp, TranslationRuntime rt)
        {
            if (mp == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(mp, MeditationChineseFontField, rt);
                PatchSubtitleDictionary(MeditationDictField?.GetValue(mp) as IDictionary, "MeditationPlayer", rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchMeditationPlayer", ex);
            }
        }

        internal static void PatchVoiceNotePlayer(VoiceNotePlayer vnp, TranslationRuntime rt)
        {
            if (vnp == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(vnp, VoiceNoteChineseFontField, rt);

                PatchSubtitleArray(VoiceNoteSet1Field?.GetValue(vnp) as Array, "VoiceNotePlayer", rt);
                PatchSubtitleArray(VoiceNoteSet2Field?.GetValue(vnp) as Array, "VoiceNotePlayer", rt);
                PatchSubtitleArray(VoiceNoteSet3Field?.GetValue(vnp) as Array, "VoiceNotePlayer", rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchVoiceNotePlayer", ex);
            }
        }

        internal static void PatchPhoneDialer(PhoneDialer pd, TranslationRuntime rt)
        {
            if (pd == null || rt == null || !rt.IsActive) return;
            try
            {
                RepairChineseFontField(pd, PhoneDialerChineseFontField, rt);

                if (PhoneDialerSubtitlesField?.GetValue(pd) is SubtitleEntry[] entries)
                {
                    for (int i = 0; i < entries.Length; i++)
                    {
                        SubtitleEntry e = entries[i];
                        if (e == null || string.IsNullOrEmpty(e.text)) continue;

                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketPhoneDialer, "PhoneDialer", e.text, out string zh) &&
                            !string.IsNullOrEmpty(zh))
                        {
                            e.chineseText = zh;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchPhoneDialer", ex);
            }
        }

        internal static void PatchPhoneDialerErrorText(PhoneDialer pd, TranslationRuntime rt)
        {
            if (pd == null || rt == null || !rt.IsActive || TranslationRuntime.IsInPluginMutation) return;
            try
            {
                if (PhoneDialerErrorTextField?.GetValue(pd) is TextMeshProUGUI err &&
                    !string.IsNullOrEmpty(err.text))
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketPhoneDialer, "PhoneDialer.Call", err.text, out string zh))
                        {
                            err.text = zh;
                        }
                        rt.Fonts.EnsureFontForTmpText(err, rt.Store);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchPhoneDialerErrorText", ex);
            }
        }

        internal static void PatchPlayPauseLabel(Text label, TranslationRuntime rt)
        {
            if (label == null || rt == null || !rt.IsActive || TranslationRuntime.IsInPluginMutation || string.IsNullOrEmpty(label.text))
            {
                return;
            }

            try
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "SimpleVideoPlayerUI", label.text, out string zh) &&
                        !string.IsNullOrEmpty(zh))
                    {
                        label.text = zh;
                        rt.Fonts.EnsureLegacyUiTextFont(label, zh);
                    }
                    else
                    {
                        rt.Fonts.EnsureLegacyUiTextFont(label, label.text);
                    }
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException("SubtitlePatchHelper.PatchPlayPauseLabel", ex);
            }
        }

        internal static void RefreshAllLiveMediaPlayers(TranslationRuntime rt)
        {
            if (rt == null || !rt.IsActive) return;

            foreach (var vs in Resources.FindObjectsOfTypeAll<VideoSubtitles>())
                if (vs != null && TranslationRuntime.IsSceneObject(vs.gameObject)) PatchVideoSubtitles(vs, rt);
            foreach (var ap in Resources.FindObjectsOfTypeAll<AudioPlayer>())
                if (ap != null && TranslationRuntime.IsSceneObject(ap.gameObject)) PatchAudioPlayer(ap, rt);
            foreach (var vp in Resources.FindObjectsOfTypeAll<VoicePlay>())
                if (vp != null && TranslationRuntime.IsSceneObject(vp.gameObject)) PatchVoicePlay(vp, rt);
            foreach (var vp3 in Resources.FindObjectsOfTypeAll<VoicePlayerThree>())
                if (vp3 != null && TranslationRuntime.IsSceneObject(vp3.gameObject)) PatchVoicePlayerThree(vp3, rt);
            foreach (var iris in Resources.FindObjectsOfTypeAll<VoicePlayIris>())
                if (iris != null && TranslationRuntime.IsSceneObject(iris.gameObject)) PatchVoicePlayIris(iris, rt);
            foreach (var mp in Resources.FindObjectsOfTypeAll<MeditationPlayer>())
                if (mp != null && TranslationRuntime.IsSceneObject(mp.gameObject)) PatchMeditationPlayer(mp, rt);
            foreach (var vnp in Resources.FindObjectsOfTypeAll<VoiceNotePlayer>())
                if (vnp != null && TranslationRuntime.IsSceneObject(vnp.gameObject)) PatchVoiceNotePlayer(vnp, rt);
            foreach (var pd in Resources.FindObjectsOfTypeAll<PhoneDialer>())
                if (pd != null && TranslationRuntime.IsSceneObject(pd.gameObject)) PatchPhoneDialer(pd, rt);
        }

        private static void PatchSubtitleDictionary(IDictionary dict, string ownerName, TranslationRuntime rt)
        {
            if (dict == null) return;
            foreach (DictionaryEntry kv in dict)
            {
                if (kv.Value is Array arr)
                {
                    PatchSubtitleArray(arr, ownerName, rt);
                }
            }
        }

        private static void PatchSubtitleArray(Array arr, string ownerName, TranslationRuntime rt)
        {
            if (arr == null || arr.Length == 0) return;

            for (int i = 0; i < arr.Length; i++)
            {
                object item = arr.GetValue(i);
                if (item == null) continue;

                switch (item)
                {
                    case SubtitleEntry s1:
                        TranslateEntry(ownerName, s1.text, ref s1.chineseText, rt);
                        break;
                    case SubtitleEntries s2:
                        TranslateEntry(ownerName, s2.text, ref s2.chineseText, rt);
                        break;
                    case SubtitleEntriesTwo s3:
                        TranslateEntry(ownerName, s3.text, ref s3.chineseText, rt);
                        break;
                    case SubtitleEntriesIris s4:
                        TranslateEntry(ownerName, s4.text, ref s4.chineseText, rt);
                        break;
                    case SubtitleEntriesNew s5:
                        TranslateEntry(ownerName, s5.text, ref s5.chineseText, rt);
                        break;
                }
            }
        }

        private static void TranslateEntry(string ownerName, string enText, ref string zhField, TranslationRuntime rt)
        {
            if (string.IsNullOrEmpty(enText))
            {
                return;
            }

            if (rt.Store.TryTranslateComponent(ComponentTranslations.BucketSubtitleEntries, ownerName, enText, out string zh) &&
                !string.IsNullOrEmpty(zh))
            {
                zhField = zh;
            }
            else if (string.Equals(zhField, "这里记", StringComparison.Ordinal))
            {
                // 清除 AudioPlayer / VoicePlay 第 1 条残缺脏译文，避免未提供译文时暴露 "这里记"
                zhField = string.Empty;
            }
        }

        internal static Text GetVideoUiPlayPauseLabel(SimpleVideoPlayerUI ui) =>
            VideoUiPlayPauseLabelField?.GetValue(ui) as Text;

        internal static Text GetVideoUiScrubPlayPauseLabel(SimpleVideoPlayerUIScrubFix ui) =>
            VideoUiScrubPlayPauseLabelField?.GetValue(ui) as Text;
    }

    [HarmonyPatch(typeof(VideoSubtitles), "Awake")]
    internal static class VideoSubtitlesAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(VideoSubtitles __instance)
        {
            SubtitlePatchHelper.PatchVideoSubtitles(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(AudioPlayer), "Start")]
    internal static class AudioPlayerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(AudioPlayer __instance)
        {
            SubtitlePatchHelper.PatchAudioPlayer(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(VoicePlay), "Start")]
    internal static class VoicePlayStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(VoicePlay __instance)
        {
            SubtitlePatchHelper.PatchVoicePlay(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(VoicePlayerThree), "Start")]
    internal static class VoicePlayerThreeStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(VoicePlayerThree __instance)
        {
            SubtitlePatchHelper.PatchVoicePlayerThree(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(VoicePlayIris), "Start")]
    internal static class VoicePlayIrisStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(VoicePlayIris __instance)
        {
            SubtitlePatchHelper.PatchVoicePlayIris(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(MeditationPlayer), "Start")]
    internal static class MeditationPlayerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MeditationPlayer __instance)
        {
            SubtitlePatchHelper.PatchMeditationPlayer(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(VoiceNotePlayer), "Awake")]
    internal static class VoiceNotePlayerAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(VoiceNotePlayer __instance)
        {
            SubtitlePatchHelper.PatchVoiceNotePlayer(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(PhoneDialer), "Start")]
    internal static class PhoneDialerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PhoneDialer __instance)
        {
            SubtitlePatchHelper.PatchPhoneDialer(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(PhoneDialer), nameof(PhoneDialer.Call))]
    internal static class PhoneDialerCallPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PhoneDialer __instance)
        {
            SubtitlePatchHelper.PatchPhoneDialerErrorText(__instance, TranslationRuntime.Instance);
        }
    }

    [HarmonyPatch(typeof(SimpleVideoPlayerUI), "UpdatePlayPauseVisuals")]
    internal static class SimpleVideoPlayerUiVisualsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleVideoPlayerUI __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null) return;
            try
            {
                SubtitlePatchHelper.PatchPlayPauseLabel(SubtitlePatchHelper.GetVideoUiPlayPauseLabel(__instance), rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SimpleVideoPlayerUiVisualsPatch), ex);
            }
        }
    }

    [HarmonyPatch(typeof(SimpleVideoPlayerUIScrubFix), "UpdatePlayPauseVisuals")]
    internal static class SimpleVideoPlayerUiScrubVisualsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SimpleVideoPlayerUIScrubFix __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null) return;
            try
            {
                SubtitlePatchHelper.PatchPlayPauseLabel(SubtitlePatchHelper.GetVideoUiScrubPlayPauseLabel(__instance), rt);
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SimpleVideoPlayerUiScrubVisualsPatch), ex);
            }
        }
    }
}
