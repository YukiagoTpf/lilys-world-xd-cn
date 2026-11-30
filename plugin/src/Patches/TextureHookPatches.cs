using System;
using HarmonyLib;
using LilysWorldCN.Core;
using LilysWorldCN.Plugin;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Patches
{
    [HarmonyPatch(typeof(Image), "set_sprite", new[] { typeof(Sprite) })]
    internal static class UiImageSetSpritePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Image __instance, ref Sprite value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || value == null || rt.Textures.IsInTextureMutation)
            {
                return;
            }

            if (!rt.Textures.TryEnterTextureMutation(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                Sprite replaced = rt.Textures.TryGetReplacementSprite(value, __instance);
                if (replaced != null)
                {
                    value = replaced;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(UiImageSetSpritePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(Image), "OnEnable")]
    internal static class UiImageOnEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(Image __instance)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || __instance == null || __instance.sprite == null || rt.Textures.IsInTextureMutation)
            {
                return;
            }

            if (!rt.Textures.TryEnterTextureMutation(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                Sprite replaced = rt.Textures.TryGetReplacementSprite(__instance.sprite, __instance);
                if (replaced != null && !ReferenceEquals(__instance.sprite, replaced))
                {
                    __instance.sprite = replaced;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(UiImageOnEnablePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(RawImage), "set_texture", new[] { typeof(Texture) })]
    internal static class UiRawImageSetTexturePatch
    {
        [HarmonyPrefix]
        private static void Prefix(RawImage __instance, ref Texture value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || value == null || rt.Textures.IsInTextureMutation)
            {
                return;
            }

            if (!rt.Textures.TryEnterTextureMutation(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                Texture2D replaced = rt.Textures.TryGetReplacementTexture(value, __instance);
                if (replaced != null)
                {
                    value = replaced;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(UiRawImageSetTexturePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    [HarmonyPatch(typeof(SpriteRenderer), "set_sprite", new[] { typeof(Sprite) })]
    internal static class SpriteRendererSetSpritePatch
    {
        [HarmonyPrefix]
        private static void Prefix(SpriteRenderer __instance, ref Sprite value)
        {
            var rt = TranslationRuntime.Instance;
            if (rt == null || !rt.IsActive || value == null || rt.Textures.IsInTextureMutation)
            {
                return;
            }

            if (!rt.Textures.TryEnterTextureMutation(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                Sprite replaced = rt.Textures.TryGetReplacementSprite(value, __instance);
                if (replaced != null)
                {
                    value = replaced;
                }
            }
            catch (Exception ex)
            {
                rt.LogPatchException(nameof(SpriteRendererSetSpritePatch), ex);
            }
            finally
            {
                scope.Dispose();
            }
        }
    }
}
