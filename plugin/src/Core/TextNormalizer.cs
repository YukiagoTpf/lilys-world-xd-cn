using System;
using System.Text;
using System.Text.RegularExpressions;

namespace LilysWorldCN.Core
{
    public static class TextNormalizer
    {
        private static readonly Regex PureNumberOrTimeRegex = new Regex(
            @"^[\s\d\.,:\-/\+%$#\(\)\[\]<>~=*_|\\!?\u2022]+$",
            RegexOptions.Compiled);

        private static readonly Regex PureUrlOrEmailRegex = new Regex(
            @"^\s*((https?://|www\.)\S+|[\w\.\-\+]+@[\w\.\-]+\.[A-Za-z]{2,})\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string NormalizeLineEndings(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            if (text.IndexOf('\r') < 0)
            {
                return text;
            }

            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        /// <summary>
        /// 规范化文本用于查表：统一换行、清除零宽字符、全角标点与弯引号归一化、折叠行内连续空白并裁剪首尾空白。
        /// 保留多行换行结构。
        /// </summary>
        public static string NormalizeForLookup(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            string unified = NormalizeLineEndings(text);
            var sb = new StringBuilder(unified.Length);
            bool prevSpace = false;
            bool atLineStart = true;

            for (int i = 0; i < unified.Length; i++)
            {
                char c = unified[i];

                // 跳过零宽字符和 BOM
                if (c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF')
                {
                    continue;
                }

                if (c == '\n')
                {
                    // 去除行尾多余空格
                    while (sb.Length > 0 && sb[sb.Length - 1] == ' ')
                    {
                        sb.Length--;
                    }
                    sb.Append('\n');
                    prevSpace = false;
                    atLineStart = true;
                    continue;
                }

                if (c == ' ' || c == '\t' || c == '\u00A0' || c == '\u3000')
                {
                    if (!atLineStart && !prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                    continue;
                }

                atLineStart = false;
                prevSpace = false;

                switch (c)
                {
                    case '\u2018': // ‘
                    case '\u2019': // ’
                    case '\u2032': // ′
                        sb.Append('\'');
                        break;
                    case '\u201C': // “
                    case '\u201D': // ”
                        sb.Append('"');
                        break;
                    case '\u2026': // …
                        sb.Append("...");
                        break;
                    case '\u2013': // –
                    case '\u2014': // —
                        sb.Append('-');
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            // 裁剪末尾空白与多余空行边缘空白
            int start = 0;
            int end = sb.Length - 1;
            while (start <= end && char.IsWhiteSpace(sb[start]))
            {
                start++;
            }
            while (end >= start && char.IsWhiteSpace(sb[end]))
            {
                end--;
            }

            if (start > end)
            {
                return string.Empty;
            }

            return sb.ToString(start, end - start + 1);
        }

        /// <summary>
        /// 更宽松的跨行空白折叠，用于处理 Inspector 中因文本框宽度差异产生的手动换行。
        /// </summary>
        public static string CollapseAllWhitespace(string text)
        {
            string norm = NormalizeForLookup(text);
            if (string.IsNullOrEmpty(norm))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(norm.Length);
            bool prevSpace = false;
            for (int i = 0; i < norm.Length; i++)
            {
                char c = norm[i];
                if (c == '\n' || c == ' ')
                {
                    if (!prevSpace)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    prevSpace = false;
                }
            }

            return sb.ToString().Trim();
        }

        public static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                if (IsCjkChar(text[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsCjkChar(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) ||
                   (c >= 0x3400 && c <= 0x4DBF) ||
                   (c >= 0xF900 && c <= 0xFAFF) ||
                   (c >= 0x3000 && c <= 0x303F) ||
                   (c >= 0xFF01 && c <= 0xFF60);
        }

        public static bool IsNonTranslatableLiteral(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (PureNumberOrTimeRegex.IsMatch(text))
            {
                return true;
            }

            if (PureUrlOrEmailRegex.IsMatch(text))
            {
                return true;
            }

            return false;
        }
    }
}
