// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa & ComputerMcp contributors

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ComputerMcp.Core;

public sealed record AndroidShellResult(int ExitCode, string Stdout, string Stderr, byte[]? RawStdout = null);

public interface IAndroidShellRunner
{
    Task<AndroidShellResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutMs = 15000, bool captureBytes = false, CancellationToken ct = default);
}

internal sealed class ProcessAndroidShellRunner : IAndroidShellRunner
{
    public async Task<AndroidShellResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutMs = 15000, bool captureBytes = false, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        AndroidRootGuiBackend.StripBundledLdLibraryPath(psi.Environment);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Clamp(timeoutMs, 500, 60000));

        if (captureBytes)
        {
            using var ms = new MemoryStream();
            Task copyOut = proc.StandardOutput.BaseStream.CopyToAsync(ms, cts.Token);
            Task<string> readErr = proc.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(copyOut, readErr, proc.WaitForExitAsync(cts.Token));
            return new AndroidShellResult(proc.ExitCode, string.Empty, readErr.Result, ms.ToArray());
        }
        else
        {
            Task<string> readOut = proc.StandardOutput.ReadToEndAsync(cts.Token);
            Task<string> readErr = proc.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(readOut, readErr, proc.WaitForExitAsync(cts.Token));
            return new AndroidShellResult(proc.ExitCode, readOut.Result, readErr.Result);
        }
    }
}

/// <summary>
/// Cross-platform Android Root GUI backend implementing <see cref="IGuiBackend"/>
/// using native Android shell utilities (uiautomator, screencap, input, wm, dumpsys, am/monkey).
/// </summary>
public sealed class AndroidRootGuiBackend : IGuiBackend
{
    private static readonly Regex BoundsRegex = new(@"^\[(\d+),(\d+)\]\[(\d+),(\d+)\]$", RegexOptions.Compiled);
    private static readonly Regex WmSizeRegex = new(@"(\d+)\s*x\s*(\d+)", RegexOptions.Compiled);
    private static readonly Regex FocusAppRegex = new(@"mCurrentFocus=Window\{[^\}]*\s+([a-zA-Z0-9_.\$]+/[a-zA-Z0-9_.\$]+)\}", RegexOptions.Compiled);

    private readonly IAndroidShellRunner _runner;
    private readonly string _dumpPath;
    private readonly object _snapGate = new();
    private Dictionary<string, AndroidUiNode> _lastNodes = new(StringComparer.OrdinalIgnoreCase);
    private int _screenW = 1080;
    private int _screenH = 2400;

    public AndroidRootGuiBackend(IAndroidShellRunner? runner = null, string? dumpPath = null)
    {
        _runner = runner ?? new ProcessAndroidShellRunner();
        string? tmpDir = Environment.GetEnvironmentVariable("TMPDIR");
        if (string.IsNullOrWhiteSpace(tmpDir)) tmpDir = "/data/local/tmp";
        _dumpPath = dumpPath ?? Path.Combine(tmpDir, "cmcp_ui_dump.xml");
    }

    public bool IsAvailable => true;
    public string BackendName => "android-root-gui";

