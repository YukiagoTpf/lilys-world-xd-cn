using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace LilysWorldCN.Core
{
    /// <summary>
    /// 针对游戏内中文解谜输入、记事本 BMP 字符安全、SAPI5 中文语音注入与内置解谜保护白名单的纯逻辑辅助类。
    /// </summary>
    public static class PuzzleCompatHelper
    {
        /// <summary>
        /// 来自逆向审计的绝不可在任何显示层误翻的严格技术字面量白名单（邮箱、密码、数字/日期/电话码、URL、内部路由 ID、剧情网名、Yarn 说话人前缀）。
        /// 注意：不包含 "New Tab"、"History"、"Blog" 或普通自由问答英文词（如 "cat"、"trash"、"help"），避免误伤正常 UI 与剧情翻译。
        /// </summary>
        public static readonly string[] BuiltInProtectedTexts =
        {
            "radiantlilyhan@gmail.com",
            "lilysworldxd",
            "20030325",
            "4242399559",
            "8058069860",
            "0140",
            "140",
            "Admin",
            "Password123",
            "user1",
            "user2",
            "user3",
            "Password1",
            "Password2",
            "Password3",
            "hopetherapycenter.com",
            "girlygames.com/dressup",
            "girlygames.com/dressupcomplete/id:6565",
            "404Tab",
            "404",
            "GalleryViewAddress",
            "galleryreturnaddress",
            "defaultgalleryreturnaddress",
            "PlayGameAddress",
            "FinishedGamePageAddress",
            "lilypad89",
            "Simonb",
            "Me:",
            "Them:",
            "Friend:"
        };

        /// <summary>
        /// WhereDidYouFind 谜题保留英文原词后追加的默认简体中文同义词。
        /// </summary>
        public static readonly string[] WhereDidYouFindChineseKeywords =
        {
            "垃圾桶",
            "垃圾",
            "垃圾箱",
            "废物箱",
            "垃圾堆"
        };

        private static readonly Regex SapiVoiceCreationRegex = new Regex(
            @"(?<var>\$[A-Za-z_][A-Za-z0-9_]*)\s*=\s*New-Object\s+-ComObject\s+SAPI\.SpVoice",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// 修复 PhoneChatDialogueHelper.ContainsAsWholeWord 对中文无空格句子的分词 Bug：
        /// - 若 keyword 包含任意 CJK 字符，直接做不区分大小写的子串匹配；
        /// - 若 keyword 为纯英文/数字，保持原有整词边界判定逻辑。
        /// </summary>
        public static bool ContainsAsWholeWordCjkSafe(string haystack, string keyword)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(keyword))
            {
                return false;
            }

            if (TextNormalizer.ContainsCjk(keyword))
            {
                return haystack.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            int startIndex = 0;
            while (startIndex <= haystack.Length - keyword.Length)
            {
                int idx = haystack.IndexOf(keyword, startIndex, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    return false;
                }

                bool leftOk = idx == 0 || !IsWordChar(haystack[idx - 1]);
                int end = idx + keyword.Length;
                bool rightOk = end >= haystack.Length || !IsWordChar(haystack[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }

                startIndex = idx + 1;
            }

            return false;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        /// <summary>
        /// 判定聊天输入是否为请求提示的指令（同时兼容原版 "help" 与中文 "帮助" / "提示"）。
        /// </summary>
        public static bool IsHelpCommandInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            string trimmed = input.Trim();
            return string.Equals(trimmed, "help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "帮助", StringComparison.Ordinal) ||
                   string.Equals(trimmed, "提示", StringComparison.Ordinal) ||
                   string.Equals(trimmed, "/help", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "/帮助", StringComparison.Ordinal);
        }

        /// <summary>
        /// 移除 UTF-16 非 BMP 代理对字符（如 Emoji），避免 NotepadTyper 的 PostMessageW(WM_CHAR) 拆包乱码。
        /// </summary>
        public static string SanitizeForNotepadBmp(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            bool hasSurrogate = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsSurrogate(text[i]))
                {
                    hasSurrogate = true;
                    break;
                }
            }

            if (!hasSurrogate)
            {
                return text;
            }

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsSurrogate(text[i]))
                {
                    sb.Append(text[i]);
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// 保留原关键词数组全部英文项并追加去重后的中文同义词。
        /// </summary>
        public static string[] AppendUniqueKeywords(string[] existing, IEnumerable<string> additions)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (existing != null)
            {
                foreach (string item in existing)
                {
                    if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim()))
                    {
                        list.Add(item.Trim());
                    }
                }
            }

            if (additions != null)
            {
                foreach (string item in additions)
                {
                    if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim()))
                    {
                        list.Add(item.Trim());
                    }
                }
            }

            return list.ToArray();
        }

        /// <summary>
        /// 为逗号分隔的 Yarn SetCorrectAnswers / StripForCorrectAnswers 关键词保留原英文并追加翻译包中登记的中文同义词。
        /// </summary>
        public static string ExpandCsvKeywords(string keywordsCsv, Func<string, string> synonymLookup)
        {
            if (string.IsNullOrWhiteSpace(keywordsCsv) || synonymLookup == null)
            {
                return keywordsCsv;
            }

            string[] parts = keywordsCsv.Split(',');
            var result = new List<string>(parts.Length * 2);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < parts.Length; i++)
            {
                string raw = parts[i].Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    continue;
                }

                if (seen.Add(raw))
                {
                    result.Add(raw);
                }

                string mapped = synonymLookup(raw);
                if (!string.IsNullOrWhiteSpace(mapped))
                {
                    string[] extraParts = mapped.Split(new[] { ',', '，', '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int j = 0; j < extraParts.Length; j++)
                    {
                        string ext = extraParts[j].Trim();
                        if (!string.IsNullOrEmpty(ext) && seen.Add(ext))
                        {
                            result.Add(ext);
                        }
                    }
                }
            }

            return string.Join(",", result);
        }

        /// <summary>
        /// 保护 Yarn 对话行首说话人前缀（Me: / Them: / Friend:），若译文意外遗漏则自动补回。
        /// </summary>
        public static string PreserveYarnSpeakerPrefix(string originalLine, string translatedLine)
        {
            if (string.IsNullOrEmpty(originalLine) || string.IsNullOrEmpty(translatedLine))
            {
                return translatedLine;
            }

            string[] prefixes = { "Me:", "Them:", "Friend:" };
            for (int i = 0; i < prefixes.Length; i++)
            {
                string p = prefixes[i];
                if (originalLine.StartsWith(p, StringComparison.Ordinal) &&
                    !translatedLine.StartsWith(p, StringComparison.Ordinal))
                {
                    bool hasSpaceAfter = originalLine.Length > p.Length && originalLine[p.Length] == ' ';
                    return p + (hasSpaceAfter && !translatedLine.StartsWith(" ", StringComparison.Ordinal) ? " " : string.Empty) + translatedLine;
                }
            }

            return translatedLine;
        }

        /// <summary>
        /// 去除字符串中的所有 TMP 尖括号富文本标签（用于 JournalController 逐字打字机防暴露标签源码）。
        /// </summary>
        public static string StripTmpRichTextTags(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            {
                return text;
            }

            return Regex.Replace(text, @"</?[A-Za-z][A-Za-z0-9\-]*(?:=[^<>]+)?>", string.Empty);
        }

        /// <summary>
        /// 向 WindowsTTS 生成的 SAPI5 PowerShell 脚本自动注入 Language=804 中文语音选择代码（带幂等检查）。
        /// </summary>
        public static string InjectChineseSapiVoiceSelection(string psScript, int extraRateOffset = 0)
        {
            if (string.IsNullOrEmpty(psScript))
            {
                return psScript;
            }

            if (psScript.IndexOf("Language=804", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return psScript;
            }

            return SapiVoiceCreationRegex.Replace(psScript, match =>
            {
                string varName = match.Groups["var"].Value;
                var sb = new StringBuilder();
                sb.Append(match.Value);
                sb.Append("; $zh = ");
                sb.Append(varName);
                sb.Append(".GetVoices('Language=804'); if ($zh.Count -gt 0) { ");
                sb.Append(varName);
                sb.Append(".Voice = $zh.Item(0) }");
                if (extraRateOffset != 0)
                {
                    int clamped = Math.Max(-10, Math.Min(10, extraRateOffset));
                    sb.Append("; ");
                    sb.Append(varName);
                    sb.Append($".Rate = [Math]::Max(-10, [Math]::Min(10, {varName}.Rate + ({clamped})))");
                }
                return sb.ToString();
            });
        }

        /// <summary>
        /// 将 PowerShell 命令编码为 UTF-16LE Base64，供 powershell.exe -EncodedCommand 使用，彻底免疫 ANSI/GBK 命令行编码损坏。
        /// </summary>
        public static string EncodePowerShellEncodedCommand(string psCommand)
        {
            if (string.IsNullOrEmpty(psCommand))
            {
                return string.Empty;
            }

            byte[] bytes = Encoding.Unicode.GetBytes(psCommand);
            return Convert.ToBase64String(bytes);
        }
    }
}
