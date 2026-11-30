using System;
using System.Text;

namespace LilysWorldCN.Core
{
    /// <summary>
    /// 中文 Windows TTS 计时估算与 PowerShell 脚本安全转义工具。
    /// </summary>
    public static class TtsTimingHelper
    {
        /// <summary>
        /// 统计中英混排文本的等效“英语单词数”。
        /// 解决原版仅按空格分词导致中文整句被计为 1 个词而过早结束等待的问题。
        /// 估算基准：英语平均 1 词 ≈ 1.6~2 个中文汉字的朗读时间；标点停顿按 0.5 词折算。
        /// </summary>
        public static int EstimateEquivalentWordCount(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            int cjkChars = 0;
            int latinWords = 0;
            int pauseMarks = 0;
            bool inLatinWord = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (IsHanChar(c))
                {
                    cjkChars++;
                    if (inLatinWord)
                    {
                        latinWords++;
                        inLatinWord = false;
                    }
                }
                else if (char.IsLetterOrDigit(c) || c == '\'' || c == '-')
                {
                    inLatinWord = true;
                }
                else
                {
                    if (inLatinWord)
                    {
                        latinWords++;
                        inLatinWord = false;
                    }

                    if (IsPausePunctuation(c))
                    {
                        pauseMarks++;
                    }
                }
            }

            if (inLatinWord)
            {
                latinWords++;
            }

            // 1.7 个汉字约合 1 个英文单词的朗读时长，最少 1 词
            double equivalent = latinWords + (cjkChars / 1.7) + (pauseMarks * 0.45);
            return Math.Max(1, (int)Math.Ceiling(equivalent));
        }

        /// <summary>
        /// 按字符类型与语速估算建议朗读时长（秒）。
        /// </summary>
        public static float EstimateSpeechDurationSeconds(string text, int sapiRate = 0, float rateMultiplier = 1.0f)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0.5f;
            }

            int equivWords = EstimateEquivalentWordCount(text);
            // SAPI 默认 rate=0 约 2.6 等效词/秒（中文约 4.4 字/秒）
            double sapiScale = Math.Pow(1.12, Math.Max(-10, Math.Min(10, sapiRate)));
            double effectiveMultiplier = Math.Max(0.25, rateMultiplier) * sapiScale;
            double seconds = (equivWords / (2.6 * effectiveMultiplier)) + 0.45;
            return (float)Math.Max(0.6, seconds);
        }

        /// <summary>
        /// 将文本安全编码为 UTF-8 Base64，供 PowerShell 通过
        /// [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('...')) 还原，
        /// 彻底规避 Windows 命令行代码页（GBK/CP936）与单引号/特殊字符注入导致中文乱码。
        /// </summary>
        public static string EncodeForPowerShellUtf8Base64(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return Convert.ToBase64String(bytes);
        }

        /// <summary>
        /// 构造在 PowerShell 中调用 SAPI.SpVoice / System.Speech 的安全朗读命令（自动优先选择中文语音，无中文语音时静默回退默认语音）。
        /// </summary>
        public static string BuildPowerShellSpeakCommand(string text, int rate = 0, bool preferChineseVoice = true)
        {
            string b64 = EncodeForPowerShellUtf8Base64(text ?? string.Empty);
            int clampedRate = Math.Max(-10, Math.Min(10, rate));

            var sb = new StringBuilder();
            sb.Append("Add-Type -AssemblyName System.Speech; ");
            sb.Append("$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; ");
            if (preferChineseVoice)
            {
                sb.Append("$v = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -like 'zh*' } | Select-Object -First 1; ");
                sb.Append("if ($null -ne $v) { $s.SelectVoice($v.VoiceInfo.Name) }; ");
            }
            sb.Append($"$s.Rate = {clampedRate}; ");
            sb.Append($"$t = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{b64}')); ");
            sb.Append("$s.Speak($t); $s.Dispose();");
            return sb.ToString();
        }

        private static bool IsHanChar(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) ||
                   (c >= 0x3400 && c <= 0x4DBF) ||
                   (c >= 0xF900 && c <= 0xFAFF);
        }

        private static bool IsPausePunctuation(char c)
        {
            return c == ',' || c == '.' || c == '!' || c == '?' || c == ';' || c == ':' ||
                   c == '，' || c == '。' || c == '！' || c == '？' || c == '；' || c == '：' || c == '、' || c == '\n';
        }
    }
}
