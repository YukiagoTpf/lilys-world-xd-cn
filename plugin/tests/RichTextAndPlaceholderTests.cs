using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    public sealed class RichTextAndPlaceholderTests
    {
        [Fact]
        public void StripOuterWrapperHandlesNestedTagsAndWhitespace()
        {
            var res = RichTextProtector.StripOuterWrapper("  <color=#00FF00><b><i>Hello World</i></b></color>\n");
            Assert.Equal("  <color=#00FF00><b><i>", res.Prefix);
            Assert.Equal("Hello World", res.CoreText);
            Assert.Equal("</i></b></color>\n", res.Suffix);
            Assert.Equal("  <color=#00FF00><b><i>你好世界</i></b></color>\n", res.Rewrap("你好世界"));
        }

        [Fact]
        public void StripOuterWrapperDoesNotBreakSiblingSameTags()
        {
            const string sibling = "<b>First</b> and <b>Second</b>";
            var res = RichTextProtector.StripOuterWrapper(sibling);
            Assert.Equal(string.Empty, res.Prefix);
            Assert.Equal(sibling, res.CoreText);
            Assert.Equal(string.Empty, res.Suffix);
        }

        [Fact]
        public void StripOuterWrapperHandlesNestedSameTagCorrectly()
        {
            const string nested = "<color=#FFF>Outer <color=#F00>Inner</color> End</color>";
            var res = RichTextProtector.StripOuterWrapper(nested);
            Assert.Equal("<color=#FFF>", res.Prefix);
            Assert.Equal("Outer <color=#F00>Inner</color> End", res.CoreText);
            Assert.Equal("</color>", res.Suffix);
        }

        [Fact]
        public void ValidateTranslationChecksLinkIdsAndPlaceholders()
        {
            Assert.True(RichTextProtector.ValidateTranslation(
                "Hello [adminname], click <link=\"clue_01\">here</link> ({0}).",
                "你好 [adminname]，点击<link=\"clue_01\">这里</link>（{0}）。").IsValid);

            Assert.False(RichTextProtector.ValidateTranslation(
                "Click <link=\"clue_01\">here</link>",
                "点击<link=\"线索_01\">这里</link>").IsValid);

            Assert.False(RichTextProtector.ValidateTranslation(
                "Welcome {[PLAYER_NAME]}!",
                "欢迎你！").IsValid);

            Assert.False(RichTextProtector.ValidateTranslation(
                "User: [adminname]",
                "用户：管理员").IsValid);
        }

        [Fact]
        public void TextNormalizerSkipsNumbersUrlsAndEmails()
        {
            Assert.True(TextNormalizer.IsNonTranslatableLiteral("12:45"));
            Assert.True(TextNormalizer.IsNonTranslatableLiteral("2024/05/01"));
            Assert.True(TextNormalizer.IsNonTranslatableLiteral("https://lilysworld.example.com/home"));
            Assert.True(TextNormalizer.IsNonTranslatableLiteral("admin@lilysworld.net"));
            Assert.False(TextNormalizer.IsNonTranslatableLiteral("Open Settings"));
            Assert.True(TextNormalizer.ContainsCjk("中文测试"));
            Assert.False(TextNormalizer.ContainsCjk("Pure English 123"));
        }
    }
}
