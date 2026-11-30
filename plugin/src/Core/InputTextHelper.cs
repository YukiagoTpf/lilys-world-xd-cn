using System;
using System.Collections.Generic;

namespace LilysWorldCN.Core
{
    public readonly struct NotepadKeyStep
    {
        public NotepadKeyStep(char character, bool isNewline, bool requiresUnicodeMessage)
        {
            Character = character;
            IsNewline = isNewline;
            RequiresUnicodeMessage = requiresUnicodeMessage;
        }

        public char Character { get; }
        public bool IsNewline { get; }
        public bool RequiresUnicodeMessage { get; }
    }

    /// <summary>
    /// NotepadTyper 中文字符派发辅助逻辑：规范化换行并区分 ASCII 与 Unicode 字符（WM_CHAR 需使用 PostMessageW/SendMessageW Unicode 入口，不可调用 ANSI PostMessageA）。
    /// </summary>
    public static class InputTextHelper
    {
        public static List<NotepadKeyStep> BuildNotepadSteps(string text)
        {
            var steps = new List<NotepadKeyStep>();
            if (string.IsNullOrEmpty(text))
            {
                return steps;
            }

            string normalized = TextNormalizer.NormalizeLineEndings(text);
            for (int i = 0; i < normalized.Length; i++)
            {
                char c = normalized[i];
                if (c == '\n')
                {
                    steps.Add(new NotepadKeyStep('\r', true, false));
                }
                else
                {
                    steps.Add(new NotepadKeyStep(c, false, c > 0x7F));
                }
            }

            return steps;
        }

        public static bool ContainsNonAscii(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > 0x7F)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
