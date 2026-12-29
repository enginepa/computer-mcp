// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Text;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

/// <summary>
/// Embedded zero-CDN dark product-grade 7-tab management &amp; telemetry console served at GET /ui.
/// Tabs: 概览 (overview) / 分组 (groups) / 模型 (models) / 决策 (strategy) / 日志 (logs) / 任务 (jobs) / 设置 (settings).
/// </summary>
internal static class SettingsUiPage
{
    private const string IndexHtmlResource = "ComputerMcp.Gateway.Ui.index.html";
    private const string TokensCssResource = "ComputerMcp.Gateway.Ui.tokens.css";
    private const string AppCssResource = "ComputerMcp.Gateway.Ui.app.css";
    private const string AppJsResource = "ComputerMcp.Gateway.Ui.app.js";

    /// <summary>
    /// Pre-assembled single-file HTML for GET /ui with embedded CSS, JS, and current application version.
    /// </summary>
    public static readonly string Html = BuildHtml();

    private static string BuildHtml()
    {
        string indexHtml = ReadEmbeddedResource(IndexHtmlResource);
        string tokensCss = ReadEmbeddedResource(TokensCssResource);
        string appCss = ReadEmbeddedResource(AppCssResource);
        string appJs = ReadEmbeddedResource(AppJsResource);

        return indexHtml
            .Replace("/*__CMCP_TOKENS_CSS__*/", tokensCss, StringComparison.Ordinal)
            .Replace("/*__CMCP_APP_CSS__*/", appCss, StringComparison.Ordinal)
            .Replace("/*__CMCP_APP_JS__*/", appJs, StringComparison.Ordinal)
            .Replace("__CMCP_VERSION__", AppVersion.Current, StringComparison.Ordinal);
    }

    private static string ReadEmbeddedResource(string resourceName)
    {
        using Stream stream = typeof(SettingsUiPage).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded UI resource: {resourceName}");
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
