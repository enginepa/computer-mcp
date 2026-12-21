// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Runtime.InteropServices;

namespace ComputerMcp.Gui;

/// <summary>
/// Hookless double-Esc emergency stop state machine (down -> up -> down within <= 800ms).
/// Polls GetAsyncKeyState(VK_ESCAPE) at 25ms intervals only during active run_steps / wait_for_ui
/// execution, avoiding global WH_KEYBOARD_LL hooks that degrade input latency or trigger game anti-cheat.
/// </summary>
public sealed class DoubleEscDetector
{
    public const int DefaultWindowMs = 800;

    private readonly int _windowMs;
    private bool _wasDown;
    private long _firstPressTickMs = -1;
    private bool _sawReleaseAfterFirstPress;

    public DoubleEscDetector(int windowMs = DefaultWindowMs)
    {
        _windowMs = Math.Clamp(windowMs, 150, 3000);
    }

    public bool Update(bool isEscDown, long nowMs)
    {
        if (isEscDown && !_wasDown)
        {
            // Rising edge (key down)
            if (_firstPressTickMs >= 0 && _sawReleaseAfterFirstPress && (nowMs - _firstPressTickMs) <= _windowMs)
            {
                Reset();
                return true;
            }

            _firstPressTickMs = nowMs;
            _sawReleaseAfterFirstPress = false;
        }
        else if (!isEscDown && _wasDown)
        {
            // Falling edge (key up)
            if (_firstPressTickMs >= 0)
            {
                if ((nowMs - _firstPressTickMs) <= _windowMs)
                {
                    _sawReleaseAfterFirstPress = true;
                }
                else
                {
                    Reset();
                }
            }
        }
        else if (_firstPressTickMs >= 0 && (nowMs - _firstPressTickMs) > _windowMs)
        {
            Reset();
        }

        _wasDown = isEscDown;
        return false;
    }

    public void Reset()
    {
        _firstPressTickMs = -1;
        _sawReleaseAfterFirstPress = false;
    }
}

public sealed class EmergencyStopScope : IDisposable
{
    private const int VkEscape = 0x1B;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    internal static Func<bool> EscKeyDownProvider { get; set; } = () => (GetAsyncKeyState(VkEscape) & 0x8000) != 0;

    private readonly CancellationTokenSource _cts;
    private readonly CancellationTokenSource _monitorStopCts = new();
    private readonly Task _pollTask;
    private int _triggered;

    public EmergencyStopScope(CancellationToken externalToken = default, int windowMs = DoubleEscDetector.DefaultWindowMs)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var detector = new DoubleEscDetector(windowMs);
        // Seed initial state so an already-held Esc before start doesn't count as a fresh press
        detector.Update(SafeIsEscDown(), Environment.TickCount64);

        _pollTask = Task.Run(async () =>
        {
            try
            {
                while (!_monitorStopCts.IsCancellationRequested && !_cts.IsCancellationRequested)
                {
                    if (detector.Update(SafeIsEscDown(), Environment.TickCount64))
                    {
                        Interlocked.Exchange(ref _triggered, 1);
                        try { InputGuard.ReleaseAllHeldInputs(); } catch { }
                        try { _cts.Cancel(); } catch { }
                        break;
                    }
                    await Task.Delay(25, _monitorStopCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal scope disposal
            }
            catch
            {
                // Keep caller resilient
            }
        });
    }

    public CancellationToken Token => _cts.Token;
    public bool WasTriggered => Volatile.Read(ref _triggered) == 1;

    public void ThrowIfAborted()
    {
        if (WasTriggered)
        {
            throw new SnapshotException(
                SnapshotErrorCodes.UserAborted,
                $"{SnapshotErrorCodes.UserAborted}: 检测到用户双击 Esc 急停，已立即中止后续操作并释放全部按住的键鼠输入。");
        }
        _cts.Token.ThrowIfCancellationRequested();
    }

    private static bool SafeIsEscDown()
    {
        try { return EscKeyDownProvider(); }
        catch { return false; }
    }

    public void Dispose()
    {
        try { _monitorStopCts.Cancel(); } catch { }
        try { _pollTask.Wait(150); } catch { }
        _monitorStopCts.Dispose();
        _cts.Dispose();
    }
}
