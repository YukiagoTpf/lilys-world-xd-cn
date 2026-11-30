using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LilysWorldCN.Core
{
    public readonly struct TextureLookupContext
    {
        public TextureLookupContext(
            string sceneName,
            string hierarchyPath,
            string spriteName,
            string textureName,
            int width,
            int height,
            Func<string> contentHash8Provider = null)
        {
            SceneName = sceneName ?? string.Empty;
            HierarchyPath = hierarchyPath ?? string.Empty;
            SpriteName = spriteName ?? string.Empty;
            TextureName = textureName ?? string.Empty;
            Width = width;
            Height = height;
            ContentHash8Provider = contentHash8Provider;
        }

        public string SceneName { get; }
        public string HierarchyPath { get; }
        public string SpriteName { get; }
        public string TextureName { get; }
        public int Width { get; }
        public int Height { get; }
        public Func<string> ContentHash8Provider { get; }
    }

    /// <summary>
    /// 贴图、外部字体与中文 PDF 路径解析辅助工具。
    /// </summary>
    public static class ResourceRedirectHelper
    {
        public static string CleanUnityAssetName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return string.Empty;
            }

            string name = rawName.Trim();
            const string instanceSuffix = " (Instance)";
            while (name.EndsWith(instanceSuffix, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - instanceSuffix.Length).TrimEnd();
            }

            return name;
        }

        /// <summary>
        /// 计算字节数组（例如原始纹理 RGBA32 像素字节）的 SHA-256 前 8 位小写十六进制摘要。
        /// </summary>
        public static string ComputeShortSha256Hex(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return string.Empty;
            }

            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        /// <summary>
        /// 兼容旧版简单签名：仅按名称与显式映射解析贴图路径。
        /// </summary>
        public static string ResolveTextureFilePath(string texturesDir, string textureName, string explicitOverrideFileName)
        {
            if (string.IsNullOrWhiteSpace(texturesDir) || !Directory.Exists(texturesDir))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(explicitOverrideFileName))
            {
                string explicitPath = ResolveExplicitFile(texturesDir, explicitOverrideFileName);
                if (explicitPath != null)
                {
                    return explicitPath;
                }
            }

            string cleanName = CleanUnityAssetName(textureName);
            if (string.IsNullOrEmpty(cleanName) || ContainsPathTraversal(cleanName))
            {
                return null;
            }

            string directPng = Path.Combine(texturesDir, cleanName + ".png");
            return File.Exists(directPng) ? directPng : null;
        }

        /// <summary>
        /// 多级贴图消歧解析，彻底避免同名不同分辨率（如 Untitled design (12)）及同名同分辨率不同内容（如 Group 181）误覆写：
        /// 1. 场景路径精确键："Scene::Path@@AssetName" -> "Scene::Path" -> "Path@@AssetName" -> "Path"
        /// 2. 名称+尺寸+内容摘要键："AssetName@@WxH@@Hash8"（仅当规则表/目录存在对应前缀时才惰性计算 Hash8）
        /// 3. 名称+尺寸键："AssetName@@WxH"（映射表优先，其次 textures/&lt;AssetName&gt;@@&lt;W&gt;x&lt;H&gt;.png）
        /// 4. 纯名称回退："AssetName"（仅当该 AssetName 未声明任何 @@WxH 消歧规则时才允许回退，防止误覆写不同分辨率的同名贴图）
        /// 候选 AssetName 先尝试 SpriteName（若与 TextureName 不同），再尝试 TextureName。
        /// </summary>
        public static string ResolveTextureFilePathDisambiguated(
            string texturesDir,
            in TextureLookupContext ctx,
            IReadOnlyDictionary<string, string> overrideMap,
            ISet<string> disambiguatedBaseNames = null,
            ISet<string> hashKeyPrefixes = null)
        {
            if (string.IsNullOrWhiteSpace(texturesDir) || !Directory.Exists(texturesDir))
            {
                return null;
            }

            string cleanSprite = CleanUnityAssetName(ctx.SpriteName);
            string cleanTex = CleanUnityAssetName(ctx.TextureName);
            var candidateNames = new List<string>(2);
            if (!string.IsNullOrEmpty(cleanSprite))
            {
                candidateNames.Add(cleanSprite);
            }
            if (!string.IsNullOrEmpty(cleanTex) && !string.Equals(cleanTex, cleanSprite, StringComparison.OrdinalIgnoreCase))
            {
                candidateNames.Add(cleanTex);
            }

            // 1. 场景/层级路径精确匹配（最高优先级，可零开销区分同名同分辨率资产）
            if (overrideMap != null && overrideMap.Count > 0 && !string.IsNullOrEmpty(ctx.HierarchyPath))
            {
                string scenePrefix = string.IsNullOrEmpty(ctx.SceneName) ? null : ctx.SceneName + "::" + ctx.HierarchyPath;

                for (int i = 0; i < candidateNames.Count; i++)
                {
                    string asset = candidateNames[i];
                    if (scenePrefix != null && TryResolveFromMap(texturesDir, overrideMap, scenePrefix + "@@" + asset, out string hit))
                    {
                        return hit;
                    }
                    if (TryResolveFromMap(texturesDir, overrideMap, ctx.HierarchyPath + "@@" + asset, out hit))
                    {
                        return hit;
                    }
                }

                if (scenePrefix != null && TryResolveFromMap(texturesDir, overrideMap, scenePrefix, out string pathHit))
                {
                    return pathHit;
                }
                if (TryResolveFromMap(texturesDir, overrideMap, ctx.HierarchyPath, out pathHit))
                {
                    return pathHit;
                }
            }

            bool hasDims = ctx.Width > 0 && ctx.Height > 0;
            string dimSuffix = hasDims ? $"{ctx.Width}x{ctx.Height}" : string.Empty;
            string cachedHash8 = null;
            bool hashComputed = false;
            Func<string> hashProvider = ctx.ContentHash8Provider;

            string GetHash8Lazy()
            {
                if (!hashComputed)
                {
                    hashComputed = true;
                    cachedHash8 = hashProvider != null ? (hashProvider() ?? string.Empty) : string.Empty;
                }
                return cachedHash8;
            }

            // 2. 名称 + 分辨率 + 内容哈希（AssetName@@WxH@@Hash8）
            if (hasDims)
            {
                for (int i = 0; i < candidateNames.Count; i++)
                {
                    string asset = candidateNames[i];
                    string nameDim = asset + "@@" + dimSuffix;
                    bool shouldCheckHash = hashKeyPrefixes == null || hashKeyPrefixes.Contains(nameDim);
                    if (!shouldCheckHash)
                    {
                        continue;
                    }

                    string hash8 = GetHash8Lazy();
                    if (string.IsNullOrEmpty(hash8))
                    {
                        continue;
                    }

                    string hashKey = nameDim + "@@" + hash8;
                    if (overrideMap != null && TryResolveFromMap(texturesDir, overrideMap, hashKey, out string mapHit))
                    {
                        return mapHit;
                    }

                    if (!ContainsPathTraversal(hashKey))
                    {
                        string directHashPng = Path.Combine(texturesDir, hashKey + ".png");
                        if (File.Exists(directHashPng))
                        {
                            return directHashPng;
                        }
                    }
                }
            }

            // 3. 名称 + 分辨率（AssetName@@WxH）
            if (hasDims)
            {
                for (int i = 0; i < candidateNames.Count; i++)
                {
                    string asset = candidateNames[i];
                    string nameDim = asset + "@@" + dimSuffix;
                    if (overrideMap != null && TryResolveFromMap(texturesDir, overrideMap, nameDim, out string mapHit))
                    {
                        return mapHit;
                    }

                    if (!ContainsPathTraversal(nameDim))
                    {
                        string directDimPng = Path.Combine(texturesDir, nameDim + ".png");
                        if (File.Exists(directDimPng))
                        {
                            return directDimPng;
                        }
                    }
                }
            }

            // 4. 纯名称回退（如果该名称已在规则或目录中登记了尺寸/哈希消歧，则禁止回退到无尺寸限定的纯名称，彻底避免误覆写）
            for (int i = 0; i < candidateNames.Count; i++)
            {
                string asset = candidateNames[i];
                if (IsNameDisambiguated(asset, overrideMap, disambiguatedBaseNames))
                {
                    continue;
                }

                if (overrideMap != null && TryResolveFromMap(texturesDir, overrideMap, asset, out string mapHit))
                {
                    return mapHit;
                }

                if (!ContainsPathTraversal(asset))
                {
                    string directPng = Path.Combine(texturesDir, asset + ".png");
                    if (File.Exists(directPng))
                    {
                        return directPng;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 预扫描映射表与 textures 目录，提取所有带 "@@" 消歧键的基础贴图名与带哈希键的 "name@@WxH" 前缀集合。
        /// </summary>
        public static void BuildTextureDisambiguationIndex(
            string texturesDir,
            IReadOnlyDictionary<string, string> overrideMap,
            out HashSet<string> disambiguatedBaseNames,
            out HashSet<string> hashKeyPrefixes)
        {
            var localBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var localHashPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void InspectKey(string key)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    return;
                }

                // 路径规则（含 "::" 或 "/"）不限制纯名称，只检查名称消歧规则（"name@@WxH" 或 "name@@WxH@@hash"）
                if (key.Contains("::") || key.IndexOf('/') >= 0 || key.IndexOf('\\') >= 0)
                {
                    return;
                }

                int firstSep = key.IndexOf("@@", StringComparison.Ordinal);
                if (firstSep <= 0)
                {
                    return;
                }

                string baseName = key.Substring(0, firstSep);
                localBaseNames.Add(baseName);

                int secondSep = key.IndexOf("@@", firstSep + 2, StringComparison.Ordinal);
                if (secondSep > firstSep + 2)
                {
                    string nameDim = key.Substring(0, secondSep);
                    localHashPrefixes.Add(nameDim);
                }
            }

            if (overrideMap != null)
            {
                foreach (var kv in overrideMap)
                {
                    InspectKey(kv.Key);
                }
            }

            if (!string.IsNullOrWhiteSpace(texturesDir) && Directory.Exists(texturesDir))
            {
                foreach (string file in Directory.GetFiles(texturesDir, "*.png", SearchOption.TopDirectoryOnly))
                {
                    InspectKey(Path.GetFileNameWithoutExtension(file));
                }
            }

            disambiguatedBaseNames = localBaseNames;
            hashKeyPrefixes = localHashPrefixes;
        }

        public static string ResolveFontFilePath(string fontsDir, string originalFontName, string explicitOverrideFileName)
        {
            if (string.IsNullOrWhiteSpace(fontsDir) || !Directory.Exists(fontsDir))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(explicitOverrideFileName))
            {
                string explicitPath = ResolveExplicitFile(fontsDir, explicitOverrideFileName);
                if (explicitPath != null)
                {
                    return explicitPath;
                }
            }

            string cleanName = CleanUnityAssetName(originalFontName);
            if (string.IsNullOrEmpty(cleanName) || ContainsPathTraversal(cleanName))
            {
                return null;
            }

            string[] exts = { ".ttf", ".otf", ".ttc" };
            for (int i = 0; i < exts.Length; i++)
            {
                string candidate = Path.Combine(fontsDir, cleanName + exts[i]);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static string ResolveRedirectedPdfPath(string mediaDir, string originalPath, string preferredChineseFileName = "RadiantPathEbook_zh.pdf")
        {
            if (string.IsNullOrWhiteSpace(mediaDir) || !Directory.Exists(mediaDir))
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(originalPath))
            {
                string origFileName = Path.GetFileName(originalPath);
                if (!string.IsNullOrEmpty(origFileName) && !ContainsPathTraversal(origFileName))
                {
                    string stem = Path.GetFileNameWithoutExtension(origFileName);
                    string ext = Path.GetExtension(origFileName);
                    string zhCandidate = Path.Combine(mediaDir, stem + "_zh" + ext);
                    if (File.Exists(zhCandidate))
                    {
                        return zhCandidate;
                    }

                    string sameNameCandidate = Path.Combine(mediaDir, origFileName);
                    if (File.Exists(sameNameCandidate))
                    {
                        return sameNameCandidate;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(preferredChineseFileName))
            {
                string preferred = Path.Combine(mediaDir, preferredChineseFileName);
                if (File.Exists(preferred))
                {
                    return preferred;
                }
            }

            return null;
        }

        private static bool IsNameDisambiguated(
            string cleanName,
            IReadOnlyDictionary<string, string> overrideMap,
            ISet<string> disambiguatedBaseNames)
        {
            if (disambiguatedBaseNames != null && disambiguatedBaseNames.Contains(cleanName))
            {
                return true;
            }

            if (overrideMap != null)
            {
                string prefix = cleanName + "@@";
                foreach (var kv in overrideMap)
                {
                    if (kv.Key != null && kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryResolveFromMap(string baseDir, IReadOnlyDictionary<string, string> map, string key, out string path)
        {
            path = null;
            if (map == null || string.IsNullOrEmpty(key))
            {
                return false;
            }

            if (map.TryGetValue(key, out string fileName) && !string.IsNullOrWhiteSpace(fileName))
            {
                string resolved = ResolveExplicitFile(baseDir, fileName);
                if (resolved != null)
                {
                    path = resolved;
                    return true;
                }
            }

            return false;
        }

        private static string ResolveExplicitFile(string baseDir, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            if (fileName.Contains(".."))
            {
                return null;
            }

            string fullPath = Path.IsPathRooted(fileName)
                ? fileName
                : Path.Combine(baseDir, fileName);
            return File.Exists(fullPath) ? fullPath : null;
        }

        private static bool ContainsPathTraversal(string name)
        {
            return name.Contains("..") || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0;
        }
    }
}