    /// <summary>
    /// Removes this process's AppContext.BaseDirectory from LD_LIBRARY_PATH in child processes
    /// on Android so bundled OpenSSL 3 libraries do not shadow system BoringSSL / Termux libs.
    /// </summary>
    internal static void StripBundledLdLibraryPath(IDictionary<string, string?> env)
    {
        if (!OperatingSystem.IsLinux()) return;
        if (!env.TryGetValue("LD_LIBRARY_PATH", out string? raw) || string.IsNullOrWhiteSpace(raw)) return;
        string selfDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        var kept = raw.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p =>
            {
                try { return !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)), selfDir, StringComparison.Ordinal); }
                catch { return true; }
            })
            .ToArray();
        if (kept.Length == 0) env.Remove("LD_LIBRARY_PATH");
        else env["LD_LIBRARY_PATH"] = string.Join(':', kept);
    }

    [DllImport("libc", EntryPoint = "geteuid", SetLastError = false)]
    private static extern uint GetEuidUnix();

    public static bool IsRunningAsRootUnix()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;
        try { return GetEuidUnix() == 0; } catch { return false; }
    }

    public static bool IsAvailableOnCurrentHost()
    {
        if (!OperatingSystem.IsLinux()) return false;
        if (!File.Exists("/system/bin/uiautomator") && !File.Exists("/system/bin/input")) return false;
        if (string.Equals(Environment.GetEnvironmentVariable("COMPUTER_MCP_ANDROID_GUI"), "0", StringComparison.Ordinal))
            return false;
        return IsRunningAsRootUnix()
            || string.Equals(Environment.GetEnvironmentVariable("COMPUTER_MCP_ANDROID_GUI"), "1", StringComparison.Ordinal);
    }

    public JsonObject? HandleMessage(JsonObject msg) => HandleMessageAsync(msg).GetAwaiter().GetResult();

    public async Task<JsonObject?> HandleMessageAsync(JsonObject msg)
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;

        return method switch
        {
            "notifications/initialized" or "notifications/cancelled" => null,
            "ping" => hasId ? Ok(idNode!, new JsonObject()) : null,
            "tools/list" => hasId ? Ok(idNode!, new JsonObject { ["tools"] = BuildToolDefinitions() }) : null,
            "resources/list" => hasId ? Ok(idNode!, new JsonObject { ["resources"] = new JsonArray() }) : null,
            "prompts/list" => hasId ? Ok(idNode!, new JsonObject { ["prompts"] = new JsonArray() }) : null,
            "tools/call" => hasId ? await HandleToolCallAsync(idNode!, msg["params"] as JsonObject) : null,
            _ => hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null,
        };
    }

    private async Task<JsonObject> HandleToolCallAsync(JsonNode idNode, JsonObject? p)
    {
        string name = p?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = p?["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            return name switch
            {
                "get_screen_snapshot" => OkText(idNode, await GetScreenSnapshotAsync(args)),
                "click_element" => OkText(idNode, await ClickElementAsync(args)),
                "type_into_element" => OkText(idNode, await TypeIntoElementAsync(args)),
                "mouse_click" => OkText(idNode, await MouseClickAsync(args)),
                "mouse_drag" => OkText(idNode, await MouseDragAsync(args)),
                "mouse_scroll" => OkText(idNode, await MouseScrollAsync(args)),
                "type_text" => OkText(idNode, await TypeTextAsync(args)),
                "key_press" => OkText(idNode, await KeyPressAsync(args)),
                "take_screenshot" => await TakeScreenshotAsync(idNode, args),
                "list_windows" => OkText(idNode, await ListWindowsAsync()),
                "focus_window" => OkText(idNode, await FocusWindowAsync(args)),
                "run_steps" => OkText(idNode, await RunStepsAsync(args)),
                _ => Error(idNode, -32601, $"Unknown Android GUI tool: {name}"),
            };
        }
        catch (Exception ex)
        {
            return Ok(idNode, new JsonObject
            {
                ["isError"] = true,
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = $"Android GUI error ({name}): {ex.Message}" },
                },
            });
        }
    }

    private async Task<string> GetScreenSnapshotAsync(JsonObject args)
    {
        int maxElements = Math.Clamp(GetInt(args, "maxElements", 120), 10, 400);

        // Query screen size (best-effort)
        var wmRes = await _runner.RunAsync("wm", ["size"], timeoutMs: 4000);
        if (wmRes.ExitCode == 0)
        {
            var matches = WmSizeRegex.Matches(wmRes.Stdout);
            if (matches.Count > 0)
            {
                var last = matches[^1]; // Override size appears last when present
                if (int.TryParse(last.Groups[1].Value, out int w) && int.TryParse(last.Groups[2].Value, out int h))
                {
                    _screenW = w;
                    _screenH = h;
                }
            }
        }

        string focusApp = await QueryCurrentFocusAsync();

        var dumpRes = await _runner.RunAsync("uiautomator", ["dump", _dumpPath], timeoutMs: 12000);
        string xmlText;
        if (dumpRes.ExitCode == 0 && File.Exists(_dumpPath))
        {
            xmlText = await File.ReadAllTextAsync(_dumpPath, Encoding.UTF8);
        }
        else if (dumpRes.Stdout.TrimStart().StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
              || dumpRes.Stdout.TrimStart().StartsWith("<hierarchy", StringComparison.OrdinalIgnoreCase))
        {
            // Supports test stubs or stdout-dumping wrappers
            xmlText = dumpRes.Stdout;
        }
        else
        {
            throw new InvalidOperationException($"uiautomator dump failed (exit={dumpRes.ExitCode}): {dumpRes.Stderr} {dumpRes.Stdout}".Trim());
        }

        List<AndroidUiNode> nodes = ParseUiAutomatorXml(xmlText, maxElements);
        lock (_snapGate)
        {
            _lastNodes = nodes.ToDictionary(n => n.Id, n => n, StringComparer.OrdinalIgnoreCase);
        }

        var sb = new StringBuilder();
        sb.AppendLine($"[Android Root GUI] {_screenW}x{_screenH} | Focus: {(string.IsNullOrEmpty(focusApp) ? "unknown" : focusApp)} | Elements: {nodes.Count}");
        foreach (var n in nodes)
        {
            string flags = BuildFlags(n);
            string label = !string.IsNullOrEmpty(n.Text) ? n.Text : n.ContentDesc;
            string rid = string.IsNullOrEmpty(n.ResourceId) ? string.Empty : $" rid={n.ResourceId}";
            sb.AppendLine($"{n.Id} [{n.ShortClass}] \"{Trunc(label, 64)}\"{rid} @({n.Cx},{n.Cy}) [{n.X1},{n.Y1},{n.X2},{n.Y2}]{flags}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static List<AndroidUiNode> ParseUiAutomatorXml(string xmlText, int maxElements = 150)
    {
        var doc = XDocument.Parse(xmlText);
        var result = new List<AndroidUiNode>();
        int idx = 0;

        foreach (var el in doc.Descendants("node"))
        {
            if (result.Count >= maxElements) break;

            string boundsRaw = el.Attribute("bounds")?.Value ?? string.Empty;
            var m = BoundsRegex.Match(boundsRaw);
            if (!m.Success) continue;

            int x1 = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int y1 = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int x2 = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            int y2 = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            if (x2 <= x1 || y2 <= y1) continue;

            string text = (el.Attribute("text")?.Value ?? string.Empty).Trim();
            string desc = (el.Attribute("content-desc")?.Value ?? string.Empty).Trim();
            string rid = (el.Attribute("resource-id")?.Value ?? string.Empty).Trim();
            string cls = (el.Attribute("class")?.Value ?? string.Empty).Trim();
            bool clickable = string.Equals(el.Attribute("clickable")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            bool scrollable = string.Equals(el.Attribute("scrollable")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            bool enabled = !string.Equals(el.Attribute("enabled")?.Value, "false", StringComparison.OrdinalIgnoreCase);
            bool focused = string.Equals(el.Attribute("focused")?.Value, "true", StringComparison.OrdinalIgnoreCase);

            // Keep meaningful nodes: interactive or carrying text/description/resource-id
            if (!clickable && !scrollable && string.IsNullOrEmpty(text) && string.IsNullOrEmpty(desc) && string.IsNullOrEmpty(rid))
                continue;

            int shortIdx = rid.LastIndexOf('/');
            string shortRid = shortIdx >= 0 ? rid[(shortIdx + 1)..] : rid;
            int dotIdx = cls.LastIndexOf('.');
            string shortClass = dotIdx >= 0 ? cls[(dotIdx + 1)..] : cls;

            idx++;
            result.Add(new AndroidUiNode(
                Id: $"e{idx}",
                ShortClass: string.IsNullOrEmpty(shortClass) ? "View" : shortClass,
                Text: text,
                ContentDesc: desc,
                ResourceId: shortRid,
                X1: x1,
                Y1: y1,
                X2: x2,
                Y2: y2,
                Clickable: clickable,
                Scrollable: scrollable,
                Enabled: enabled,
                Focused: focused));
        }

        return result;
    }

    private async Task<string> ClickElementAsync(JsonObject args)
    {
        string elementId = args["elementId"]?.GetValue<string>()?.Trim()
            ?? throw new ArgumentException("elementId is required.");
        AndroidUiNode node = ResolveNode(elementId);
        string button = args["button"]?.GetValue<string>()?.ToLowerInvariant() ?? "left";
        int clicks = Math.Clamp(GetInt(args, "clicks", 1), 1, 3);
        int holdMs = GetInt(args, "holdMs", button == "right" ? 600 : 0);

        if (holdMs >= 300)
        {
            await ExecInputAsync(["swipe", node.Cx.ToString(), node.Cy.ToString(), node.Cx.ToString(), node.Cy.ToString(), holdMs.ToString()]);
            return JsonSerializer.Serialize(new { ok = true, elementId, action = "long_press", x = node.Cx, y = node.Cy, holdMs });
        }

        for (int i = 0; i < clicks; i++)
        {
            await ExecInputAsync(["tap", node.Cx.ToString(), node.Cy.ToString()]);
            if (i + 1 < clicks) await Task.Delay(80);
        }
        return JsonSerializer.Serialize(new { ok = true, elementId, action = "tap", x = node.Cx, y = node.Cy, clicks });
    }

    private async Task<string> TypeIntoElementAsync(JsonObject args)
    {
        string elementId = args["elementId"]?.GetValue<string>()?.Trim()
            ?? throw new ArgumentException("elementId is required.");
        string text = args["text"]?.GetValue<string>()
            ?? throw new ArgumentException("text is required.");
        bool pressEnter = args["pressEnter"]?.GetValue<bool>() ?? false;

        AndroidUiNode node = ResolveNode(elementId);
        await ExecInputAsync(["tap", node.Cx.ToString(), node.Cy.ToString()]);
        await Task.Delay(120);
        string method = await InputTextInternalAsync(text);
        if (pressEnter)
        {
            await ExecInputAsync(["keyevent", "66"]);
        }
        return JsonSerializer.Serialize(new { ok = true, elementId, x = node.Cx, y = node.Cy, method, length = text.Length, pressEnter });
    }

    private async Task<string> MouseClickAsync(JsonObject args)
    {
        int x = GetInt(args, "x", -1);
        int y = GetInt(args, "y", -1);
        if (x < 0 || y < 0) throw new ArgumentException("x and y coordinates are required.");
        string button = args["button"]?.GetValue<string>()?.ToLowerInvariant() ?? "left";
        int clicks = Math.Clamp(GetInt(args, "clicks", 1), 1, 3);
        int holdMs = GetInt(args, "holdMs", button == "right" ? 600 : 0);

        if (holdMs >= 300)
        {
            await ExecInputAsync(["swipe", x.ToString(), y.ToString(), x.ToString(), y.ToString(), holdMs.ToString()]);
            return JsonSerializer.Serialize(new { ok = true, action = "long_press", x, y, holdMs });
        }

        for (int i = 0; i < clicks; i++)
        {
            await ExecInputAsync(["tap", x.ToString(), y.ToString()]);
            if (i + 1 < clicks) await Task.Delay(80);
        }
        return JsonSerializer.Serialize(new { ok = true, action = "tap", x, y, clicks });
    }

    private async Task<string> MouseDragAsync(JsonObject args)
    {
        int x1 = GetInt(args, "startX", GetInt(args, "x1", -1));
        int y1 = GetInt(args, "startY", GetInt(args, "y1", -1));
        int x2 = GetInt(args, "endX", GetInt(args, "x2", -1));
        int y2 = GetInt(args, "endY", GetInt(args, "y2", -1));
        if (x1 < 0 || y1 < 0 || x2 < 0 || y2 < 0)
            throw new ArgumentException("startX/startY/endX/endY are required.");
        int durationMs = Math.Clamp(GetInt(args, "durationMs", 300), 50, 5000);

        await ExecInputAsync(["swipe", x1.ToString(), y1.ToString(), x2.ToString(), y2.ToString(), durationMs.ToString()]);
        return JsonSerializer.Serialize(new { ok = true, startX = x1, startY = y1, endX = x2, endY = y2, durationMs });
    }

    private async Task<string> MouseScrollAsync(JsonObject args)
    {
        int deltaY = GetInt(args, "deltaY", -3);
        int cx = GetInt(args, "x", _screenW / 2);
        int cy = GetInt(args, "y", _screenH / 2);
        int distance = Math.Clamp(Math.Abs(deltaY) * 180, 200, Math.Max(300, _screenH / 2));

        // deltaY > 0 scrolls up (finger swipes down); deltaY < 0 scrolls down (finger swipes up)
        int y1 = deltaY > 0 ? Math.Max(100, cy - distance / 2) : Math.Min(_screenH - 100, cy + distance / 2);
        int y2 = deltaY > 0 ? Math.Min(_screenH - 100, cy + distance / 2) : Math.Max(100, cy - distance / 2);

        await ExecInputAsync(["swipe", cx.ToString(), y1.ToString(), cx.ToString(), y2.ToString(), "260"]);
        return JsonSerializer.Serialize(new { ok = true, x = cx, y1, y2, deltaY });
    }

    private async Task<string> TypeTextAsync(JsonObject args)
    {
        string text = args["text"]?.GetValue<string>() ?? throw new ArgumentException("text is required.");
        bool pressEnter = args["pressEnter"]?.GetValue<bool>() ?? false;
        string method = await InputTextInternalAsync(text);
        if (pressEnter) await ExecInputAsync(["keyevent", "66"]);
        return JsonSerializer.Serialize(new { ok = true, method, length = text.Length, pressEnter });
    }

    private async Task<string> InputTextInternalAsync(string text)
    {
        bool isAscii = text.All(c => c >= 0x20 && c <= 0x7E);
        if (isAscii)
        {
            // Android `input text` treats %s as space and requires escaping shell-special chars if via sh;
            // using ArgumentList avoids shell interpolation, only spaces need %s.
            string encoded = text.Replace(" ", "%s");
            await ExecInputAsync(["text", encoded]);
            return "input_text";
        }

        // Non-ASCII (CJK/emoji): try Android 12+ `cmd clipboard` or ADBKeyboard broadcast, then KEYCODE_PASTE (279)
        var clipRes = await _runner.RunAsync("cmd", ["clipboard", "set-text", text], timeoutMs: 4000);
        if (clipRes.ExitCode == 0)
        {
            await ExecInputAsync(["keyevent", "279"]);
            return "clipboard_paste";
        }

        var bcast = await _runner.RunAsync("am", ["broadcast", "-a", "ADB_INPUT_TEXT", "--es", "msg", text], timeoutMs: 4000);
        if (bcast.ExitCode == 0 && bcast.Stdout.Contains("result=0", StringComparison.OrdinalIgnoreCase))
        {
            return "adb_keyboard_broadcast";
        }

        throw new InvalidOperationException("Non-ASCII text input requires Android 12+ `cmd clipboard` or ADBKeyboard installed.");
    }

    private async Task<string> KeyPressAsync(JsonObject args)
    {
        string key = args["key"]?.GetValue<string>()?.Trim()
            ?? args["keys"]?.GetValue<string>()?.Trim()
            ?? throw new ArgumentException("key is required.");
        string keycode = MapAndroidKeyCode(key);
        await ExecInputAsync(["keyevent", keycode]);
        return JsonSerializer.Serialize(new { ok = true, key, keycode });
    }

    internal static string MapAndroidKeyCode(string key)
    {
        if (int.TryParse(key, out _)) return key;
        if (key.StartsWith("KEYCODE_", StringComparison.OrdinalIgnoreCase)) return key.ToUpperInvariant();
        return key.ToLowerInvariant() switch
        {
            "enter" or "return" => "66",
            "back" or "esc" or "escape" => "4",
            "home" => "3",
            "recents" or "overview" or "app_switch" => "187",
            "tab" => "61",
            "space" => "62",
            "backspace" => "67",
            "delete" or "del" => "112",
            "up" or "arrowup" => "19",
            "down" or "arrowdown" => "20",
            "left" or "arrowleft" => "21",
            "right" or "arrowright" => "22",
            "power" => "26",
            "volumeup" or "vol_up" => "24",
            "volumedown" or "vol_down" => "25",
            "menu" => "82",
            "search" => "84",
            "paste" or "ctrl+v" => "279",
            "copy" or "ctrl+c" => "278",
            "cut" or "ctrl+x" => "277",
            _ => throw new ArgumentException($"Unsupported Android key '{key}'. Pass a standard key name (Enter/Back/Home/Recents/...) or KEYCODE_*."),
        };
    }

    private async Task<JsonObject> TakeScreenshotAsync(JsonNode idNode, JsonObject args)
    {
        var res = await _runner.RunAsync("screencap", ["-p"], timeoutMs: 10000, captureBytes: true);
        if (res.ExitCode != 0 || res.RawStdout is null || res.RawStdout.Length < 8)
        {
            throw new InvalidOperationException($"screencap failed (exit={res.ExitCode}): {res.Stderr}");
        }
        string requestedFormat = (args["format"]?.GetValue<string>() ?? RuntimeSettings.Current.ScreenshotFormat)
            .Trim().ToLowerInvariant();
        int requestedMaxWidth = GetInt(args, "maxWidth", RuntimeSettings.Current.ScreenshotMaxWidth);
        int requestedQuality = Math.Clamp(GetInt(args, "quality", RuntimeSettings.Current.ScreenshotQuality), 30, 95);
        string b64 = Convert.ToBase64String(res.RawStdout);
        string note = requestedFormat == "jpeg" || requestedFormat == "jpg" || requestedMaxWidth > 0
            ? $"[Android screencap] {res.RawStdout.Length} bytes ({_screenW}x{_screenH}) format=png (requested={requestedFormat}, maxWidth={requestedMaxWidth}, quality={requestedQuality}; native JPEG/resize encoder not yet bundled on Android)"
            : $"[Android screencap] {res.RawStdout.Length} bytes ({_screenW}x{_screenH}) format=png";
        return Ok(idNode, new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "image",
                    ["data"] = b64,
                    ["mimeType"] = "image/png",
                },
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = note,
                },
            },
        });
    }

    private async Task<string> ListWindowsAsync()
    {
        string focus = await QueryCurrentFocusAsync();
        var recents = await _runner.RunAsync("dumpsys", ["activity", "recents"], timeoutMs: 6000);
        var apps = new List<string>();
        if (recents.ExitCode == 0)
        {
            foreach (string line in recents.Stdout.Split('\n'))
            {
                if (line.Contains("realActivity=", StringComparison.Ordinal))
                {
                    int idx = line.IndexOf("realActivity=", StringComparison.Ordinal);
                    string seg = line[(idx + "realActivity=".Length)..].Trim().TrimStart('{');
                    int sp = seg.IndexOfAny([' ', '}']);
                    string act = sp > 0 ? seg[..sp] : seg;
                    if (!string.IsNullOrWhiteSpace(act) && !apps.Contains(act, StringComparer.Ordinal))
                    {
                        apps.Add(act);
                        if (apps.Count >= 15) break;
                    }
                }
            }
        }
        return JsonSerializer.Serialize(new { platform = "android", focus, recentActivities = apps });
    }

    private async Task<string> FocusWindowAsync(JsonObject args)
    {
        string target = args["title"]?.GetValue<string>()?.Trim()
            ?? args["processName"]?.GetValue<string>()?.Trim()
            ?? args["package"]?.GetValue<string>()?.Trim()
            ?? throw new ArgumentException("package / title / processName is required.");

        if (target.Contains('/'))
        {
            var r = await _runner.RunAsync("am", ["start", "-n", target], timeoutMs: 8000);
            if (r.ExitCode != 0) throw new InvalidOperationException($"am start failed: {r.Stderr} {r.Stdout}".Trim());
            return JsonSerializer.Serialize(new { ok = true, launched = target, method = "am_start" });
        }

        // Prefer `cmd package resolve-activity --brief` + `am start -n` over `monkey`
        // (avoids ENOEXEC / shell-wrapper issues on Android 17 and launches faster).
        var resolveRes = await _runner.RunAsync("cmd", ["package", "resolve-activity", "--brief", target], timeoutMs: 5000);
        if (resolveRes.ExitCode == 0)
        {
            string? component = resolveRes.Stdout
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .LastOrDefault(l => l.Contains('/') && !l.StartsWith("priority=", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(component))
            {
                var startRes = await _runner.RunAsync("am", ["start", "-n", component], timeoutMs: 8000);
                if (startRes.ExitCode == 0)
                {
                    return JsonSerializer.Serialize(new { ok = true, launched = component, method = "resolve_am_start" });
                }
            }
        }

        // Fallback: invoke monkey through /system/bin/sh because /system/bin/monkey is a shell script
        var rMonkey = await _runner.RunAsync("/system/bin/sh", ["/system/bin/monkey", "-p", target, "-c", "android.intent.category.LAUNCHER", "1"], timeoutMs: 8000);
        if (rMonkey.ExitCode != 0) throw new InvalidOperationException($"App launch failed: {rMonkey.Stderr} {rMonkey.Stdout}".Trim());
        return JsonSerializer.Serialize(new { ok = true, launched = target, method = "monkey_launcher" });
    }

    private async Task<string> RunStepsAsync(JsonObject args)
    {
        if (args["steps"] is not JsonArray steps || steps.Count == 0)
            throw new ArgumentException("steps array is required.");
        if (steps.Count > 25)
            throw new ArgumentException("At most 25 steps per run_steps call.");

        var results = new JsonArray();
        for (int i = 0; i < steps.Count; i++)
        {
            if (steps[i] is not JsonObject step) continue;
            string action = step["action"]?.GetValue<string>()?.Trim()
                ?? step["tool"]?.GetValue<string>()?.Trim()
                ?? throw new ArgumentException($"Step {i} missing action/tool.");
            JsonObject stepArgs = step["args"] as JsonObject ?? step;

            string output = action switch
            {
                "sleep" or "wait" => await SleepStepAsync(stepArgs),
                "get_screen_snapshot" => await GetScreenSnapshotAsync(stepArgs),
                "click_element" => await ClickElementAsync(stepArgs),
                "type_into_element" => await TypeIntoElementAsync(stepArgs),
                "mouse_click" => await MouseClickAsync(stepArgs),
                "mouse_drag" => await MouseDragAsync(stepArgs),
                "mouse_scroll" => await MouseScrollAsync(stepArgs),
                "type_text" => await TypeTextAsync(stepArgs),
                "key_press" => await KeyPressAsync(stepArgs),
                "focus_window" => await FocusWindowAsync(stepArgs),
                _ => throw new ArgumentException($"Unsupported step action: {action}"),
            };
            results.Add(new JsonObject { ["step"] = i, ["action"] = action, ["ok"] = true, ["output"] = Trunc(output, 400) });
        }
        return results.ToJsonString();
    }

    private static async Task<string> SleepStepAsync(JsonObject args)
    {
        int ms = Math.Clamp(GetInt(args, "ms", GetInt(args, "durationMs", 300)), 10, 10000);
        await Task.Delay(ms);
        return $"{{\"sleptMs\":{ms}}}";
    }

    private async Task<string> QueryCurrentFocusAsync()
    {
        var res = await _runner.RunAsync("dumpsys", ["window", "windows"], timeoutMs: 5000);
        if (res.ExitCode == 0)
        {
            var m = FocusAppRegex.Match(res.Stdout);
            if (m.Success) return m.Groups[1].Value;
        }
        // Android 15+/17 often omits mCurrentFocus from `dumpsys window windows`
        var fallback = await _runner.RunAsync("dumpsys", ["window"], timeoutMs: 5000);
        if (fallback.ExitCode == 0)
        {
            var m = FocusAppRegex.Match(fallback.Stdout);
            if (m.Success) return m.Groups[1].Value;
        }
        return string.Empty;
    }

    private async Task ExecInputAsync(IReadOnlyList<string> args)
    {
        var res = await _runner.RunAsync("input", args, timeoutMs: 8000);
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"input {string.Join(' ', args)} failed (exit={res.ExitCode}): {res.Stderr}");
    }

    private AndroidUiNode ResolveNode(string elementId)
    {
        lock (_snapGate)
        {
            if (_lastNodes.TryGetValue(elementId, out var node)) return node;
        }
        throw new InvalidOperationException($"Unknown elementId '{elementId}'. Call get_screen_snapshot first.");
    }

    private static int GetInt(JsonObject obj, string key, int fallback)
    {
        if (!obj.TryGetPropertyValue(key, out JsonNode? node) || node is null) return fallback;
        try { return node.GetValue<int>(); }
        catch { return int.TryParse(node.ToString(), out int v) ? v : fallback; }
    }

    private static string BuildFlags(AndroidUiNode n)
    {
        var parts = new List<string>(4);
        if (n.Clickable) parts.Add("click");
        if (n.Scrollable) parts.Add("scroll");
        if (n.Focused) parts.Add("focused");
        if (!n.Enabled) parts.Add("disabled");
        return parts.Count == 0 ? string.Empty : " {" + string.Join(",", parts) + "}";
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    private static JsonArray BuildToolDefinitions() =>
    [
        ToolDef("get_screen_snapshot", "Android UIAutomator accessibility tree snapshot (short element IDs e1..eN, 0 image tokens).",
            new JsonObject { ["maxElements"] = new JsonObject { ["type"] = "integer" } }),
        ToolDef("click_element", "Tap or long-press an elementId from the latest get_screen_snapshot.",
            new JsonObject
            {
                ["elementId"] = new JsonObject { ["type"] = "string" },
                ["clicks"] = new JsonObject { ["type"] = "integer" },
                ["holdMs"] = new JsonObject { ["type"] = "integer" },
            }, "elementId"),
        ToolDef("type_into_element", "Tap an elementId and input text (ASCII via input text; Unicode via clipboard paste).",
            new JsonObject
            {
                ["elementId"] = new JsonObject { ["type"] = "string" },
                ["text"] = new JsonObject { ["type"] = "string" },
                ["pressEnter"] = new JsonObject { ["type"] = "boolean" },
            }, "elementId", "text"),
        ToolDef("mouse_click", "Tap or long-press Android screen coordinates (x, y).",
            new JsonObject
            {
                ["x"] = new JsonObject { ["type"] = "integer" },
                ["y"] = new JsonObject { ["type"] = "integer" },
                ["clicks"] = new JsonObject { ["type"] = "integer" },
                ["holdMs"] = new JsonObject { ["type"] = "integer" },
            }, "x", "y"),
        ToolDef("mouse_drag", "Swipe from (startX, startY) to (endX, endY).",
            new JsonObject
            {
                ["startX"] = new JsonObject { ["type"] = "integer" },
                ["startY"] = new JsonObject { ["type"] = "integer" },
                ["endX"] = new JsonObject { ["type"] = "integer" },
                ["endY"] = new JsonObject { ["type"] = "integer" },
                ["durationMs"] = new JsonObject { ["type"] = "integer" },
            }, "startX", "startY", "endX", "endY"),
        ToolDef("mouse_scroll", "Scroll vertically via swipe (deltaY > 0 scrolls up, deltaY < 0 scrolls down).",
            new JsonObject
            {
                ["deltaY"] = new JsonObject { ["type"] = "integer" },
                ["x"] = new JsonObject { ["type"] = "integer" },
                ["y"] = new JsonObject { ["type"] = "integer" },
            }),
        ToolDef("type_text", "Input text into the currently focused Android field.",
            new JsonObject
            {
                ["text"] = new JsonObject { ["type"] = "string" },
                ["pressEnter"] = new JsonObject { ["type"] = "boolean" },
            }, "text"),
        ToolDef("key_press", "Send an Android keyevent (Enter, Back, Home, Recents, VolumeUp, Power, or KEYCODE_*).",
            new JsonObject { ["key"] = new JsonObject { ["type"] = "string" } }, "key"),
        ToolDef("take_screenshot", "Capture Android screen image (honors format/maxWidth/quality settings; falls back to PNG if no JPEG/resize encoder is available).",
            new JsonObject
            {
                ["format"] = new JsonObject { ["type"] = "string" },
                ["maxWidth"] = new JsonObject { ["type"] = "integer" },
                ["quality"] = new JsonObject { ["type"] = "integer" },
            }),
        ToolDef("list_windows", "List current focused Android activity and recent app tasks.", new JsonObject()),
        ToolDef("focus_window", "Launch or focus an Android app by package name or component (pkg/.Activity).",
            new JsonObject { ["package"] = new JsonObject { ["type"] = "string" } }),
        ToolDef("run_steps", "Execute 1-25 sequential Android GUI steps in a single round-trip.",
            new JsonObject { ["steps"] = new JsonObject { ["type"] = "array" } }, "steps"),
    ];

    private static JsonObject ToolDef(string name, string description, JsonObject properties, params string[] required)
    {
        var req = new JsonArray();
        foreach (string r in required) req.Add(r);
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = req,
            },
        };
    }

    private static JsonObject Ok(JsonNode idNode, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["result"] = result,
    };

    private static JsonObject OkText(JsonNode idNode, string text) => Ok(idNode, new JsonObject
    {
        ["content"] = new JsonArray
        {
            new JsonObject { ["type"] = "text", ["text"] = text },
        },
    });

    private static JsonObject Error(JsonNode idNode, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    internal sealed record AndroidUiNode(
        string Id,
        string ShortClass,
        string Text,
        string ContentDesc,
        string ResourceId,
        int X1,
        int Y1,
        int X2,
        int Y2,
        bool Clickable,
        bool Scrollable,
        bool Enabled,
        bool Focused)
    {
        public int Cx => (X1 + X2) / 2;
        public int Cy => (Y1 + Y2) / 2;
    }
}
