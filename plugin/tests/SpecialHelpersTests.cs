using System;
using System.IO;
using System.Text;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    public sealed class SpecialHelpersTests
    {
        [Fact]
        public void TtsTimingHelperCalculatesRealisticChineseEquivalentWordCount()
        {
            int empty = TtsTimingHelper.EstimateEquivalentWordCount("   ");
            Assert.Equal(0, empty);

            // 17 个汉字 + 2 个中文标点，绝不应像 Split(' ') 那样被算作 1 个词
            int zhWords = TtsTimingHelper.EstimateEquivalentWordCount("欢迎来到莉莉的世界，一切都会好起来的。");
            Assert.True(zhWords >= 10, $"Expected >= 10 equivalent words, got {zhWords}");

            float duration = TtsTimingHelper.EstimateSpeechDurationSeconds("欢迎来到莉莉的世界，一切都会好起来的。");
            Assert.True(duration >= 3.5f && duration <= 12.0f, $"Unexpected duration: {duration}");
        }

        [Fact]
        public void TtsPowerShellCommandEncodesChineseViaUtf8Base64()
        {
            const string sample = "别回头，'莉莉'正在看着你！\"真的\"";
            string cmd = TtsTimingHelper.BuildPowerShellSpeakCommand(sample, rate: -1, preferChineseVoice: true);

            string expectedB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(sample));
            Assert.Contains(expectedB64, cmd);
            Assert.Contains("Culture.Name -like 'zh*'", cmd);
            Assert.Contains("$s.Rate = -1;", cmd);
            // 原始中文单引号不应直接暴露在命令字符串里造成语法注入
            Assert.DoesNotContain("'莉莉'", cmd);
        }

        [Fact]
        public void NotepadInputHelperMarksChineseCharsForUnicodeDispatch()
        {
            var steps = InputTextHelper.BuildNotepadSteps("Hi莉莉\r\nOK");
            Assert.Equal(7, steps.Count);
            Assert.False(steps[0].RequiresUnicodeMessage); // 'H'
            Assert.False(steps[1].RequiresUnicodeMessage); // 'i'
            Assert.True(steps[2].RequiresUnicodeMessage);  // '莉'
            Assert.True(steps[3].RequiresUnicodeMessage);  // '莉'
            Assert.True(steps[4].IsNewline);               // '\r'
            Assert.Equal('\r', steps[4].Character);
            Assert.False(steps[5].RequiresUnicodeMessage); // 'O'
            Assert.False(steps[6].RequiresUnicodeMessage); // 'K'
        }

        [Fact]
        public void ResourceRedirectHelperResolvesAssetsSafely()
        {
            string root = Path.Combine(Path.GetTempPath(), "LilysWorldCN_Res_" + Guid.NewGuid().ToString("N"));
            string texDir = Path.Combine(root, "textures");
            string fontDir = Path.Combine(root, "fonts");
            string mediaDir = Path.Combine(root, "media");
            Directory.CreateDirectory(texDir);
            Directory.CreateDirectory(fontDir);
            Directory.CreateDirectory(mediaDir);

            try
            {
                string pngPath = Path.Combine(texDir, "DesktopIcon_Mail.png");
                File.WriteAllBytes(pngPath, new byte[] { 137, 80, 78, 71 });

                string fontPath = Path.Combine(fontDir, "NotoSansSC-Bold.ttf");
                File.WriteAllBytes(fontPath, new byte[] { 0, 1, 0, 0 });

                string pdfPath = Path.Combine(mediaDir, "RadiantPathEbook_zh.pdf");
                File.WriteAllText(pdfPath, "%PDF-1.4");

                // 清理 Unity (Instance) 后缀
                Assert.Equal(
                    pngPath,
                    ResourceRedirectHelper.ResolveTextureFilePath(texDir, "DesktopIcon_Mail (Instance)", null));

                // 路径遍历拦截
                Assert.Null(ResourceRedirectHelper.ResolveTextureFilePath(texDir, "../DesktopIcon_Mail", null));

                // 显式字体覆盖
                Assert.Equal(
                    fontPath,
                    ResourceRedirectHelper.ResolveFontFilePath(fontDir, "Arial", "NotoSansSC-Bold.ttf"));

                // PDF 自动匹配 _zh 后缀
                Assert.Equal(
                    pdfPath,
                    ResourceRedirectHelper.ResolveRedirectedPdfPath(mediaDir, @"C:\Game\StreamingAssets\RadiantPathEbook.pdf"));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public void DisambiguatedTextureLookupPreventsSameNameCollisions()
        {
            string texDir = Path.Combine(Path.GetTempPath(), "LilysWorldCN_Tex_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(texDir);

            try
            {
                string thumbPng = Path.Combine(texDir, "Untitled design (12)@@241x187.png");
                string slideWidePng = Path.Combine(texDir, "GL-PitchDeck_Slide11_wide.png");
                string trevor28Png = Path.Combine(texDir, "Group181_Trevor28.png");
                string trevor26Png = Path.Combine(texDir, "Group181_Trevor26.png");
                string uniquePng = Path.Combine(texDir, "UniqueLogo.png");

                File.WriteAllBytes(thumbPng, new byte[] { 137, 80, 78, 71 });
                File.WriteAllBytes(slideWidePng, new byte[] { 137, 80, 78, 71 });
                File.WriteAllBytes(trevor28Png, new byte[] { 137, 80, 78, 71 });
                File.WriteAllBytes(trevor26Png, new byte[] { 137, 80, 78, 71 });
                File.WriteAllBytes(uniquePng, new byte[] { 137, 80, 78, 71 });

                string hash28 = ResourceRedirectHelper.ComputeShortSha256Hex(Encoding.UTF8.GetBytes("TREVOR_28_RAW"));
                string hash26 = ResourceRedirectHelper.ComputeShortSha256Hex(Encoding.UTF8.GetBytes("TREVOR_26_RAW"));

                var overrides = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["GL-PitchDeck_Slide11@@1920x1080"] = "GL-PitchDeck_Slide11_wide.png",
                    [$"Group 181@@1080x1946@@{hash28}"] = "Group181_Trevor28.png",
                    ["Game::Canvas/DatingApp/Card26/Photo"] = "Group181_Trevor26.png"
                };

                ResourceRedirectHelper.BuildTextureDisambiguationIndex(
                    texDir,
                    overrides,
                    out var disambBaseNames,
                    out var hashPrefixes);

                // 1. Untitled design (12) 241x187 命中带尺寸 PNG
                var ctxThumb = new TextureLookupContext("Game", "Canvas/Browser/Tab1", "", "Untitled design (12)", 241, 187);
                Assert.Equal(
                    thumbPng,
                    ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxThumb, overrides, disambBaseNames, hashPrefixes));

                // 2. 同名 1024x1024 人像绝不被误覆写
                var ctxPortrait = new TextureLookupContext("Game", "Canvas/Gallery/Portrait", "", "Untitled design (12)", 1024, 1024);
                Assert.Null(
                    ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxPortrait, overrides, disambBaseNames, hashPrefixes));

                // 3. GL-PitchDeck_Slide11 仅 1920x1080 命中，1080x1080 不误命中
                var ctxWide = new TextureLookupContext("Game", "Canvas/Slide", "", "GL-PitchDeck_Slide11", 1920, 1080);
                var ctxSquare = new TextureLookupContext("GameDuplicate", "Canvas/SlideSq", "", "GL-PitchDeck_Slide11", 1080, 1080);
                Assert.Equal(slideWidePng, ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxWide, overrides, disambBaseNames, hashPrefixes));
                Assert.Null(ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxSquare, overrides, disambBaseNames, hashPrefixes));

                // 4. 同名同分辨率 Group 181：按内容哈希区分 Trevor 28，按 Scene::Path 区分 Trevor 26
                var ctxT28 = new TextureLookupContext("Game", "Canvas/DatingApp/Card28/Photo", "", "Group 181", 1080, 1946, () => hash28);
                var ctxT26 = new TextureLookupContext("Game", "Canvas/DatingApp/Card26/Photo", "", "Group 181", 1080, 1946, () => hash26);
                Assert.Equal(trevor28Png, ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxT28, overrides, disambBaseNames, hashPrefixes));
                Assert.Equal(trevor26Png, ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxT26, overrides, disambBaseNames, hashPrefixes));

                // 5. 无碰撞的全局唯一贴图仍可走纯名称自动加载
                var ctxUnique = new TextureLookupContext("Game", "Canvas/Header", "", "UniqueLogo", 512, 128);
                Assert.Equal(uniquePng, ResourceRedirectHelper.ResolveTextureFilePathDisambiguated(texDir, in ctxUnique, overrides, disambBaseNames, hashPrefixes));
            }
            finally
            {
                Directory.Delete(texDir, true);
            }
        }
    }
}
