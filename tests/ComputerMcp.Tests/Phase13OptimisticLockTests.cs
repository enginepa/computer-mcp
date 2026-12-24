using System.Text;
using ComputerMcp.Core;
using ComputerMcp.L1;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class Phase13OptimisticLockTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _sessionA;
    private readonly string _sessionB;
    private readonly ProcessJobManager _jobManager = new();

    public Phase13OptimisticLockTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ComputerMcpTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _sessionA = $"optlock-a-{Guid.NewGuid():N}";
        _sessionB = $"optlock-b-{Guid.NewGuid():N}";
    }

    public void Dispose()
    {
        FileTools.ClearSessionReadHashes(_sessionA);
        FileTools.ClearSessionReadHashes(_sessionB);
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task SameSession_ReadWriteEditConsecutively_Succeeds()
    {
        string path = Path.Combine(_tempDir, "same.txt");
        File.WriteAllText(path, "v1\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.ReadFile(path);
            _ = FileTools.WriteFile(path, "v2\nhello\n");
            _ = await FileTools.EditFileAsync(
                path,
                [new FileEditHunk("hello", "world")],
                verifyCmd: null,
                cwd: _tempDir,
                jobManager: _jobManager);
            _ = FileTools.WriteFile(path, "v3\nfinal\n");
        }

        Assert.Equal("v3\nfinal\n", File.ReadAllText(path, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task TwoSessions_WriteConflictBlocksStaleWriteAndEditWithoutOverwriting()
    {
        string path = Path.Combine(_tempDir, "shared.txt");
        File.WriteAllText(path, "initial\nvalue\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.ReadFile(path);
        }

        using (FileTools.BeginSessionScope(_sessionB))
        {
            _ = FileTools.ReadFile(path);
        }

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.WriteFile(path, "from-session-A\nvalue\n");
        }

        using (FileTools.BeginSessionScope(_sessionB))
        {
            var writeEx = Assert.Throws<IOException>(() =>
                FileTools.WriteFile(path, "stale-write-from-B\n"));
            Assert.Contains("CONFLICT", writeEx.Message, StringComparison.OrdinalIgnoreCase);

            var editEx = await Assert.ThrowsAsync<IOException>(() =>
                FileTools.EditFileAsync(
                    path,
                    [new FileEditHunk("value", "stale-edit-from-B")],
                    verifyCmd: null,
                    cwd: _tempDir,
                    jobManager: _jobManager));
            Assert.Contains("CONFLICT", editEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("from-session-A\nvalue\n", File.ReadAllText(path, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task EditFiles_ConflictOnSecondFileLeavesFirstFileUnchanged()
    {
        string path1 = Path.Combine(_tempDir, "f1.txt");
        string path2 = Path.Combine(_tempDir, "f2.txt");
        File.WriteAllText(path1, "one-orig\n", new UTF8Encoding(false));
        File.WriteAllText(path2, "two-orig\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.ReadFile(path1);
            _ = FileTools.ReadFile(path2);
        }

        // Externally modify only the second file
        File.WriteAllText(path2, "two-external\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                FileTools.EditFilesAsync(
                    [
                        new FileEditSpec(path1, [new FileEditHunk("one-orig", "one-new")]),
                        new FileEditSpec(path2, [new FileEditHunk("two-external", "two-new")]),
                    ],
                    verifyCmd: null,
                    cwd: _tempDir,
                    jobManager: _jobManager));
            Assert.Contains("CONFLICT", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("one-orig\n", File.ReadAllText(path1, new UTF8Encoding(false)));
        Assert.Equal("two-external\n", File.ReadAllText(path2, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task ExternalModification_TriggersConflictForOriginalSession()
    {
        string path = Path.Combine(_tempDir, "external.txt");
        File.WriteAllText(path, "before-external\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.ReadFile(path);

            File.WriteAllText(path, "modified-externally\n", new UTF8Encoding(false));

            var writeEx = Assert.Throws<IOException>(() =>
                FileTools.WriteFile(path, "overwrite-attempt\n"));
            Assert.Contains("CONFLICT", writeEx.Message, StringComparison.OrdinalIgnoreCase);

            var editEx = await Assert.ThrowsAsync<IOException>(() =>
                FileTools.EditFileAsync(
                    path,
                    [new FileEditHunk("modified-externally", "edited")],
                    verifyCmd: null,
                    cwd: _tempDir,
                    jobManager: _jobManager));
            Assert.Contains("CONFLICT", editEx.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("modified-externally\n", File.ReadAllText(path, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task AfterConflict_ReReadingAllowsSubsequentWriteAndEdit()
    {
        string path = Path.Combine(_tempDir, "recover.txt");
        File.WriteAllText(path, "base\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.ReadFile(path);
        }

        using (FileTools.BeginSessionScope(_sessionB))
        {
            _ = FileTools.ReadFile(path);
        }

        using (FileTools.BeginSessionScope(_sessionA))
        {
            _ = FileTools.WriteFile(path, "updated-by-A\n");
        }

        using (FileTools.BeginSessionScope(_sessionB))
        {
            Assert.Throws<IOException>(() => FileTools.WriteFile(path, "stale-B\n"));

            // Re-read refreshes the session's recorded SHA-256
            _ = FileTools.ReadFile(path);
            _ = FileTools.WriteFile(path, "fresh-B\nline2\n");
            _ = await FileTools.EditFileAsync(
                path,
                [new FileEditHunk("line2", "line2-edited")],
                verifyCmd: null,
                cwd: _tempDir,
                jobManager: _jobManager);
        }

        Assert.Equal("fresh-B\nline2-edited\n", File.ReadAllText(path, new UTF8Encoding(false)));
    }

    [Fact]
    public async Task WithoutSessionScope_KeepsBackwardCompatibleBehavior()
    {
        string path = Path.Combine(_tempDir, "noscope.txt");
        File.WriteAllText(path, "initial\n", new UTF8Encoding(false));

        _ = FileTools.ReadFile(path);
        File.WriteAllText(path, "external\n", new UTF8Encoding(false));
        _ = FileTools.WriteFile(path, "overwritten\n");
        _ = await FileTools.EditFileAsync(
            path,
            [new FileEditHunk("overwritten", "edited")],
            verifyCmd: null,
            cwd: _tempDir,
            jobManager: _jobManager);

        Assert.Equal("edited\n", File.ReadAllText(path, new UTF8Encoding(false)));
    }

    [Fact]
    public void UnreadFileWriteAndNestedScopesAndClearWorkAsExpected()
    {
        string unreadPath = Path.Combine(_tempDir, "newfile.txt");
        string sharedPath = Path.Combine(_tempDir, "scoped.txt");
        File.WriteAllText(sharedPath, "orig\n", new UTF8Encoding(false));

        using (FileTools.BeginSessionScope(_sessionA))
        {
            // Never read before writing: allowed
            _ = FileTools.WriteFile(unreadPath, "created\n");
            _ = FileTools.ReadFile(sharedPath);

            using (FileTools.BeginSessionScope(_sessionB))
            {
                _ = FileTools.ReadFile(sharedPath);
                _ = FileTools.WriteFile(sharedPath, "by-B\n");
            }

            // Outer scope restored to _sessionA; its read hash is now stale
            Assert.Throws<IOException>(() => FileTools.WriteFile(sharedPath, "by-A\n"));

            // Clearing _sessionA removes only _sessionA's hash
            FileTools.ClearSessionReadHashes(_sessionA);
            _ = FileTools.WriteFile(sharedPath, "by-A-after-clear\n");
        }

        // _sessionB's hash must still be intact and detect conflict
        using (FileTools.BeginSessionScope(_sessionB))
        {
            Assert.Throws<IOException>(() => FileTools.WriteFile(sharedPath, "stale-B\n"));
        }

        Assert.Equal("created\n", File.ReadAllText(unreadPath, new UTF8Encoding(false)));
        Assert.Equal("by-A-after-clear\n", File.ReadAllText(sharedPath, new UTF8Encoding(false)));
    }
}
