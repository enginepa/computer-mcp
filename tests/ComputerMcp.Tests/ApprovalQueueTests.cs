// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Server;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class ApprovalQueueTests
{
    [Fact]
    public async Task CannotSelfApproveAndDeduplicatesPendingRequests()
    {
        var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.Zero);
        int createdCount = 0;
        queue.OnCreated += _ => createdCount++;

        var first = await queue.CheckOrEnqueueAsync("run_cmd", "netsh advfirewall set allprofiles state off", "防火墙修改", null, "s1", @"D:\Work");
        Assert.False(first.Allowed);
        Assert.Equal("ERR_APPROVAL_REQUIRED", first.Code);
        Assert.NotNull(first.ApprovalId);
        Assert.Equal(1, createdCount);

        // Retrying with the same approvalId BEFORE human approval must still fail
        var selfRetry = await queue.CheckOrEnqueueAsync("run_cmd", "netsh advfirewall set allprofiles state off", "防火墙修改", first.ApprovalId, "s1", @"D:\Work");
        Assert.False(selfRetry.Allowed);
        Assert.Equal("ERR_APPROVAL_REQUIRED", selfRetry.Code);

        // Duplicate request without approvalId reuses existing pending record
        var dup = await queue.CheckOrEnqueueAsync("run_cmd", "netsh advfirewall set allprofiles state off", "防火墙修改", null, "s1", @"D:\Work");
        Assert.Equal(first.ApprovalId, dup.ApprovalId);
        Assert.Equal(1, createdCount);
    }

    [Fact]
    public async Task BindingMismatchAndOneTimeConsumeAreEnforced()
    {
        var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.Zero);
        var req = await queue.CheckOrEnqueueAsync("run_cmd", "sc stop demo", "系统服务变更", null, "sess-a", @"D:\Work\a");
        Assert.NotNull(req.ApprovalId);

        var rec = queue.GetById(req.ApprovalId!);
        Assert.NotNull(rec);

        // Wrong HMAC signature must be rejected
        Assert.False(queue.TryDecide(req.ApprovalId!, true, "mobile", "0000", requireSignature: true));
        // Valid HMAC signature approves
        Assert.True(queue.TryDecide(req.ApprovalId!, true, "mobile", rec!.Signature, requireSignature: true));

        // Mismatched session or cwd must fail even after approval
        var wrongSess = await queue.CheckOrEnqueueAsync("run_cmd", "sc stop demo", "系统服务变更", req.ApprovalId, "sess-b", @"D:\Work\a");
        Assert.False(wrongSess.Allowed);
        Assert.Equal("ERR_APPROVAL_MISMATCH", wrongSess.Code);

        // Matching retry consumes once
        var ok = await queue.CheckOrEnqueueAsync("run_cmd", "sc stop demo", "系统服务变更", req.ApprovalId, "sess-a", @"D:\Work\a");
        Assert.True(ok.Allowed);

        // Replay must fail
        var replay = await queue.CheckOrEnqueueAsync("run_cmd", "sc stop demo", "系统服务变更", req.ApprovalId, "sess-a", @"D:\Work\a");
        Assert.False(replay.Allowed);
        Assert.Equal("ERR_APPROVAL_CONSUMED", replay.Code);
    }

    [Fact]
    public async Task DeniedRequestBlocksRetry()
    {
        var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.Zero);
        var req = await queue.CheckOrEnqueueAsync("fs_ops:delete_recursive", @"D:\Temp\demo", "递归删除", null, "s1", null);
        Assert.True(queue.TryDecide(req.ApprovalId!, false, "ui"));

        var retry = await queue.CheckOrEnqueueAsync("fs_ops:delete_recursive", @"D:\Temp\demo", "递归删除", req.ApprovalId, "s1", null);
        Assert.False(retry.Allowed);
        Assert.Equal("ERR_APPROVAL_DENIED", retry.Code);
    }

    [Fact]
    public async Task PausedBlocksSendInputAndUpstreamCallButAllowsJobList()
    {
        string tmpSettings = Path.Combine(Path.GetTempPath(), $"cmcp_pause_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new RuntimeSettings(tmpSettings, persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });
            var server = new McpServer(settings: settings);

            var sendInputResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "send_input", ["jobId"] = "job-1", ["input"] = "echo hi" },
                },
            });
            Assert.Contains("ERR_PAUSED", sendInputResp!.ToJsonString());

            var upstreamResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 2,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "upstream_call",
                    ["arguments"] = new JsonObject { ["route"] = "demo", ["tool"] = "ping" },
                },
            });
            Assert.Contains("ERR_PAUSED", upstreamResp!.ToJsonString());

            var listResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 3,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "list" },
                },
            });
            Assert.DoesNotContain("ERR_PAUSED", listResp!.ToJsonString());
        }
        finally
        {
            try { File.Delete(tmpSettings); } catch { }
        }
    }
}
