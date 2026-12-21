// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace ComputerMcp.Gui;

public static class WindowTools
{
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private const int ASFW_ANY = -1;

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        out uint tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TOKEN_ELEVATION = 20;

    internal sealed record WindowElevationInfo(string ProcessName, bool? IsElevated);

    public static long GetForegroundWindowHandle() => GetForegroundWindow().ToInt64();

    public static string GetWindowClassName(long hwnd)
    {
        if (hwnd == 0) return string.Empty;
        var sb = new StringBuilder(256);
        int len = GetClassName(new IntPtr(hwnd), sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    internal static WindowElevationInfo GetWindowElevationInfo(long hwnd)
    {
        IntPtr ptr = new(hwnd);
        GetWindowThreadProcessId(ptr, out uint pid);

        string processName = string.Empty;
        if (pid != 0)
        {
            try { processName = Process.GetProcessById((int)pid).ProcessName; } catch { }
        }

        bool? elevated = pid != 0 ? TryIsProcessElevated(pid) : null;
        return new WindowElevationInfo(processName, elevated);
    }

    internal static bool? IsCurrentProcessElevated() => TryIsProcessElevated((uint)Environment.ProcessId);

    private static bool? TryIsProcessElevated(uint pid)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero) return null;

        try
        {
            if (!OpenProcessToken(process, TOKEN_QUERY, out IntPtr token)) return null;
            try
            {
                if (!GetTokenInformation(token, TOKEN_ELEVATION, out uint isElevated, sizeof(uint), out _))
                {
                    return null;
                }

                return isElevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public sealed record WindowItem(
        long Hwnd,
        string Title,
        string ProcessName,
        int Pid,
        int X,
        int Y,
        int Width,
        int Height,
        bool IsMinimized,
        bool IsForeground);

    internal static bool ShouldIncludeWindow(
        WindowItem item,
        bool includeEmptyTitle = false,
        bool includeMinimized = false,
        string? titleContains = null)
    {
        if (!includeEmptyTitle && string.IsNullOrWhiteSpace(item.Title))
        {
            return false;
        }

        if (!includeMinimized)
        {
            if (item.IsMinimized) return false;
            // Filter classic Windows minimized remnant ghost rectangles (offscreen sentinel or tiny caption bar)
            if (item.X <= -30000 || item.Y <= -30000) return false;
            if (item.Width <= 160 && item.Height <= 36) return false;
        }

        if (!string.IsNullOrWhiteSpace(titleContains))
        {
            string needle = titleContains.Trim();
            bool titleMatch = item.Title.Contains(needle, StringComparison.OrdinalIgnoreCase);
            bool procMatch = item.ProcessName.Contains(needle, StringComparison.OrdinalIgnoreCase);
            if (!titleMatch && !procMatch) return false;
        }

        return true;
    }

    public static List<WindowItem> ListWindows(
        bool includeEmptyTitle = false,
        bool includeMinimized = false,
        string? titleContains = null)
    {
        var list = new List<WindowItem>();
        IntPtr fg = GetForegroundWindow();

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;

            int exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;

            bool isMinimized = IsIconic(hWnd);
            if (isMinimized && !includeMinimized) return true;

            int len = GetWindowTextLength(hWnd);
            if (len == 0 && !includeEmptyTitle) return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            string title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title) && !includeEmptyTitle) return true;

            if (!GetWindowRect(hWnd, out var r)) return true;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            string procName = string.Empty;
            try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }

            var item = new WindowItem(
                hWnd.ToInt64(),
                title,
                procName,
                (int)pid,
                r.Left,
                r.Top,
                w,
                h,
                isMinimized,
                hWnd == fg);

            if (ShouldIncludeWindow(item, includeEmptyTitle, includeMinimized, titleContains))
            {
                list.Add(item);
            }
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public static object FocusWindow(long? hwnd = null, string? titleContains = null)
    {
        WindowItem? target = null;
        var windows = ListWindows(includeMinimized: true);

        if (hwnd.HasValue)
        {
            target = windows.FirstOrDefault(w => w.Hwnd == hwnd.Value);
        }
        else if (!string.IsNullOrWhiteSpace(titleContains))
        {
            target = windows.FirstOrDefault(w =>
                w.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase) ||
                w.ProcessName.Contains(titleContains, StringComparison.OrdinalIgnoreCase));
        }

        if (target is null)
        {
            throw new InvalidOperationException("未找到匹配的可见窗口");
        }

        IntPtr ptr = new IntPtr(target.Hwnd);
        if (IsIconic(ptr))
        {
            ShowWindow(ptr, SW_RESTORE);
            Thread.Sleep(80);
        }

        IntPtr fgHwnd = GetForegroundWindow();
        uint fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;
        uint targetThread = GetWindowThreadProcessId(ptr, out _);
        uint currentThread = GetCurrentThreadId();
        bool attachedFg = false;
        bool attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != currentThread)
            {
                attachedFg = AttachThreadInput(currentThread, fgThread, true);
            }
            if (targetThread != 0 && targetThread != currentThread && targetThread != fgThread)
            {
                attachedTarget = AttachThreadInput(currentThread, targetThread, true);
            }

