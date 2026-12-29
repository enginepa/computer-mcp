// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using ComputerMcp.Core;

namespace ComputerMcp.Gateway;

/// <summary>
/// Embedded zero-CDN management &amp; telemetry console served at GET /ui.
/// Assembled at startup from embedded Gateway/Ui/{index.html,app.css,app.js} resources.
/// </summary>
internal static class SettingsUiPage
{
    private const string IndexResourceName = "ComputerMcp.Gateway.Ui.index.html";
    private const string CssResourceName = "ComputerMcp.Gateway.Ui.app.css";
    private const string JsResourceName = "ComputerMcp.Gateway.Ui.app.js";

    public static readonly string Html = BuildHtml();

    public static readonly string ETag = ComputeETag(Html);

    internal static bool MatchesIfNoneMatch(string? ifNoneMatchHeader)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatchHeader))
        {
            return false;
        }

        string normalizedCurrent = NormalizeETag(ETag);
        foreach (string rawPart in ifNoneMatchHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawPart == "*")
            {
                return true;
            }
            if (string.Equals(NormalizeETag(rawPart), normalizedCurrent, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeETag(string value)
    {
        ReadOnlySpan<char> span = value.AsSpan().Trim();
        if (span.StartsWith("W/", StringComparison.Ordinal))
        {
            span = span[2..].Trim();
        }
        return span.ToString();
    }

    private static string BuildHtml()
    {
        string template = ReadEmbeddedText(IndexResourceName);
        string css = ReadEmbeddedText(CssResourceName);
        string js = ReadEmbeddedText(JsResourceName);

        return template
            .Replace("/*__CMCP_CSS__*/", css, StringComparison.Ordinal)
            .Replace("/*__CMCP_JS__*/", js, StringComparison.Ordinal)
            .Replace("__CMCP_VERSION__", AppVersion.Current, StringComparison.Ordinal);
    }

    private static string ComputeETag(string content)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return $"\"{Convert.ToHexStringLower(hash, 0, 16)}\"";
    }

    private static string ReadEmbeddedText(string resourceName)
    {
        Assembly asm = typeof(SettingsUiPage).Assembly;
        using Stream stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded UI resource: {resourceName}");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
