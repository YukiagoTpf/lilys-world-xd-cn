using System;

namespace LilysWorldCN.Core
{
    /// <summary>
    /// 任务栏 12 小时制时钟与动态日期格式中文化纯逻辑辅助类。
    /// 纯 C# 无 Unity 依赖，同时编译进插件与 xUnit 单元测试工程。
    /// </summary>
    public static class ClockAndDateFormatHelper
    {
        public const string ChineseFullDateFormat = "yyyy'年'M'月'd'日'";
        public const string ChineseMonthDayFormat = "M'月'd'日'";
        public const string ChineseYearMonthFormat = "yyyy'年'M'月'";
        public const string ChineseMonthOnlyFormat = "M'月'";

        /// <summary>
        /// 将英文 12 小时制时间字符串（"h:mm AM/PM" 或 "h:mm:ss AM/PM"）转为干净中文 "上午 h:mm" / "下午 h:mm"（含可选秒）。
        /// 对于空串、24 小时制、已转换中文文本或任意非 AM/PM 结尾字符串，首字符判定 O(1) 零分配短路返回 false。
        /// </summary>
        public static bool TryFormatChineseClock(string rawTime, out string formatted)
        {
            formatted = null;
            if (string.IsNullOrEmpty(rawTime))
            {
                return false;
            }

            int end = rawTime.Length - 1;
            while (end >= 0 && char.IsWhiteSpace(rawTime[end]))
            {
                end--;
            }

            // 最短合法输入如 "1:00 AM"（长度 7），无空格紧凑形式如 "1:00AM"（长度 6）
            if (end < 5)
            {
                return false;
            }

            // O(1) 快速短路：已转换为中文（如 "下午 8:15"）或 24 小时制（如 "20:15"）末尾不是 'M'/'m'，零分配直接返回
            char last = rawTime[end];
            if (last != 'M' && last != 'm')
            {
                return false;
            }

            char prev = rawTime[end - 1];
            bool isPm;
            if (prev == 'A' || prev == 'a')
            {
                isPm = false;
            }
            else if (prev == 'P' || prev == 'p')
            {
                isPm = true;
            }
            else
            {
                return false;
            }

            int start = 0;
            while (start <= end - 2 && char.IsWhiteSpace(rawTime[start]))
            {
                start++;
            }

            int timeEnd = end - 2;
            while (timeEnd >= start && char.IsWhiteSpace(rawTime[timeEnd]))
            {
                timeEnd--;
            }

            if (timeEnd < start)
            {
                return false;
            }

            // 严格解析 h:mm 或 h:mm:ss（1~2 位小时，严格 2 位分钟，可选严格 2 位秒）
            int pos = start;
            if (!TryReadDigits(rawTime, ref pos, timeEnd, 1, 2, out int hour) || hour < 1 || hour > 12)
            {
                return false;
            }

            if (pos > timeEnd || rawTime[pos] != ':')
            {
                return false;
            }
            pos++;

            if (!TryReadDigits(rawTime, ref pos, timeEnd, 2, 2, out int minute) || minute < 0 || minute > 59)
            {
                return false;
            }

            if (pos <= timeEnd)
            {
                if (rawTime[pos] != ':')
                {
                    return false;
                }
                pos++;

                if (!TryReadDigits(rawTime, ref pos, timeEnd, 2, 2, out int second) || second < 0 || second > 59)
                {
                    return false;
                }

                if (pos != timeEnd + 1)
                {
                    return false;
                }
            }

            string timePart = rawTime.Substring(start, timeEnd - start + 1);
            formatted = (isPm ? "下午 " : "上午 ") + timePart;
            return true;
        }

        /// <summary>
        /// 判断并中文化 .NET 自定义日期格式字符串：
        /// 仅将含未转义英文月份名占位符（MMM / MMMM，如 "MMMM d, yyyy"）的自然语言格式替换为对应中文格式（如 "yyyy'年'M'月'd'日'"）；
        /// 严格保留纯数字/紧凑/密码类格式（如 "MM/dd/yyyy"、"yyyyMMdd"、"yyyy-MM-dd"）以及已含中文的格式。
        /// </summary>
        public static bool TryLocalizeDateFormat(string currentFormat, out string localizedFormat)
        {
            localizedFormat = null;
            if (string.IsNullOrWhiteSpace(currentFormat))
            {
                return false;
            }

            if (TextNormalizer.ContainsCjk(currentFormat))
            {
                return false;
            }

            // O(1) 快速短路：绝大多数数字格式（如 "MM/dd/yyyy"、"yyyyMMdd"）不含 "MMM"
            if (currentFormat.IndexOf("MMM", StringComparison.Ordinal) < 0)
            {
                return false;
            }

            bool hasLongMonth = false;
            bool hasYear = false;
            bool hasDayOfMonth = false;

            int i = 0;
            int len = currentFormat.Length;
            while (i < len)
            {
                char ch = currentFormat[i];

                // 跳过单引号/双引号字面量
                if (ch == '\'' || ch == '"')
                {
                    char quote = ch;
                    i++;
                    while (i < len && currentFormat[i] != quote)
                    {
                        i++;
                    }
                    if (i < len)
                    {
                        i++;
                    }
                    continue;
                }

                // 跳过反斜杠转义字符
                if (ch == '\\')
                {
                    i += (i + 1 < len) ? 2 : 1;
                    continue;
                }

                if (ch == 'M')
                {
                    int run = CountRun(currentFormat, i, 'M');
                    if (run >= 3)
                    {
                        hasLongMonth = true;
                    }
                    i += run;
                    continue;
                }

                if (ch == 'y')
                {
                    int run = CountRun(currentFormat, i, 'y');
                    hasYear = true;
                    i += run;
                    continue;
                }

                if (ch == 'd')
                {
                    int run = CountRun(currentFormat, i, 'd');
                    // d / dd 表示日期（日）；ddd / dddd 表示星期
                    if (run <= 2)
                    {
                        hasDayOfMonth = true;
                    }
                    i += run;
                    continue;
                }

                i++;
            }

            if (!hasLongMonth)
            {
                return false;
            }

            if (hasYear && hasDayOfMonth)
            {
                localizedFormat = ChineseFullDateFormat;
            }
            else if (!hasYear && hasDayOfMonth)
            {
                localizedFormat = ChineseMonthDayFormat;
            }
            else if (hasYear)
            {
                localizedFormat = ChineseYearMonthFormat;
            }
            else
            {
                localizedFormat = ChineseMonthOnlyFormat;
            }

            return !string.Equals(currentFormat, localizedFormat, StringComparison.Ordinal);
        }

        private static int CountRun(string s, int start, char target)
        {
            int count = 0;
            while (start + count < s.Length && s[start + count] == target)
            {
                count++;
            }
            return count;
        }

        private static bool TryReadDigits(string s, ref int pos, int maxEnd, int minDigits, int maxDigits, out int value)
        {
            value = 0;
            int count = 0;
            while (pos <= maxEnd && count < maxDigits)
            {
                char c = s[pos];
                if (c < '0' || c > '9')
                {
                    break;
                }
                value = (value * 10) + (c - '0');
                pos++;
                count++;
            }

            if (count < minDigits)
            {
                return false;
            }

            // 确认后面没有紧跟超出 maxDigits 的额外数字（避免 "123:00 PM" 被截断误解析）
            if (pos <= maxEnd && s[pos] >= '0' && s[pos] <= '9')
            {
                return false;
            }

            return true;
        }
    }
}
