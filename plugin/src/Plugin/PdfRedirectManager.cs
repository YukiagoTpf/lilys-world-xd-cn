using System;
using System.Diagnostics;
using System.IO;
using BepInEx.Logging;
using LilysWorldCN.Core;
using UnityEngine;

namespace LilysWorldCN.Plugin
{
    /// <summary>
    /// 中文版 PDF 电子书本地重定向与离线打开管理器（供 PDFDownloader 与 OpenLink.OpenEbook 双点拦截调用）。
    /// 按优先顺序查找：media/RadiantPathEbook_zh.pdf -> assets/RadiantPathEbook_zh.pdf -> StreamingAssets/RadiantPathEbook.pdf。
    /// </summary>
    public sealed class PdfRedirectManager
    {
        private readonly string _mediaDir;
        private readonly string _assetsDir;
        private readonly PluginConfig _config;
        private readonly ManualLogSource _logger;

        public PdfRedirectManager(string mediaDir, PluginConfig config, ManualLogSource logger)
        {
            _mediaDir = mediaDir;
            string root = Path.GetDirectoryName(mediaDir) ?? mediaDir;
            _assetsDir = Path.Combine(root, "assets");
            _config = config;
            _logger = logger;
        }

        public bool TryResolveChinesePdf(string originalPdfPath, out string chinesePdfPath)
        {
            chinesePdfPath = null;
            if (!_config.EnablePdfRedirect.Value)
            {
                return false;
            }

            string preferred = _config.ChinesePdfFileName.Value;

            // 1. 优先插件 media/ 目录
            string resolved = ResourceRedirectHelper.ResolveRedirectedPdfPath(_mediaDir, originalPdfPath, preferred);
            if (!string.IsNullOrEmpty(resolved))
            {
                chinesePdfPath = resolved;
                return true;
            }

            // 2. 兼容插件 assets/ 目录
            resolved = ResourceRedirectHelper.ResolveRedirectedPdfPath(_assetsDir, originalPdfPath, preferred);
            if (!string.IsNullOrEmpty(resolved))
            {
                chinesePdfPath = resolved;
                return true;
            }

            // 3. 离线兜底：游戏内置 StreamingAssets/RadiantPathEbook.pdf（至少保证国内断网环境能打开电子书）
            try
            {
                string streamingFallback = Path.Combine(Application.streamingAssetsPath, "RadiantPathEbook.pdf");
                if (File.Exists(streamingFallback))
                {
                    chinesePdfPath = streamingFallback;
                    return true;
                }
            }
            catch
            {
                // 忽略早期无 StreamingAssets 异常
            }

            return false;
        }

        public bool TryCopyToDownloadsAndOpen(string requestedFileName, string originalUrlOrPath)
        {
            if (!TryResolveChinesePdf(originalUrlOrPath, out string sourcePdf))
            {
                return false;
            }

            try
            {
                string downloadsDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads");
                Directory.CreateDirectory(downloadsDir);

                string targetName = string.IsNullOrWhiteSpace(requestedFileName)
                    ? "RadiantPathIntro_zh.pdf"
                    : requestedFileName.Trim();

                // 若定位到的是中文版 PDF 且原名是英文，保留或复制到 Downloads 下直接打开
                string destPath = Path.Combine(downloadsDir, targetName);
                try
                {
                    File.Copy(sourcePdf, destPath, overwrite: true);
                }
                catch (IOException)
                {
                    // 目标文件可能正被 PDF 阅读器占用，改直接打开源本地文件
                    destPath = sourcePdf;
                }

                _logger.LogInfo($"[PdfRedirectManager] Opening localized PDF: '{destPath}' (source='{sourcePdf}')");
                Process.Start(new ProcessStartInfo(destPath) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError($"[PdfRedirectManager] Failed to open redirected PDF '{sourcePdf}': {ex.Message}");
                return false;
            }
        }
    }
}
