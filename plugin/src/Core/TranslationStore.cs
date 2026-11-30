using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace LilysWorldCN.Core
{
    public sealed class TranslationStore
    {
        private sealed class CompiledPattern
        {
            public string Id { get; set; }
            public string Scope { get; set; }
            public Regex Regex { get; set; }
            public string Replacement { get; set; }
        }

        private sealed class StoreSnapshot
        {
            public TranslationPack Pack { get; set; } = new TranslationPack();
            public Dictionary<string, string> ScenePathIndex { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> PrefabPathIndex { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, Dictionary<string, string>> ComponentExactIndex { get; set; } =
                new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, string>> ComponentNormalizedIndex { get; set; } =
                new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, TtsOverrideEntry> TtsOverrideIndex { get; set; } =
                new Dictionary<string, TtsOverrideEntry>(StringComparer.Ordinal);
            public Dictionary<string, TtsOverrideEntry> TtsOverrideNormalizedIndex { get; set; } =
                new Dictionary<string, TtsOverrideEntry>(StringComparer.Ordinal);
            public Dictionary<string, string> ExactIndex { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> NormalizedIndex { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public Dictionary<string, string> CollapsedIndex { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
            public HashSet<string> ProtectedExact { get; set; } = new HashSet<string>(StringComparer.Ordinal);
            public HashSet<string> ProtectedNormalized { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<string> ProtectedPaths { get; set; } = new List<string>();
            public List<Regex> ProtectedRegexes { get; set; } = new List<Regex>();
            public List<CompiledPattern> Patterns { get; set; } = new List<CompiledPattern>();
            public HashSet<string> KnownTranslations { get; set; } = new HashSet<string>(StringComparer.Ordinal);
        }

        private volatile StoreSnapshot _snapshot = new StoreSnapshot();
        private readonly ConcurrentDictionary<string, string> _untranslatedSamples =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        public bool StrictPlaceholderValidation { get; set; } = true;
        public bool RecordUntranslatedSamples { get; set; } = false;
        public int MaxUntranslatedSamples { get; set; } = 2000;

        public PackLoadReport LastLoadReport { get; private set; } = new PackLoadReport();

        public PackLoadReport LoadFromDirectory(string directoryPath)
        {
            var report = new PackLoadReport();
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            {
                report.Warnings.Add($"Translation directory not found: {directoryPath}");
                _snapshot = BuildSnapshot(new TranslationPack(), report);
                LastLoadReport = report;
                return report;
            }

            var allFiles = Directory.GetFiles(directoryPath, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (allFiles.Count == 0)
            {
                report.Warnings.Add($"No .json translation files found in: {directoryPath}");
                _snapshot = BuildSnapshot(new TranslationPack(), report);
                LastLoadReport = report;
                return report;
            }

            // 固定加载顺序：pack.json 最先，其次其他分片 JSON，最后 overrides.json（最高优先级）
            var ordered = new List<string>(allFiles.Count);
            string packFile = allFiles.FirstOrDefault(f =>
                string.Equals(Path.GetFileName(f), "pack.json", StringComparison.OrdinalIgnoreCase));
            string overridesFile = allFiles.FirstOrDefault(f =>
                string.Equals(Path.GetFileName(f), "overrides.json", StringComparison.OrdinalIgnoreCase));

            if (packFile != null)
            {
                ordered.Add(packFile);
            }

            foreach (var f in allFiles)
            {
                if (f == packFile || f == overridesFile)
                {
                    continue;
                }
                // 跳过插件导出的未译日志，避免误当成翻译包加载
                if (string.Equals(Path.GetFileName(f), "untranslated_dump.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                ordered.Add(f);
            }

            if (overridesFile != null)
            {
                ordered.Add(overridesFile);
            }

            var merged = new TranslationPack();
            foreach (var file in ordered)
            {
                try
                {
                    string json = File.ReadAllText(file, Encoding.UTF8);
                    var parsed = JsonConvert.DeserializeObject<TranslationPack>(json);
                    if (parsed == null)
                    {
                        report.Warnings.Add($"Empty or null JSON ignored: {file}");
                        continue;
                    }

                    if (parsed.Meta != null && parsed.Meta.SchemaVersion > TranslationPack.CurrentSchemaVersion)
                    {
                        report.Warnings.Add(
                            $"Pack '{Path.GetFileName(file)}' schemaVersion={parsed.Meta.SchemaVersion} > supported {TranslationPack.CurrentSchemaVersion}");
                    }

                    merged.MergeFrom(parsed);
                    report.LoadedFiles.Add(file);
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"Failed to parse '{file}': {ex.Message}");
                }
            }

            _untranslatedSamples.Clear();
            _snapshot = BuildSnapshot(merged, report);
            report.Success = report.Errors.Count == 0 && report.LoadedFiles.Count > 0;
            LastLoadReport = report;
            return report;
        }

        public PackLoadReport LoadFromJson(string primaryJson, params string[] overlayJsons)
        {
            var report = new PackLoadReport();
            var merged = new TranslationPack();

            var inputs = new List<string>();
            if (!string.IsNullOrWhiteSpace(primaryJson))
            {
                inputs.Add(primaryJson);
            }
            if (overlayJsons != null)
            {
                foreach (var ov in overlayJsons)
                {
                    if (!string.IsNullOrWhiteSpace(ov))
                    {
                        inputs.Add(ov);
                    }
                }
            }

            for (int i = 0; i < inputs.Count; i++)
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<TranslationPack>(inputs[i]);
                    if (parsed != null)
                    {
                        merged.MergeFrom(parsed);
                        report.LoadedFiles.Add($"memory:{i}");
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"Failed to parse memory JSON #{i}: {ex.Message}");
                }
            }

            _untranslatedSamples.Clear();
            _snapshot = BuildSnapshot(merged, report);
            report.Success = report.Errors.Count == 0 && report.LoadedFiles.Count > 0;
            LastLoadReport = report;
            return report;
        }

        public bool IsProtectedPath(string sceneName, string hierarchyPath)
        {
            if (string.IsNullOrEmpty(hierarchyPath))
            {
                return false;
            }

            var snap = _snapshot;
            if (snap.ProtectedPaths.Count == 0)
            {
                return false;
            }

            string fullWithScene = string.IsNullOrEmpty(sceneName)
                ? hierarchyPath
                : sceneName + "::" + hierarchyPath;

            for (int i = 0; i < snap.ProtectedPaths.Count; i++)
            {
                string rule = snap.ProtectedPaths[i];
                if (string.IsNullOrEmpty(rule))
                {
                    continue;
                }

                if (rule.EndsWith("*", StringComparison.Ordinal))
                {
                    string prefix = rule.Substring(0, rule.Length - 1);
                    if (hierarchyPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                        fullWithScene.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                else if (string.Equals(hierarchyPath, rule, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(fullWithScene, rule, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsProtectedText(string sourceText)
        {
            if (string.IsNullOrEmpty(sourceText))
            {
                return true;
            }

            var snap = _snapshot;
            if (snap.ProtectedExact.Contains(sourceText))
            {
                return true;
            }

            string unified = TextNormalizer.NormalizeLineEndings(sourceText);
            if (snap.ProtectedExact.Contains(unified))
            {
                return true;
            }

            string norm = TextNormalizer.NormalizeForLookup(unified);
            if (!string.IsNullOrEmpty(norm) && snap.ProtectedNormalized.Contains(norm))
            {
                return true;
            }

            for (int i = 0; i < snap.ProtectedRegexes.Count; i++)
            {
                if (snap.ProtectedRegexes[i].IsMatch(unified))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsKnownTranslation(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            var snap = _snapshot;
            return snap.KnownTranslations.Contains(text) ||
                   snap.KnownTranslations.Contains(TextNormalizer.NormalizeLineEndings(text));
        }

        public bool TryTranslateI2(string term, string fallbackSourceText, out string translated)
        {
            translated = null;
            var snap = _snapshot;

            if (!string.IsNullOrEmpty(term) &&
                snap.Pack.I2Terms.TryGetValue(term, out string byTerm) &&
                !string.IsNullOrEmpty(byTerm))
            {
                if (IsSafeTranslation(fallbackSourceText, byTerm))
                {
                    translated = byTerm;
                    return true;
                }
            }

            if (!string.IsNullOrEmpty(fallbackSourceText))
            {
                return TryTranslateTextInternal(snap, fallbackSourceText, "i2", out translated);
            }

            return false;
        }

        public bool TryTranslateYarn(string lineId, string localizationAssetName, string fallbackSourceText, out string translated)
        {
            translated = null;
            var snap = _snapshot;

            if (!string.IsNullOrEmpty(lineId))
            {
                if (!string.IsNullOrEmpty(localizationAssetName) &&
                    snap.Pack.YarnByProject.TryGetValue(localizationAssetName, out var projectDict) &&
                    projectDict.TryGetValue(lineId, out string byProject) &&
                    !string.IsNullOrEmpty(byProject))
                {
                    if (IsSafeTranslation(fallbackSourceText, byProject))
                    {
                        translated = byProject;
                        return true;
                    }
                }

                if (snap.Pack.YarnLines.TryGetValue(lineId, out string byLine) &&
                    !string.IsNullOrEmpty(byLine))
                {
                    if (IsSafeTranslation(fallbackSourceText, byLine))
                    {
                        translated = byLine;
                        return true;
                    }
                }
            }

            if (!string.IsNullOrEmpty(fallbackSourceText))
            {
                return TryTranslateTextInternal(snap, fallbackSourceText, "yarn", out translated);
            }

            return false;
        }

        /// <summary>
        /// 直接按键查找组件桶中的元数据条目（例如 ChatKeyword||&lt;en&gt; 中文同义词映射），不经过 protectedTexts 过滤。
        /// </summary>
        public bool TryLookupComponentMetadata(string bucketName, string exactKey, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(bucketName) || string.IsNullOrEmpty(exactKey))
            {
                return false;
            }

            var snap = _snapshot;
            string unifiedKey = TextNormalizer.NormalizeLineEndings(exactKey);
            if (snap.ComponentExactIndex.TryGetValue(bucketName, out var bucket) &&
                bucket.TryGetValue(unifiedKey, out string hit) &&
                !string.IsNullOrEmpty(hit))
            {
                value = hit;
                return true;
            }

            return false;
        }

        public bool TryTranslateComponent(string bucketName, string itemKey, string sourceText, out string translated)
        {
            translated = null;
            if (string.IsNullOrEmpty(sourceText))
            {
                return false;
            }

            var snap = _snapshot;
            if (IsKnownTranslation(sourceText) || IsProtectedText(sourceText))
            {
                return false;
            }

            string unified = TextNormalizer.NormalizeLineEndings(sourceText);
            if (!string.IsNullOrEmpty(bucketName) &&
                snap.ComponentExactIndex.TryGetValue(bucketName, out var bucket) &&
                bucket.Count > 0)
            {
                if (!string.IsNullOrEmpty(itemKey))
                {
                    string unifiedItemKey = TextNormalizer.NormalizeLineEndings(itemKey);
                    string scopedExact = unifiedItemKey + "||" + unified;
                    if (bucket.TryGetValue(scopedExact, out string hit) && !string.IsNullOrEmpty(hit))
                    {
                        if (IsSafeTranslation(unified, hit))
                        {
                            translated = hit;
                            return true;
                        }
                    }

                    if (bucket.TryGetValue(unifiedItemKey, out hit) && !string.IsNullOrEmpty(hit))
                    {
                        if (IsSafeTranslation(unified, hit))
                        {
                            translated = hit;
                            return true;
                        }
                    }
                }

                if (bucket.TryGetValue(unified, out string directHit) && !string.IsNullOrEmpty(directHit))
                {
                    if (IsSafeTranslation(unified, directHit))
                    {
                        translated = directHit;
                        return true;
                    }
                }

                if (snap.ComponentNormalizedIndex.TryGetValue(bucketName, out var normBucket))
                {
                    string norm = TextNormalizer.NormalizeForLookup(unified);
                    if (!string.IsNullOrEmpty(norm) &&
                        normBucket.TryGetValue(norm, out string normHit) &&
                        !string.IsNullOrEmpty(normHit) &&
                        IsSafeTranslation(unified, normHit))
                    {
                        translated = normHit;
                        return true;
                    }
                }
            }

            return TryTranslateTextInternal(snap, unified, bucketName ?? "component", out translated);
        }

        public bool TryTranslateSceneText(string sceneName, string hierarchyPath, string sourceText, out string translated)
        {
            translated = null;
            if (string.IsNullOrEmpty(sourceText))
            {
                return false;
            }

            if (IsProtectedPath(sceneName, hierarchyPath) || IsKnownTranslation(sourceText) || IsProtectedText(sourceText))
            {
                return false;
            }

            var snap = _snapshot;
            string unified = TextNormalizer.NormalizeLineEndings(sourceText);

            if (!string.IsNullOrEmpty(hierarchyPath) && snap.ScenePathIndex.Count > 0)
            {
                string hit;
                if (!string.IsNullOrEmpty(sceneName))
                {
                    string scenePath = sceneName + "::" + hierarchyPath;
                    if (snap.ScenePathIndex.TryGetValue(scenePath + "||" + unified, out hit) && !string.IsNullOrEmpty(hit))
                    {
                        if (IsSafeTranslation(unified, hit))
                        {
                            translated = hit;
                            return true;
                        }
                    }

                    if (snap.ScenePathIndex.TryGetValue(scenePath, out hit) && !string.IsNullOrEmpty(hit))
                    {
                        if (IsSafeTranslation(unified, hit))
                        {
                            translated = hit;
                            return true;
                        }
                    }
                }

                if (snap.ScenePathIndex.TryGetValue(hierarchyPath + "||" + unified, out hit) && !string.IsNullOrEmpty(hit))
                {
                    if (IsSafeTranslation(unified, hit))
                    {
                        translated = hit;
                        return true;
                    }
                }

                if (snap.ScenePathIndex.TryGetValue(hierarchyPath, out hit) && !string.IsNullOrEmpty(hit))
                {
                    if (IsSafeTranslation(unified, hit))
                    {
                        translated = hit;
                        return true;
                    }
                }
            }

            if (TryLookupPrefabPath(snap, hierarchyPath, unified, out translated))
            {
                return true;
            }

            bool ok = TryTranslateTextInternal(snap, unified, "scene", out translated);
            if (!ok && RecordUntranslatedSamples && !TextNormalizer.ContainsCjk(unified) && !TextNormalizer.IsNonTranslatableLiteral(unified))
            {
                RecordUntranslated(string.IsNullOrEmpty(sceneName) ? hierarchyPath : $"{sceneName}::{hierarchyPath}", unified);
            }

            return ok;
        }

        public bool TryTranslateText(string sourceText, string scope, out string translated)
        {
            translated = null;
            if (string.IsNullOrEmpty(sourceText))
            {
                return false;
            }

            var snap = _snapshot;
            if (IsKnownTranslation(sourceText) || IsProtectedText(sourceText))
            {
                return false;
            }

            string unified = TextNormalizer.NormalizeLineEndings(sourceText);
            bool ok = TryTranslateTextInternal(snap, unified, scope ?? "global", out translated);
            if (!ok && RecordUntranslatedSamples && !TextNormalizer.ContainsCjk(unified) && !TextNormalizer.IsNonTranslatableLiteral(unified))
            {
                RecordUntranslated(scope ?? "global", unified);
            }

            return ok;
        }

        public bool TryGetTtsOverride(string sourceText, out TtsOverrideEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(sourceText))
            {
                return false;
            }

            var snap = _snapshot;
            string unified = TextNormalizer.NormalizeLineEndings(sourceText);
            if (snap.TtsOverrideIndex.TryGetValue(unified, out entry) && entry != null)
            {
                return true;
            }

            string norm = TextNormalizer.NormalizeForLookup(unified);
            if (!string.IsNullOrEmpty(norm) && snap.TtsOverrideNormalizedIndex.TryGetValue(norm, out entry) && entry != null)
            {
                return true;
            }

            return false;
        }

        public string GetFontOverride(string originalFontName)
        {
            if (string.IsNullOrEmpty(originalFontName))
            {
                return null;
            }

            var snap = _snapshot;
            return snap.Pack.FontOverrides.TryGetValue(originalFontName, out string mapped) ? mapped : null;
        }

        public string GetTextureOverride(string textureName)
        {
            if (string.IsNullOrEmpty(textureName))
            {
                return null;
            }

            var snap = _snapshot;
            return snap.Pack.TextureOverrides.TryGetValue(textureName, out string mapped) ? mapped : null;
        }

        public IReadOnlyDictionary<string, string> GetAllI2Terms()
        {
            return _snapshot.Pack.I2Terms;
        }

        public IReadOnlyDictionary<string, string> GetAllTextureOverrides()
        {
            return _snapshot.Pack.TextureOverrides;
        }

        public IReadOnlyDictionary<string, string> GetUntranslatedSamples()
        {
            return new Dictionary<string, string>(_untranslatedSamples, StringComparer.Ordinal);
        }

        public static string StripCloneSuffixes(string hierarchyPath)
        {
            if (string.IsNullOrEmpty(hierarchyPath) ||
                hierarchyPath.IndexOf("(Clone)", StringComparison.Ordinal) < 0)
            {
                return hierarchyPath;
            }

            const string cloneSuffix = "(Clone)";
            string[] segments = hierarchyPath.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                while (seg.EndsWith(cloneSuffix, StringComparison.Ordinal))
                {
                    seg = seg.Substring(0, seg.Length - cloneSuffix.Length);
                }
                segments[i] = seg;
            }

            return string.Join("/", segments);
        }

        private bool TryLookupPrefabPath(StoreSnapshot snap, string hierarchyPath, string unifiedText, out string translated)
        {
            translated = null;
            if (snap.PrefabPathIndex.Count == 0 || string.IsNullOrEmpty(hierarchyPath))
            {
                return false;
            }

            string cleanPath = StripCloneSuffixes(hierarchyPath).TrimStart('/');
            if (string.IsNullOrEmpty(cleanPath))
            {
                return false;
            }

            // Pass 1：按 '/' 段边界从长到短优先匹配带原文限定的 prefab::<suffix>||<en>
            int start = 0;
            while (start < cleanPath.Length)
            {
                string suffix = start == 0 ? cleanPath : cleanPath.Substring(start);
                if (snap.PrefabPathIndex.TryGetValue(suffix + "||" + unifiedText, out string hit) &&
                    !string.IsNullOrEmpty(hit) &&
                    IsSafeTranslation(unifiedText, hit))
                {
                    translated = hit;
                    return true;
                }

                int slash = cleanPath.IndexOf('/', start);
                if (slash < 0)
                {
                    break;
                }
                start = slash + 1;
            }

            // Pass 2：按 '/' 段边界从长到短回退匹配不带原文限定的 prefab::<suffix>
            start = 0;
            while (start < cleanPath.Length)
            {
                string suffix = start == 0 ? cleanPath : cleanPath.Substring(start);
                if (snap.PrefabPathIndex.TryGetValue(suffix, out string hit) &&
                    !string.IsNullOrEmpty(hit) &&
                    IsSafeTranslation(unifiedText, hit))
                {
                    translated = hit;
                    return true;
                }

                int slash = cleanPath.IndexOf('/', start);
                if (slash < 0)
                {
                    break;
                }
                start = slash + 1;
            }

            return false;
        }

        private bool TryTranslateTextInternal(StoreSnapshot snap, string unifiedText, string scope, out string translated)
        {
            translated = null;

            if (string.IsNullOrWhiteSpace(unifiedText) || TextNormalizer.IsNonTranslatableLiteral(unifiedText))
            {
                return false;
            }

            // 1. 精确命中
            if (snap.ExactIndex.TryGetValue(unifiedText, out string exact) && !string.IsNullOrEmpty(exact))
            {
                if (IsSafeTranslation(unifiedText, exact))
                {
                    translated = exact;
                    return true;
                }
            }

            // 2. 规范化命中（保留外层空白）
            var outer = RichTextProtector.StripOuterWrapper(unifiedText);
            string normFull = TextNormalizer.NormalizeForLookup(unifiedText);
            if (!string.IsNullOrEmpty(normFull) &&
                snap.NormalizedIndex.TryGetValue(normFull, out string normHit) &&
                !string.IsNullOrEmpty(normHit))
            {
                // 如果仅首尾空白不同且译文未自带首尾空白，还原首尾空白
                string candidate = PreserveOuterWhitespaceOnly(unifiedText, normHit);
                if (IsSafeTranslation(unifiedText, candidate))
                {
                    translated = candidate;
                    return true;
                }
            }

            // 3. 剥离外层富文本标签与首尾空白后查表，再无损还原标签
            if (outer.HasWrapper && !string.IsNullOrEmpty(outer.CoreText))
            {
                if (IsProtectedText(outer.CoreText))
                {
                    return false;
                }

                if (snap.ExactIndex.TryGetValue(outer.CoreText, out string coreExact) && !string.IsNullOrEmpty(coreExact))
                {
                    string rewrapped = outer.Rewrap(coreExact);
                    if (IsSafeTranslation(unifiedText, rewrapped))
                    {
                        translated = rewrapped;
                        return true;
                    }
                }

                string coreNorm = TextNormalizer.NormalizeForLookup(outer.CoreText);
                if (!string.IsNullOrEmpty(coreNorm) &&
                    snap.NormalizedIndex.TryGetValue(coreNorm, out string coreNormHit) &&
                    !string.IsNullOrEmpty(coreNormHit))
                {
                    string rewrapped = outer.Rewrap(coreNormHit);
                    if (IsSafeTranslation(unifiedText, rewrapped))
                    {
                        translated = rewrapped;
                        return true;
                    }
                }
            }

            // 4. 跨行空白折叠回退（仅当原文含换行时触发）
            if (unifiedText.IndexOf('\n') >= 0)
            {
                string collapsed = TextNormalizer.CollapseAllWhitespace(unifiedText);
                if (!string.IsNullOrEmpty(collapsed) &&
                    snap.CollapsedIndex.TryGetValue(collapsed, out string collapsedHit) &&
                    !string.IsNullOrEmpty(collapsedHit) &&
                    IsSafeTranslation(unifiedText, collapsedHit))
                {
                    translated = collapsedHit;
                    return true;
                }
            }

            // 5. 正则/模板动态文本规则
            if (snap.Patterns.Count > 0)
            {
                for (int i = 0; i < snap.Patterns.Count; i++)
                {
                    var pat = snap.Patterns[i];
                    if (!string.Equals(pat.Scope, "global", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(pat.Scope, scope, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (pat.Regex.IsMatch(unifiedText))
                    {
                        string replaced = pat.Regex.Replace(unifiedText, pat.Replacement);
                        if (!string.Equals(replaced, unifiedText, StringComparison.Ordinal) &&
                            IsSafeTranslation(unifiedText, replaced))
                        {
                            translated = replaced;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private bool IsSafeTranslation(string sourceText, string translatedText)
        {
            if (string.IsNullOrEmpty(translatedText))
            {
                return false;
            }

            if (!StrictPlaceholderValidation || string.IsNullOrEmpty(sourceText))
            {
                return true;
            }

            var check = RichTextProtector.ValidateTranslation(sourceText, translatedText);
            return check.IsValid;
        }

        private static string PreserveOuterWhitespaceOnly(string source, string translated)
        {
            int lead = 0;
            while (lead < source.Length && char.IsWhiteSpace(source[lead]))
            {
                lead++;
            }

            int tail = source.Length - 1;
            while (tail >= lead && char.IsWhiteSpace(source[tail]))
            {
                tail--;
            }

            string prefix = lead > 0 && !char.IsWhiteSpace(translated[0]) ? source.Substring(0, lead) : string.Empty;
            string suffix = tail < source.Length - 1 && !char.IsWhiteSpace(translated[translated.Length - 1])
                ? source.Substring(tail + 1)
                : string.Empty;

            return prefix + translated + suffix;
        }

        private void RecordUntranslated(string contextKey, string text)
        {
            if (_untranslatedSamples.Count >= MaxUntranslatedSamples)
            {
                return;
            }

            _untranslatedSamples.TryAdd(text, contextKey ?? string.Empty);
        }

        private static StoreSnapshot BuildSnapshot(TranslationPack pack, PackLoadReport report)
        {
            var snap = new StoreSnapshot { Pack = pack };

            // 收集所有已知译文，用于运行时 O(1) 避免二次翻译循环
            void RegisterKnown(string val)
            {
                if (!string.IsNullOrEmpty(val))
                {
                    string u = TextNormalizer.NormalizeLineEndings(val);
                    snap.KnownTranslations.Add(val);
                    snap.KnownTranslations.Add(u);
                }
            }

            foreach (var kv in pack.I2Terms)
            {
                RegisterKnown(kv.Value);
            }

            foreach (var kv in pack.YarnLines)
            {
                RegisterKnown(kv.Value);
            }

            int yarnProjectCount = 0;
            foreach (var proj in pack.YarnByProject)
            {
                foreach (var kv in proj.Value)
                {
                    yarnProjectCount++;
                    RegisterKnown(kv.Value);
                }
            }

            foreach (var kv in pack.ScenePaths)
            {
                string unifiedKey = TextNormalizer.NormalizeLineEndings(kv.Key);
                string unifiedVal = TextNormalizer.NormalizeLineEndings(kv.Value);
                snap.ScenePathIndex[unifiedKey] = unifiedVal;

                if (unifiedKey.StartsWith("prefab::", StringComparison.OrdinalIgnoreCase))
                {
                    string prefabSubKey = unifiedKey.Substring("prefab::".Length).TrimStart('/');
                    if (!string.IsNullOrEmpty(prefabSubKey))
                    {
                        snap.PrefabPathIndex[prefabSubKey] = unifiedVal;
                    }
                }

                RegisterKnown(unifiedVal);
            }

            int componentCount = 0;
            if (pack.Components != null)
            {
                foreach (var bucketPair in pack.Components.EnumerateBuckets())
                {
                    var exactBucket = new Dictionary<string, string>(StringComparer.Ordinal);
                    var normBucket = new Dictionary<string, string>(StringComparer.Ordinal);
                    snap.ComponentExactIndex[bucketPair.Key] = exactBucket;
                    snap.ComponentNormalizedIndex[bucketPair.Key] = normBucket;

                    foreach (var kv in bucketPair.Value)
                    {
                        componentCount++;
                        string unifiedKey = TextNormalizer.NormalizeLineEndings(kv.Key);
                        string unifiedVal = TextNormalizer.NormalizeLineEndings(kv.Value);
                        exactBucket[unifiedKey] = unifiedVal;
                        RegisterKnown(unifiedVal);
                        if (!unifiedKey.Contains("||"))
                        {
                            string n = TextNormalizer.NormalizeForLookup(unifiedKey);
                            if (!string.IsNullOrEmpty(n) && !normBucket.ContainsKey(n))
                            {
                                normBucket[n] = unifiedVal;
                            }
                        }
                    }
                }
            }

            if (pack.TtsOverrides != null)
            {
                foreach (var kv in pack.TtsOverrides)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null)
                    {
                        continue;
                    }

                    string unifiedKey = TextNormalizer.NormalizeLineEndings(kv.Key);
                    snap.TtsOverrideIndex[unifiedKey] = kv.Value;

                    string normKey = TextNormalizer.NormalizeForLookup(unifiedKey);
                    if (!string.IsNullOrEmpty(normKey) && !snap.TtsOverrideNormalizedIndex.ContainsKey(normKey))
                    {
                        snap.TtsOverrideNormalizedIndex[normKey] = kv.Value;
                    }
                }
            }

            // 建立 Exact / Normalized / Collapsed 索引
            foreach (var kv in pack.ExactTexts)
            {
                string unifiedKey = TextNormalizer.NormalizeLineEndings(kv.Key);
                string unifiedVal = TextNormalizer.NormalizeLineEndings(kv.Value);
                snap.ExactIndex[unifiedKey] = unifiedVal;
                RegisterKnown(unifiedVal);

                string normKey = TextNormalizer.NormalizeForLookup(unifiedKey);
                if (!string.IsNullOrEmpty(normKey) && !snap.NormalizedIndex.ContainsKey(normKey))
                {
                    snap.NormalizedIndex[normKey] = unifiedVal;
                }

                string collapsedKey = TextNormalizer.CollapseAllWhitespace(unifiedKey);
                if (!string.IsNullOrEmpty(collapsedKey) && !snap.CollapsedIndex.ContainsKey(collapsedKey))
                {
                    snap.CollapsedIndex[collapsedKey] = unifiedVal;
                }
            }

            // 显式 normalizedTexts 具有更高优先级，覆盖自动派生项
            foreach (var kv in pack.NormalizedTexts)
            {
                string normKey = TextNormalizer.NormalizeForLookup(kv.Key);
                string unifiedVal = TextNormalizer.NormalizeLineEndings(kv.Value);
                if (!string.IsNullOrEmpty(normKey))
                {
                    snap.NormalizedIndex[normKey] = unifiedVal;
                    RegisterKnown(unifiedVal);
                }
            }

            // 编译保护词与路径（自动合入内置高危解谜保护白名单，防止翻译包漏填导致卡关）
            void RegisterProtected(string p)
            {
                if (string.IsNullOrEmpty(p))
                {
                    return;
                }

                string u = TextNormalizer.NormalizeLineEndings(p);
                snap.ProtectedExact.Add(p);
                snap.ProtectedExact.Add(u);
                string n = TextNormalizer.NormalizeForLookup(u);
                if (!string.IsNullOrEmpty(n))
                {
                    snap.ProtectedNormalized.Add(n);
                }
            }

            foreach (var p in PuzzleCompatHelper.BuiltInProtectedTexts)
            {
                RegisterProtected(p);
            }

            foreach (var p in pack.ProtectedTexts)
            {
                RegisterProtected(p);
            }

            foreach (var path in pack.ProtectedPaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    snap.ProtectedPaths.Add(path.Trim());
                }
            }

            foreach (var rx in pack.ProtectedRegexes)
            {
                if (string.IsNullOrWhiteSpace(rx))
                {
                    continue;
                }

                try
                {
                    snap.ProtectedRegexes.Add(new Regex(rx, RegexOptions.Compiled | RegexOptions.CultureInvariant));
                }
                catch (Exception ex)
                {
                    report.Warnings.Add($"Invalid protectedRegex '{rx}': {ex.Message}");
                }
            }

            foreach (var pat in pack.Patterns)
            {
                if (pat == null || string.IsNullOrWhiteSpace(pat.Regex))
                {
                    continue;
                }

                try
                {
                    snap.Patterns.Add(new CompiledPattern
                    {
                        Id = pat.Id ?? string.Empty,
                        Scope = string.IsNullOrWhiteSpace(pat.Scope) ? "global" : pat.Scope,
                        Regex = new Regex(pat.Regex, RegexOptions.Compiled | RegexOptions.CultureInvariant),
                        Replacement = pat.Replacement ?? string.Empty
                    });
                }
                catch (Exception ex)
                {
                    report.Warnings.Add($"Invalid pattern '{pat.Id}' ('{pat.Regex}'): {ex.Message}");
                }
            }

            report.I2TermCount = pack.I2Terms.Count;
            report.YarnLineCount = pack.YarnLines.Count + yarnProjectCount;
            report.ScenePathCount = pack.ScenePaths.Count;
            report.ComponentEntryCount = componentCount;
            report.ExactTextCount = snap.ExactIndex.Count;
            report.NormalizedTextCount = snap.NormalizedIndex.Count;
            report.PatternCount = snap.Patterns.Count;
            report.ProtectedTextCount = snap.ProtectedExact.Count;
            report.ProtectedPathCount = snap.ProtectedPaths.Count;

            return snap;
        }
    }
}
