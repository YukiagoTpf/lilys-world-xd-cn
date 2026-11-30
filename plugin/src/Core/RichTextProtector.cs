using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LilysWorldCN.Core
{
    public readonly struct OuterWrapperResult
    {
        public OuterWrapperResult(string prefix, string coreText, string suffix)
        {
            Prefix = prefix ?? string.Empty;
            CoreText = coreText ?? string.Empty;
            Suffix = suffix ?? string.Empty;
        }

        public string Prefix { get; }
        public string CoreText { get; }
        public string Suffix { get; }
        public bool HasWrapper => Prefix.Length > 0 || Suffix.Length > 0;

        public string Rewrap(string translatedCore)
        {
            return Prefix + (translatedCore ?? string.Empty) + Suffix;
        }
    }

    public readonly struct PlaceholderValidationResult
    {
        public PlaceholderValidationResult(bool isValid, string reason)
        {
            IsValid = isValid;
            Reason = reason ?? string.Empty;
        }

        public bool IsValid { get; }
        public string Reason { get; }
    }

    /// <summary>
    /// 富文本外层标签剥离与无损还原 + 占位符 / link ID 完整性保护。
    /// </summary>
    public static class RichTextProtector
    {
        private static readonly HashSet<string> WrappableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b", "i", "u", "s", "color", "size", "font", "align", "mark", "alpha",
            "cspace", "line-height", "margin", "indent", "lowercase", "uppercase",
            "smallcaps", "allcaps", "nobr", "style", "sup", "sub", "mspace", "voffset", "link"
        };

        private static readonly Regex OpenTagAtStartRegex = new Regex(
            @"^<(?<name>[A-Za-z][A-Za-z0-9\-]*)(?:=[^<>]+)?>",
            RegexOptions.Compiled);

        private static readonly Regex CloseTagAtEndRegex = new Regex(
            @"</(?<name>[A-Za-z][A-Za-z0-9\-]*)>$",
            RegexOptions.Compiled);

        private static readonly Regex AnyTagRegex = new Regex(
            @"<(?<close>/)?(?<name>[A-Za-z][A-Za-z0-9\-]*)(?:=[^<>]+)?>",
            RegexOptions.Compiled);

        // 匹配 <link="id"> 或 <link=id>（TMPLinkClickHandler 关键解谜与点击标识）
        private static readonly Regex LinkOpenTagRegex = new Regex(
            @"<link\s*=\s*(?:""(?<id>[^""]+)""|'(?<id>[^']+)'|(?<id>[^>\s]+))\s*>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // 匹配 I2 参数 {[PARAM]}、.NET/Yarn 占位符 {0} / {name}、自定义方括号占位符 [adminname]/[date]/[party]/[watermelon]/[alien]
        private static readonly Regex PlaceholderRegex = new Regex(
            @"\{\[[^\]]+\]\}|\{[A-Za-z0-9_]+(?::[^\}]+)?\}|\[(?:adminname|username|playername|date|time|name|party|watermelon|alien)\]",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // 匹配 PhoneChatDialogueHelper.ParseMarkdown 的 [显示文](url) 链接目标，保护 (url) 不被篡改
        private static readonly Regex MarkdownLinkTargetRegex = new Regex(
            @"\[[^\]]+\]\((?<url>[^\)]+)\)",
            RegexOptions.Compiled);

        /// <summary>
        /// 剥离首尾空白以及严格完整包裹整个核心文本的外层富文本标签（支持多层嵌套）。
        /// 对于并列标签如 "&lt;b&gt;A&lt;/b&gt; &lt;b&gt;B&lt;/b&gt;"，不会错误剥离。
        /// </summary>
        public static OuterWrapperResult StripOuterWrapper(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return new OuterWrapperResult(string.Empty, string.Empty, string.Empty);
            }

            string prefix = string.Empty;
            string suffix = string.Empty;
            string current = input;

            while (current.Length > 0)
            {
                bool changed = false;

                // 1. 剥离首尾空白
                int start = 0;
                while (start < current.Length && char.IsWhiteSpace(current[start]))
                {
                    start++;
                }

                int end = current.Length - 1;
                while (end >= start && char.IsWhiteSpace(current[end]))
                {
                    end--;
                }

                if (start > 0 || end < current.Length - 1)
                {
                    if (start > end)
                    {
                        // 全是空白，不再继续
                        return new OuterWrapperResult(prefix + current, string.Empty, suffix);
                    }

                    prefix += current.Substring(0, start);
                    suffix = current.Substring(end + 1) + suffix;
                    current = current.Substring(start, end - start + 1);
                    changed = true;
                }

                // 2. 尝试剥离严格配对的外层富文本标签
                Match openMatch = OpenTagAtStartRegex.Match(current);
                if (openMatch.Success)
                {
                    string tagName = openMatch.Groups["name"].Value;
                    if (WrappableTags.Contains(tagName))
                    {
                        Match closeMatch = CloseTagAtEndRegex.Match(current);
                        if (closeMatch.Success &&
                            string.Equals(tagName, closeMatch.Groups["name"].Value, StringComparison.OrdinalIgnoreCase) &&
                            IsStrictlyWrappingWholeText(current, tagName, openMatch.Length, closeMatch.Index))
                        {
                            prefix += openMatch.Value;
                            suffix = closeMatch.Value + suffix;
                            current = current.Substring(openMatch.Length, closeMatch.Index - openMatch.Length);
                            changed = true;
                        }
                    }
                }

                if (!changed)
                {
                    break;
                }
            }

            return new OuterWrapperResult(prefix, current, suffix);
        }

        private static bool IsStrictlyWrappingWholeText(string text, string tagName, int openEndIndex, int closeStartIndex)
        {
            if (closeStartIndex < openEndIndex)
            {
                return false;
            }

            int depth = 1;
            var matches = AnyTagRegex.Matches(text, openEndIndex);
            foreach (Match m in matches)
            {
                if (m.Index >= closeStartIndex)
                {
                    break;
                }

                string name = m.Groups["name"].Value;
                if (!string.Equals(name, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool isClose = m.Groups["close"].Success;
                if (isClose)
                {
                    depth--;
                    // 在到达末尾闭标签之前深度归零，说明属于并列标签，非外层整体包裹
                    if (depth <= 0)
                    {
                        return false;
                    }
                }
                else
                {
                    depth++;
                }
            }

            return depth == 1;
        }

        /// <summary>
        /// 校验译文是否完整保留了原文的 link ID 与动态占位符。
        /// </summary>
        public static PlaceholderValidationResult ValidateTranslation(string source, string translated)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(translated))
            {
                return new PlaceholderValidationResult(true, string.Empty);
            }

            // 1. 校验所有 <link="id"> ID 不得丢失或被篡改
            var srcLinks = ExtractCounts(LinkOpenTagRegex, source, "id", StringComparer.Ordinal);
            if (srcLinks.Count > 0)
            {
                var dstLinks = ExtractCounts(LinkOpenTagRegex, translated, "id", StringComparer.Ordinal);
                foreach (var kv in srcLinks)
                {
                    if (!dstLinks.TryGetValue(kv.Key, out int dstCount) || dstCount != kv.Value)
                    {
                        return new PlaceholderValidationResult(
                            false,
                            $"<link=\"{kv.Key}\"> mismatch (expected {kv.Value}, got {dstCount})");
                    }
                }
            }

            // 2. 校验 Markdown [文](url) 链接目标不得丢失或被篡改
            var srcMdUrls = ExtractCounts(MarkdownLinkTargetRegex, source, "url", StringComparer.Ordinal);
            if (srcMdUrls.Count > 0)
            {
                var dstMdUrls = ExtractCounts(MarkdownLinkTargetRegex, translated, "url", StringComparer.Ordinal);
                foreach (var kv in srcMdUrls)
                {
                    if (!dstMdUrls.TryGetValue(kv.Key, out int dstCount) || dstCount != kv.Value)
                    {
                        return new PlaceholderValidationResult(
                            false,
                            $"Markdown link target '({kv.Key})' mismatch (expected {kv.Value}, got {dstCount})");
                    }
                }
            }

            // 3. 校验动态占位符不得丢失
            var srcTokens = ExtractCounts(PlaceholderRegex, source, null, StringComparer.OrdinalIgnoreCase);
            if (srcTokens.Count > 0)
            {
                var dstTokens = ExtractCounts(PlaceholderRegex, translated, null, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in srcTokens)
                {
                    if (!dstTokens.TryGetValue(kv.Key, out int dstCount) || dstCount < kv.Value)
                    {
                        return new PlaceholderValidationResult(
                            false,
                            $"Placeholder '{kv.Key}' missing (expected >= {kv.Value}, got {dstCount})");
                    }
                }
            }

            return new PlaceholderValidationResult(true, string.Empty);
        }

        private static Dictionary<string, int> ExtractCounts(Regex regex, string input, string groupName, StringComparer comparer)
        {
            var counts = new Dictionary<string, int>(comparer);
            foreach (Match m in regex.Matches(input))
            {
                string key = string.IsNullOrEmpty(groupName) ? m.Value : m.Groups[groupName].Value;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                counts.TryGetValue(key, out int existing);
                counts[key] = existing + 1;
            }

            return counts;
        }
    }
}
