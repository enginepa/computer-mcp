// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

namespace ComputerMcp.Gui;

/// <summary>
/// Serializes all mutating input operations and tracks held keyboard/mouse buttons so that
/// interrupted sequences can always be released deterministically.
/// </summary>
public static class InputGuard
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object StateLock = new();
    private static readonly HashSet<ushort> HeldKeys = new();
    private static readonly HashSet<ushort> ExtendedKeys = new();
    private static readonly HashSet<string> HeldMouseButtons = new(StringComparer.OrdinalIgnoreCase);

    [ThreadStatic]
    private static int _syncDepth;
    [ThreadStatic]
    private static int _syncOwnerThreadId;

    // Injectable low-level senders keep unit tests from injecting input into the real desktop.
    internal static Action<ushort, bool> KeyUpSender { get; set; } = NativeInput.SendKeyUp;
    internal static Action<string> MouseUpSender { get; set; } = NativeInput.SendMouseUp;

    public static bool HasHeldInputs
    {
        get
        {
            lock (StateLock)
            {
                return HeldKeys.Count > 0 || HeldMouseButtons.Count > 0;
            }
        }
    }

    private static bool IsSyncReentrant =>
        _syncDepth > 0 && _syncOwnerThreadId == Environment.CurrentManagedThreadId;

    public static void RunSerialized(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsSyncReentrant)
        {
            _syncDepth++;
            try
            {
                action();
            }
            finally
            {
                _syncDepth--;
            }

            return;
        }

        Gate.Wait(cancellationToken);
        _syncOwnerThreadId = Environment.CurrentManagedThreadId;
        _syncDepth = 1;
        try
        {
            action();
        }
        finally
        {
            _syncDepth = 0;
            _syncOwnerThreadId = 0;
            Gate.Release();
        }
    }

    public static T RunSerialized<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (IsSyncReentrant)
        {
            _syncDepth++;
            try
            {
                return action();
            }
            finally
            {
                _syncDepth--;
            }
        }

        Gate.Wait(cancellationToken);
        _syncOwnerThreadId = Environment.CurrentManagedThreadId;
        _syncDepth = 1;
        try
        {
            return action();
        }
        finally
        {
            _syncDepth = 0;
            _syncOwnerThreadId = 0;
            Gate.Release();
        }
    }

    public static async Task RunSerializedAsync(Func<Task> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<T> RunSerializedAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static void TrackKeyDown(ushort vk, bool extended = false)
    {
        lock (StateLock)
        {
            HeldKeys.Add(vk);
            if (extended)
            {
                ExtendedKeys.Add(vk);
            }
            else
            {
                ExtendedKeys.Remove(vk);
            }
        }
    }

    public static void TrackKeyDown(string key)
    {
        var (vk, extended) = NativeInput.MapKey(key);
        TrackKeyDown(vk, extended);
    }

    public static void TrackKeyUp(ushort vk)
    {
        lock (StateLock)
        {
            HeldKeys.Remove(vk);
            ExtendedKeys.Remove(vk);
        }
    }

    public static void TrackKeyUp(string key)
    {
        TrackKeyUp(NativeInput.MapKey(key).vk);
    }

    public static void TrackMouseDown(string button)
    {
        string normalized = NormalizeMouseButton(button);
        lock (StateLock)
        {
            HeldMouseButtons.Add(normalized);
        }
    }

    public static void TrackMouseUp(string button)
    {
        string normalized = NormalizeMouseButton(button);
        lock (StateLock)
        {
            HeldMouseButtons.Remove(normalized);
        }
    }

    /// <summary>
    /// Sends KEYUP / mouse-up events for every still-held button and clears the tracked state.
    /// Safe to call repeatedly and from ProcessExit / stdin EOF cleanup handlers.
    /// </summary>
    public static void ReleaseAllHeldInputs()
    {
        (ushort vk, bool extended)[] keys;
        string[] buttons;

        lock (StateLock)
        {
            keys = HeldKeys
                .Select(vk => (vk, ExtendedKeys.Contains(vk)))
                .ToArray();
            buttons = HeldMouseButtons.ToArray();
            HeldKeys.Clear();
            ExtendedKeys.Clear();
            HeldMouseButtons.Clear();
        }

        foreach (var (vk, extended) in keys)
        {
            try
            {
                KeyUpSender(vk, extended);
            }
            catch
            {
                // Release must never mask the original exception or abort remaining releases.
            }
        }

        foreach (string button in buttons)
        {
            try
            {
                MouseUpSender(button);
            }
            catch
            {
                // Release must never mask the original exception or abort remaining releases.
            }
        }
    }

    private static string NormalizeMouseButton(string button) =>
        (button ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "right" => "right",
            "middle" => "middle",
            _ => "left",
        };
}
