using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LilysWorldCN.Plugin
{
    public static class UnityHierarchyHelper
    {
        public static string GetSceneName(Component component)
        {
            if (component == null)
            {
                return string.Empty;
            }

            GameObject go = component.gameObject;
            if (go == null)
            {
                return string.Empty;
            }

            return go.scene.IsValid() ? (go.scene.name ?? string.Empty) : string.Empty;
        }

        public static string GetHierarchyPath(Transform transform)
        {
            if (transform == null)
            {
                return string.Empty;
            }

            var stack = new Stack<string>(8);
            Transform current = transform;
            while (current != null)
            {
                stack.Push(current.name);
                current = current.parent;
            }

            var sb = new StringBuilder(64);
            bool first = true;
            while (stack.Count > 0)
            {
                if (!first)
                {
                    sb.Append('/');
                }
                sb.Append(stack.Pop());
                first = false;
            }

            return sb.ToString();
        }

        /// <summary>
        /// 判定该 TMP_Text 是否属于某个 TMP_InputField 的用户输入文本组件（绝不可自动翻译用户输入内容）。
        /// 注意：InputField 的 placeholder 可以安全翻译，不在此拦截范围。
        /// </summary>
        public static bool IsInputFieldDisplayText(TMP_Text tmp)
        {
            if (tmp == null)
            {
                return false;
            }

            TMP_InputField parentInput = tmp.GetComponentInParent<TMP_InputField>(true);
            return parentInput != null && ReferenceEquals(parentInput.textComponent, tmp);
        }

        /// <summary>
        /// 判定该 UnityEngine.UI.Text 是否属于某个旧版 InputField 的用户输入文本组件。
        /// </summary>
        public static bool IsInputFieldDisplayText(Text uiText)
        {
            if (uiText == null)
            {
                return false;
            }

            InputField parentInput = uiText.GetComponentInParent<InputField>(true);
            return parentInput != null && ReferenceEquals(parentInput.textComponent, uiText);
        }
    }
}