            AllowSetForegroundWindow(ASFW_ANY);
            BringWindowToTop(ptr);
            ShowWindow(ptr, IsIconic(ptr) ? SW_RESTORE : SW_SHOW);
            SetForegroundWindow(ptr);

            if (GetForegroundWindow() != ptr)
            {
                SwitchToThisWindow(ptr, true);
                Thread.Sleep(50);
                ShowWindow(ptr, SW_RESTORE);
                BringWindowToTop(ptr);
                SetForegroundWindow(ptr);
            }

            bool ok = GetForegroundWindow() == ptr;
            return new { focused = ok, hwnd = target.Hwnd, title = target.Title, processName = target.ProcessName };
        }
        finally
        {
            if (attachedTarget)
            {
                AttachThreadInput(currentThread, targetThread, false);
            }
            if (attachedFg)
            {
                AttachThreadInput(currentThread, fgThread, false);
            }
        }
    }

    public static object GetUiElements(long? hwnd = null, string? titleContains = null, int maxDepth = 4, int maxNodes = 120)
    {
        IntPtr ptr = IntPtr.Zero;
        if (hwnd.HasValue)
        {
            ptr = new IntPtr(hwnd.Value);
        }
        else if (!string.IsNullOrWhiteSpace(titleContains))
        {
            var match = ListWindows(includeMinimized: true).FirstOrDefault(w =>
                w.Title.Contains(titleContains, StringComparison.OrdinalIgnoreCase) ||
                w.ProcessName.Contains(titleContains, StringComparison.OrdinalIgnoreCase));
            if (match is not null) ptr = new IntPtr(match.Hwnd);
        }
        else
        {
            ptr = GetForegroundWindow();
        }

        if (ptr == IntPtr.Zero)
        {
            throw new InvalidOperationException("未找到目标窗口");
        }

        var root = AutomationElement.FromHandle(ptr);
        if (root is null)
        {
            throw new InvalidOperationException("无法为该窗口创建 UIAutomation 元素");
        }

        var results = new List<object>();
        int depthLimit = Math.Clamp(maxDepth, 1, 8);
        int nodeLimit = Math.Clamp(maxNodes, 10, 400);

        void Walk(AutomationElement el, int depth)
        {
            if (results.Count >= nodeLimit || depth > depthLimit) return;

            try
            {
                var cur = el.Current;
                var rect = cur.BoundingRectangle;
                bool hasRect = !rect.IsEmpty && rect.Width > 1 && rect.Height > 1 && !double.IsInfinity(rect.X);

                if (!cur.IsOffscreen && hasRect && (!string.IsNullOrWhiteSpace(cur.Name) || cur.IsKeyboardFocusable))
                {
                    int x = (int)Math.Round(rect.X);
                    int y = (int)Math.Round(rect.Y);
                    int w = (int)Math.Round(rect.Width);
                    int h = (int)Math.Round(rect.Height);
                    results.Add(new
                    {
                        depth,
                        name = cur.Name ?? string.Empty,
                        controlType = cur.ControlType.ProgrammaticName.Replace("ControlType.", ""),
                        automationId = cur.AutomationId ?? string.Empty,
                        enabled = cur.IsEnabled,
                        x,
                        y,
                        width = w,
                        height = h,
                        centerX = x + w / 2,
                        centerY = y + h / 2,
                    });
                }

                if (depth < depthLimit && results.Count < nodeLimit)
                {
                    var child = TreeWalker.ControlViewWalker.GetFirstChild(el);
                    while (child is not null && results.Count < nodeLimit)
                    {
                        Walk(child, depth + 1);
                        child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                    }
                }
            }
            catch
            {
                // 忽略遍历期间销毁的短暂控件
            }
        }

        Walk(root, 0);
        return new
        {
            hwnd = ptr.ToInt64(),
            windowTitle = root.Current.Name ?? string.Empty,
            count = results.Count,
            elements = results,
        };
    }
}
