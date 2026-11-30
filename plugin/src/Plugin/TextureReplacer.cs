using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using LilysWorldCN.Core;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Plugin
{
    /// <summary>
    /// 按场景路径 / 名称+分辨率+内容哈希 / 名称+分辨率 / 贴图名 运行时加载外部中文 PNG 替换游戏内 Texture2D / Sprite。
    /// 彻底规避同名不同分辨率（如 Untitled design (12)）及同名同分辨率不同内容（如 Group 181）的误覆写问题，
    /// 并内置每线程贴图 Hook 重入保护与 RenderTexture 安全过滤。
    /// </summary>
    public sealed class TextureReplacer
    {
        private readonly string _texturesDir;
        private readonly PluginConfig _config;
        private readonly ManualLogSource _logger;

        private readonly Dictionary<string, string> _mergedOverrideMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _disambiguatedBaseNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _hashKeyPrefixes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, Texture2D> _loadedTextureCache =
            new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Sprite> _createdSpriteCache =
            new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _textureHash8Cache =
            new Dictionary<int, string>();
        // 记录插件自建的替换 Texture2D / Sprite 实例 ID，防止 set_sprite / set_texture 自重入重复创建对象
        private readonly HashSet<int> _ownedReplacementIds = new HashSet<int>();
        private readonly ReentryGate _textureHookGate = new ReentryGate(maxDepth: 1);

        public TextureReplacer(string texturesDir, PluginConfig config, ManualLogSource logger)
        {
            _texturesDir = texturesDir;
            _config = config;
            _logger = logger;
        }

        public bool IsInTextureMutation => _textureHookGate.IsEntered;

        public bool TryEnterTextureMutation(out ReentryGate.Scope scope)
        {
            return _textureHookGate.TryEnter(out scope);
        }

        public void Reload(TranslationStore store = null)
        {
            _mergedOverrideMap.Clear();
            _textureHash8Cache.Clear();
            ClearCaches();

            // 1. 先合入 pack.json 的 textureOverrides
            if (store != null)
            {
                var packOverrides = store.GetAllTextureOverrides();
                foreach (var kv in packOverrides)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        _mergedOverrideMap[kv.Key.Trim()] = kv.Value.Trim();
                    }
                }
            }

            // 2. 再合入本地 textures/texture_map.json（优先级高于 pack.json，便于热重载调试）
            LoadLocalTextureMap();

            // 3. 构建消歧索引（含 @@WxH 与 @@WxH@@hash8 前缀，保证零无谓哈希计算且阻止同名误覆写）
            ResourceRedirectHelper.BuildTextureDisambiguationIndex(
                _texturesDir,
                _mergedOverrideMap,
                out _disambiguatedBaseNames,
                out _hashKeyPrefixes);
        }

        public int ReplaceInActiveScene(TranslationStore store)
        {
            if (!_config.EnableTextureReplacement.Value)
            {
                return 0;
            }

            if (string.IsNullOrEmpty(_texturesDir) || !Directory.Exists(_texturesDir))
            {
                return 0;
            }

            if (!_textureHookGate.TryEnter(out ReentryGate.Scope scope))
            {
                return 0;
            }

            int replaced = 0;

            try
            {
                // 1. UI Image (Sprite) —— 仅处理真实场景对象，避免修改未实例化 Prefab 资产
                Image[] images = Resources.FindObjectsOfTypeAll<Image>();
                for (int i = 0; i < images.Length; i++)
                {
                    Image img = images[i];
                    if (img == null || img.sprite == null || !TranslationRuntime.IsSceneObject(img.gameObject))
                    {
                        continue;
                    }

                    try
                    {
                        Sprite newSprite = TryGetReplacementSpriteInternal(img.sprite, img);
                        if (newSprite != null && !ReferenceEquals(img.sprite, newSprite))
                        {
                            img.sprite = newSprite;
                            replaced++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"[TextureReplacer] Failed replacing Image sprite on '{img.name}': {ex.Message}");
                    }
                }

                // 2. UI RawImage (Texture)
                RawImage[] rawImages = Resources.FindObjectsOfTypeAll<RawImage>();
                for (int i = 0; i < rawImages.Length; i++)
                {
                    RawImage raw = rawImages[i];
                    if (raw == null || raw.texture == null || !TranslationRuntime.IsSceneObject(raw.gameObject))
                    {
                        continue;
                    }

                    try
                    {
                        Texture2D newTex = TryGetReplacementTextureInternal(raw.texture, raw);
                        if (newTex != null && !ReferenceEquals(raw.texture, newTex))
                        {
                            raw.texture = newTex;
                            replaced++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"[TextureReplacer] Failed replacing RawImage texture on '{raw.name}': {ex.Message}");
                    }
                }

                // 3. 2D SpriteRenderer
                SpriteRenderer[] spriteRenderers = Resources.FindObjectsOfTypeAll<SpriteRenderer>();
                for (int i = 0; i < spriteRenderers.Length; i++)
                {
                    SpriteRenderer sr = spriteRenderers[i];
                    if (sr == null || sr.sprite == null || !TranslationRuntime.IsSceneObject(sr.gameObject))
                    {
                        continue;
                    }

                    try
                    {
                        Sprite newSprite = TryGetReplacementSpriteInternal(sr.sprite, sr);
                        if (newSprite != null && !ReferenceEquals(sr.sprite, newSprite))
                        {
                            sr.sprite = newSprite;
                            replaced++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"[TextureReplacer] Failed replacing SpriteRenderer sprite on '{sr.name}': {ex.Message}");
                    }
                }

                // 4. 3D/Mesh Renderer mainTexture
                Renderer[] renderers = Resources.FindObjectsOfTypeAll<Renderer>();
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || r is SpriteRenderer || !TranslationRuntime.IsSceneObject(r.gameObject))
                    {
                        continue;
                    }

                    try
                    {
                        Material[] mats = r.sharedMaterials;
                        if (mats == null)
                        {
                            continue;
                        }

                        for (int m = 0; m < mats.Length; m++)
                        {
                            Material mat = mats[m];
                            if (mat == null || !mat.HasProperty("_MainTex"))
                            {
                                continue;
                            }

                            Texture tex = mat.mainTexture;
                            if (tex == null)
                            {
                                continue;
                            }

                            Texture2D newTex = TryGetReplacementTextureInternal(tex, r);
                            if (newTex != null && !ReferenceEquals(tex, newTex))
                            {
                                mat.mainTexture = newTex;
                                replaced++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"[TextureReplacer] Failed replacing Renderer material texture on '{r.name}': {ex.Message}");
                    }
                }
            }
            finally
            {
                scope.Dispose();
            }

            if (replaced > 0 && _config.DebugLogging.Value)
            {
                _logger.LogInfo($"[TextureReplacer] Replaced {replaced} texture/sprite reference(s).");
            }

            return replaced;
        }

        public Texture2D TryGetReplacementTexture(Texture originalTex, Component owner = null)
        {
            if (!_config.EnableTextureReplacement.Value || originalTex == null)
            {
                return null;
            }

            return TryGetReplacementTextureInternal(originalTex, owner);
        }

        private Texture2D TryGetReplacementTextureInternal(Texture originalTex, Component owner)
        {
            // 严禁替换或回读实时 GPU RenderTexture（如摄像机目标纹理），防止 D3D11 资源冲突
            if (originalTex == null || originalTex is RenderTexture)
            {
                return null;
            }

            if (_ownedReplacementIds.Contains(originalTex.GetInstanceID()))
            {
                return null;
            }

            string scene = owner != null ? UnityHierarchyHelper.GetSceneName(owner) : string.Empty;
            string path = owner != null ? UnityHierarchyHelper.GetHierarchyPath(owner.transform) : string.Empty;

            var ctx = new TextureLookupContext(
                sceneName: scene,
                hierarchyPath: path,
                spriteName: string.Empty,
                textureName: originalTex.name,
                width: originalTex.width,
                height: originalTex.height,
                contentHash8Provider: () => ComputeTextureHash8Cached(originalTex));

            string filePath = ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(
                _texturesDir,
                in ctx,
                _mergedOverrideMap,
                _disambiguatedBaseNames,
                _hashKeyPrefixes);

            if (string.IsNullOrEmpty(filePath))
            {
                return null;
            }

            return LoadTextureFromFileCached(filePath, ResourceRedirectHelper.CleanUnityAssetName(originalTex.name));
        }

        public Sprite TryGetReplacementSprite(Sprite original, Component owner = null)
        {
            if (!_config.EnableTextureReplacement.Value || original == null)
            {
                return null;
            }

            return TryGetReplacementSpriteInternal(original, owner);
        }

        private Sprite TryGetReplacementSpriteInternal(Sprite original, Component owner)
        {
            if (original == null)
            {
                return null;
            }

            Texture2D underlyingTex = original.texture;
            if (_ownedReplacementIds.Contains(original.GetInstanceID()) ||
                (underlyingTex != null && _ownedReplacementIds.Contains(underlyingTex.GetInstanceID())))
            {
                return null;
            }

            int width = underlyingTex != null ? underlyingTex.width : Mathf.RoundToInt(original.rect.width);
            int height = underlyingTex != null ? underlyingTex.height : Mathf.RoundToInt(original.rect.height);
            string scene = owner != null ? UnityHierarchyHelper.GetSceneName(owner) : string.Empty;
            string path = owner != null ? UnityHierarchyHelper.GetHierarchyPath(owner.transform) : string.Empty;

            var ctx = new TextureLookupContext(
                sceneName: scene,
                hierarchyPath: path,
                spriteName: original.name,
                textureName: underlyingTex != null ? underlyingTex.name : string.Empty,
                width: width,
                height: height,
                contentHash8Provider: () => ComputeTextureHash8Cached(underlyingTex));

            string filePath = ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(
                _texturesDir,
                in ctx,
                _mergedOverrideMap,
                _disambiguatedBaseNames,
                _hashKeyPrefixes);

            if (string.IsNullOrEmpty(filePath))
            {
                return null;
            }

            string cleanName = ResourceRedirectHelper.CleanUnityAssetName(
                underlyingTex != null ? underlyingTex.name : original.name);
            Texture2D replacementTex = LoadTextureFromFileCached(filePath, cleanName);
            if (replacementTex == null)
            {
                return null;
            }

            string cacheKey = $"{replacementTex.GetInstanceID()}_{original.GetInstanceID()}";
            if (_createdSpriteCache.TryGetValue(cacheKey, out Sprite cached) && cached != null)
            {
                return cached;
            }

            Vector2 normalizedPivot = new Vector2(
                original.rect.width > 0 ? original.pivot.x / original.rect.width : 0.5f,
                original.rect.height > 0 ? original.pivot.y / original.rect.height : 0.5f);

            Rect rect = new Rect(0f, 0f, replacementTex.width, replacementTex.height);
            Vector4 border = original.border;
            if (original.rect.width > 0 && original.rect.height > 0)
            {
                float sx = replacementTex.width / original.rect.width;
                float sy = replacementTex.height / original.rect.height;
                border = new Vector4(border.x * sx, border.y * sy, border.z * sx, border.w * sy);
            }

            Sprite sprite = Sprite.Create(
                replacementTex,
                rect,
                normalizedPivot,
                original.pixelsPerUnit > 0f ? original.pixelsPerUnit : 100f,
                0,
                SpriteMeshType.FullRect,
                border);
            sprite.name = original.name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            _ownedReplacementIds.Add(sprite.GetInstanceID());
            _createdSpriteCache[cacheKey] = sprite;
            return sprite;
        }

        private Texture2D LoadTextureFromFileCached(string filePath, string assetName)
        {
            if (_loadedTextureCache.TryGetValue(filePath, out Texture2D cached) && cached != null)
            {
                return cached;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, bytes, false))
                {
                    UnityEngine.Object.Destroy(tex);
                    _logger.LogWarning($"[TextureReplacer] ImageConversion.LoadImage failed: {filePath}");
                    return null;
                }

                tex.name = assetName;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.hideFlags = HideFlags.HideAndDontSave;
                _ownedReplacementIds.Add(tex.GetInstanceID());
                _loadedTextureCache[filePath] = tex;
                return tex;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[TextureReplacer] Failed to load texture '{filePath}': {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 惰性计算底层纹理 mip0 RGBA32 像素字节的 SHA-256 前 8 位（仅当配置了带 @@hash8 的消歧键时触发，且按 InstanceID 缓存）。
        /// 仅当 Texture2D 可读且格式本身为 RGBA32 时直接截取 mip0 的 width*height*4 字节；其余格式或不可读纹理统一经临时 RenderTexture 回读为 RGBA32。
        /// </summary>
        private string ComputeTextureHash8Cached(Texture tex)
        {
            if (tex == null || tex is RenderTexture)
            {
                return string.Empty;
            }

            int id = tex.GetInstanceID();
            if (_textureHash8Cache.TryGetValue(id, out string cached))
            {
                return cached;
            }

            string hash8 = string.Empty;
            try
            {
                int mip0ByteLen = tex.width * tex.height * 4;
                if (tex is Texture2D tex2d &&
                    tex2d.isReadable &&
                    tex2d.format == TextureFormat.RGBA32 &&
                    mip0ByteLen > 0)
                {
                    byte[] raw = tex2d.GetRawTextureData();
                    if (raw != null && raw.Length >= mip0ByteLen)
                    {
                        if (raw.Length == mip0ByteLen)
                        {
                            hash8 = ResourceRedirectHelper.ComputeShortSha256Hex(raw);
                        }
                        else
                        {
                            byte[] mip0 = new byte[mip0ByteLen];
                            Buffer.BlockCopy(raw, 0, mip0, 0, mip0ByteLen);
                            hash8 = ResourceRedirectHelper.ComputeShortSha256Hex(mip0);
                        }
                    }
                }
                else if (tex.width > 0 && tex.height > 0)
                {
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    try
                    {
                        Graphics.Blit(tex, rt);
                        RenderTexture.active = rt;
                        var readable = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                        try
                        {
                            readable.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
                            readable.Apply(false, false);
                            byte[] raw = readable.GetRawTextureData();
                            if (raw != null && raw.Length > mip0ByteLen && mip0ByteLen > 0)
                            {
                                byte[] mip0 = new byte[mip0ByteLen];
                                Buffer.BlockCopy(raw, 0, mip0, 0, mip0ByteLen);
                                hash8 = ResourceRedirectHelper.ComputeShortSha256Hex(mip0);
                            }
                            else
                            {
                                hash8 = ResourceRedirectHelper.ComputeShortSha256Hex(raw);
                            }
                        }
                        finally
                        {
                            UnityEngine.Object.Destroy(readable);
                        }
                    }
                    finally
                    {
                        RenderTexture.active = prev;
                        RenderTexture.ReleaseTemporary(rt);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[TextureReplacer] Failed to hash texture '{tex.name}': {ex.Message}");
            }

            _textureHash8Cache[id] = hash8;
            return hash8;
        }

        private void LoadLocalTextureMap()
        {
            if (string.IsNullOrEmpty(_texturesDir) || !Directory.Exists(_texturesDir))
            {
                return;
            }

            string mapFile = Path.Combine(_texturesDir, "texture_map.json");
            if (!File.Exists(mapFile))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(mapFile, Encoding.UTF8);
                var parsed = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (parsed != null)
                {
                    foreach (var kv in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                        {
                            _mergedOverrideMap[kv.Key.Trim()] = kv.Value.Trim();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[TextureReplacer] Failed to parse texture_map.json: {ex.Message}");
            }
        }

        private void ClearCaches()
        {
            foreach (var kv in _createdSpriteCache)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }
            _createdSpriteCache.Clear();

            foreach (var kv in _loadedTextureCache)
            {
                if (kv.Value != null)
                {
                    UnityEngine.Object.Destroy(kv.Value);
                }
            }
            _loadedTextureCache.Clear();
            _ownedReplacementIds.Clear();
        }
    }
}
