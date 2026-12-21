// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ComputerMcp.Core;

namespace ComputerMcp.Gui;

/// <summary>
/// Native WinForms NotifyIcon tray host for --gateway mode only.
/// Strictly never instantiated in --stdio or --probe modes.
/// </summary>
public sealed class TrayIconHost : ApplicationContext
{
    public enum TrayState
    {
        Idle,
        Active,
        Paused,
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly string _uiUrl;
    private readonly string _logDir;
    private readonly int _port;
    private readonly RuntimeSettings _settings;
    private readonly Func<int> _getActiveCalls;
    private readonly Func<(long Calls, long SavedTokens)> _getTokenSummary;
    private readonly Action _onExitRequested;

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _edgeGlowItem;
    private readonly ToolStripMenuItem _coachOverlayItem;
    private readonly ToolStripMenuItem _highRiskItem;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly SynchronizationContext? _uiSyncContext;
    private readonly bool _isElevated;

    private IntPtr _currentIconHandle;
    private TrayState _currentState;
    private bool _disposed;

    public TrayIconHost(
        string uiUrl,
        int port,
        string logDir,
        RuntimeSettings settings,
        Func<int> getActiveCalls,
        Func<(long Calls, long SavedTokens)> getTokenSummary,
        Action onExitRequested)
    {
        _uiUrl = uiUrl;
        _port = port;
        _logDir = logDir;
        _settings = settings;
        _getActiveCalls = getActiveCalls;
        _getTokenSummary = getTokenSummary;
        _onExitRequested = onExitRequested;
        _uiSyncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _isElevated = WindowTools.IsCurrentProcessElevated() == true;

        _menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem { Enabled = false };
        _pauseItem = new ToolStripMenuItem("暂停执行", null, (_, _) => TogglePause());
        _edgeGlowItem = new ToolStripMenuItem("呼吸灯 (EdgeGlow)", null, (_, _) => ToggleEdgeGlow()) { CheckOnClick = false };
        _coachOverlayItem = new ToolStripMenuItem("引导浮层 (CoachOverlay)", null, (_, _) => ToggleCoachOverlay()) { CheckOnClick = false };
        _highRiskItem = new ToolStripMenuItem("高危确认门禁", null, (_, _) => ToggleHighRisk()) { CheckOnClick = false };

        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_edgeGlowItem);
        _menu.Items.Add(_coachOverlayItem);
        _menu.Items.Add(_highRiskItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add($"打开设置页 ({_uiUrl})", null, (_, _) => OpenUrl(_uiUrl));
        _menu.Items.Add("打开日志目录", null, (_, _) => OpenDirectory(_logDir));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("退出", null, (_, _) => RequestExitWithCallback());

        _menu.Opening += (_, _) => RefreshUi();

        _notifyIcon = new NotifyIcon
        {
            Text = $"ComputerMcp :{port}",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenUrl(_uiUrl);

        _currentState = ResolveState();
        ApplyIcon(_currentState);
        RefreshUi();

        _pollTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _pollTimer.Tick += (_, _) =>
        {
            TrayState next = ResolveState();
            if (next != _currentState)
            {
                _currentState = next;
                ApplyIcon(next);
            }
        };
        _pollTimer.Start();
    }

    public void ShowNotification(string title, string text, bool isError = false)
    {
        if (_disposed) return;
        string safeTitle = string.IsNullOrWhiteSpace(title) ? "ComputerMcp" : title.Trim();
        if (safeTitle.Length > 63) safeTitle = safeTitle[..60] + "...";
        string safeText = string.IsNullOrWhiteSpace(text) ? safeTitle : text.Trim();
        if (safeText.Length > 250) safeText = safeText[..247] + "...";

        void Show()
        {
            if (_disposed) return;
            try
            {
                _notifyIcon.ShowBalloonTip(
                    timeout: 4000,
                    tipTitle: safeTitle,
                    tipText: safeText,
                    tipIcon: isError ? ToolTipIcon.Error : ToolTipIcon.Info);
            }
            catch
            {
                // Never crash tray loop on balloon notification failure
            }
        }

        try
        {
            if (_uiSyncContext is not null)
            {
                _uiSyncContext.Post(_ => Show(), null);
            }
            else
            {
                Show();
            }
        }
        catch
        {
            // Ignore shutdown races
        }
    }

    public bool ShowBalloonTip(string title, string text, ToolTipIcon icon = ToolTipIcon.Info, int timeoutMs = 4000)
    {
        if (_disposed) return false;

        string safeTitle = string.IsNullOrWhiteSpace(title) ? "ComputerMcp" : title.Trim();
        if (safeTitle.Length > 63) safeTitle = safeTitle[..60] + "...";
        string safeText = (text ?? string.Empty).Trim();
        if (safeText.Length == 0) return false;
        if (safeText.Length > 255) safeText = safeText[..252] + "...";

        void Show()
        {
            if (_disposed) return;
            try
            {
                _notifyIcon.ShowBalloonTip(Math.Max(1000, timeoutMs), safeTitle, safeText, icon);
            }
            catch
            {
                // Ignore balloon notification failures on constrained desktop shells
            }
        }

        try
        {
            if (_uiSyncContext is not null)
            {
                _uiSyncContext.Post(_ => Show(), null);
            }
            else
            {
                Show();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void RequestExit()
    {
        if (_disposed) return;
        try
        {
            if (_uiSyncContext is not null)
            {
                _uiSyncContext.Post(_ => ExitThread(), null);
            }
            else
            {
                ExitThread();
            }
        }
        catch
        {
            // Ignore shutdown races
        }
    }

    private void RequestExitWithCallback()
    {
        try { _onExitRequested(); } catch { }
        ExitThread();
    }

    private TrayState ResolveState()
    {
        if (_settings.Paused) return TrayState.Paused;
        if (_getActiveCalls() > 0) return TrayState.Active;
        return TrayState.Idle;
    }

    private void RefreshUi()
    {
        try
        {
            var snap = _settings.GetSnapshot();
            var (calls, saved) = _getTokenSummary();
            string ilText = _isElevated ? "High-IL" : "Medium-IL";
            string stateText = snap.Paused ? "已暂停" : (_getActiveCalls() > 0 ? "执行中" : "空闲");
            _statusItem.Text = $":{_port} | {ilText} | {stateText} | 调用 {calls} | 省流 {saved} tok";
            _pauseItem.Text = snap.Paused ? "恢复执行" : "一键暂停/急停";
            _edgeGlowItem.Checked = snap.EdgeGlowEnabled;
            _coachOverlayItem.Checked = snap.CoachOverlayEnabled;
            _highRiskItem.Checked = snap.HighRiskConfirmEnabled;

            string tip = $"ComputerMcp :{_port} ({ilText}) - {stateText}";
            _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
        catch
        {
            // Never crash tray loop on telemetry read
        }
    }

    private void ApplyIcon(TrayState state)
    {
        Color fill = state switch
        {
            TrayState.Active => Color.FromArgb(56, 189, 248),
            TrayState.Paused => Color.FromArgb(245, 158, 11),
            _ => Color.FromArgb(63, 185, 80),
        };

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(22, 27, 34));
            using var border = new Pen(fill, 3f);
            using var dot = new SolidBrush(fill);
            g.FillEllipse(bg, 2, 2, 28, 28);
            g.DrawEllipse(border, 3, 3, 26, 26);
            g.FillEllipse(dot, 10, 10, 12, 12);
        }

        IntPtr newHicon = bmp.GetHicon();
        IntPtr oldHicon = _currentIconHandle;
        Icon? oldIcon = _notifyIcon.Icon;

        _currentIconHandle = newHicon;
        _notifyIcon.Icon = Icon.FromHandle(newHicon);

        oldIcon?.Dispose();
        if (oldHicon != IntPtr.Zero) DestroyIcon(oldHicon);
    }

    private void TogglePause()
    {
        _settings.ApplyPatch(new RuntimeSettingsPatch { Paused = !_settings.Paused });
        TrayState next = ResolveState();
        _currentState = next;
        ApplyIcon(next);
        RefreshUi();
    }

    private void ToggleEdgeGlow()
    {
        _settings.ApplyPatch(new RuntimeSettingsPatch { EdgeGlowEnabled = !_settings.EdgeGlowEnabled });
        RefreshUi();
    }

    private void ToggleCoachOverlay()
    {
        _settings.ApplyPatch(new RuntimeSettingsPatch { CoachOverlayEnabled = !_settings.CoachOverlayEnabled });
        RefreshUi();
    }

    private void ToggleHighRisk()
    {
        _settings.ApplyPatch(new RuntimeSettingsPatch { HighRiskConfirmEnabled = !_settings.HighRiskConfirmEnabled });
        RefreshUi();
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private static void OpenDirectory(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed) return;
        _disposed = true;
        if (disposing)
        {
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _notifyIcon.Visible = false;
            Icon? oldIcon = _notifyIcon.Icon;
            _notifyIcon.Icon = null;
            oldIcon?.Dispose();
            if (_currentIconHandle != IntPtr.Zero)
            {
                DestroyIcon(_currentIconHandle);
                _currentIconHandle = IntPtr.Zero;
            }
            _menu.Dispose();
            _notifyIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
