// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa & ComputerMcp contributors

using System.Runtime.InteropServices;

namespace ComputerMcp.Core;

/// <summary>
/// Resolves native SQLite on Android Bionic (linux-bionic-arm64), where NuGet's
/// default glibc-linked libe_sqlite3.so fails dlopen. Falls back to Android's
/// system /system/lib64/libsqlite.so which exports compatible sqlite3_* C symbols.
/// </summary>
internal static class BionicSqliteResolver
{
    private static int _initialized;

    public static bool IsAndroidBionicHost() =>
        OperatingSystem.IsLinux()
        && (File.Exists("/system/bin/getprop") || File.Exists("/system/lib64/libsqlite.so"));

    public static void EnsureInitialized()
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0) return;
        if (!IsAndroidBionicHost()) return;

        try
        {
            var providerAsm = typeof(SQLitePCL.SQLite3Provider_e_sqlite3).Assembly;
            NativeLibrary.SetDllImportResolver(providerAsm, static (libraryName, assembly, searchPath) =>
            {
                if (!libraryName.Contains("e_sqlite3", StringComparison.OrdinalIgnoreCase)
                    && !libraryName.Contains("sqlite3", StringComparison.OrdinalIgnoreCase))
                {
                    return IntPtr.Zero;
                }

                // 1. Prefer a Bionic-compatible bundled libe_sqlite3.so if present and loadable
                string bundled = Path.Combine(AppContext.BaseDirectory, "libe_sqlite3.so");
                if (File.Exists(bundled) && NativeLibrary.TryLoad(bundled, out IntPtr bundledHandle))
                {
                    return bundledHandle;
                }

                // 2. Fallback to Android system Bionic libsqlite.so
                foreach (string sysPath in new[] { "/system/lib64/libsqlite.so", "/system/lib/libsqlite.so" })
                {
                    if (File.Exists(sysPath) && NativeLibrary.TryLoad(sysPath, out IntPtr sysHandle))
                    {
                        return sysHandle;
                    }
                }

                return IntPtr.Zero;
            });
        }
        catch
        {
            // Best-effort: if already registered or unavailable, let default loader proceed.
        }
    }
}
