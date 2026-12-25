// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerMcp.Core;
using ComputerMcp.Gateway;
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

    [Fact]
    public async Task InitializeRecordsClientInfoNameAndClearSessionRemovesIt()
    {
        var server = new McpServer();
        const string sid = "sess-client-info-1";

        Assert.Null(server.GetClientName(sid));

        var initResp = await server.HandleMessageAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject
            {
                ["protocolVersion"] = "2025-03-26",
                ["clientInfo"] = new JsonObject
                {
                    ["name"] = "unit-test-client",
                    ["version"] = "1.0.0",
                },
            },
        }, sessionId: sid);

        Assert.NotNull(initResp);
        Assert.Equal("unit-test-client", server.GetClientName(sid));

        server.ClearSession(sid);
        Assert.Null(server.GetClientName(sid));
    }

    [Fact]
    public async Task EditFileAndDispatchWorkerVerifyCmdRouteThroughApprovalQueue()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_vcmd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string targetFile = Path.Combine(tempDir, "sample.txt");
        File.WriteAllText(targetFile, "hello world\n", Encoding.UTF8);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var settings = new RuntimeSettings(settingsPath, persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch { HighRiskConfirmEnabled = true });
            var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.Zero);
            var server = new McpServer(settings: settings, approvalQueue: queue);

            // 1. edit_file with high-risk verifyCmd must enqueue ApprovalQueue and NOT mutate file
            const string highRiskVerify = "echo HKLM check && exit 0";
            var editReq1 = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 10,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "edit_file",
                    ["arguments"] = new JsonObject
                    {
                        ["path"] = targetFile,
                        ["oldText"] = "hello world",
                        ["newText"] = "hello approved",
                        ["verifyCmd"] = highRiskVerify,
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-edit");

            string resp1Text = editReq1!.ToJsonString();
            Assert.Contains("ERR_APPROVAL_REQUIRED", resp1Text);
            Assert.Equal("hello world\n", File.ReadAllText(targetFile, Encoding.UTF8));

            ApprovalRecord pendingEdit = Assert.Single(queue.ListAll());
            Assert.Equal("run_cmd", pendingEdit.Tool);
            Assert.Equal(ApprovalStatus.Pending, pendingEdit.Status);

            // Approve out-of-band, then retry edit_file carrying confirmToken
            Assert.True(queue.TryDecide(pendingEdit.Id, approve: true, decidedBy: "ui-test"));
            var editReq2 = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 11,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "edit_file",
                    ["arguments"] = new JsonObject
                    {
                        ["path"] = targetFile,
                        ["oldText"] = "hello world",
                        ["newText"] = "hello approved",
                        ["verifyCmd"] = highRiskVerify,
                        ["cwd"] = tempDir,
                        ["confirmToken"] = pendingEdit.Id,
                    },
                },
            }, sessionId: "sess-edit");

            Assert.True(editReq2!["result"]?["isError"]?.GetValue<bool>() != true, editReq2.ToJsonString());
            Assert.Equal("hello approved\n", File.ReadAllText(targetFile, Encoding.UTF8));
            Assert.Equal(ApprovalStatus.Consumed, queue.GetById(pendingEdit.Id)!.Status);

            // 2. dispatch_worker with high-risk verifyCmd must also enqueue ApprovalQueue before launching worker
            var workerReq = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 12,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "dispatch_worker",
                    ["arguments"] = new JsonObject
                    {
                        ["workdir"] = tempDir,
                        ["taskSpec"] = "noop spec",
                        ["verifyCmd"] = "sc stop demo_service",
                    },
                },
            }, sessionId: "sess-worker");

            Assert.Contains("ERR_APPROVAL_REQUIRED", workerReq!.ToJsonString());
            Assert.Contains(queue.ListAll(), r => r.SessionId == "sess-worker" && r.Status == ApprovalStatus.Pending);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task GatewayApprovalHttpEndpoints_EnforceSignatureAndUpdateStatus()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_gw_apr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        int port = GetFreePort();
        string baseUrl = $"http://127.0.0.1:{port}";

        var cfg = new GatewayConfig
        {
            Listen = $"127.0.0.1:{port}",
            ExternalUrl = "https://gateway.example.test",
            DataDir = Path.Combine(tempDir, "data"),
            AuditLogPath = Path.Combine(tempDir, "audit.jsonl"),
            ComputerRoutePath = "/computer",
            Routes = [],
        };

        var host = new McpGatewayHost(cfg, password: "pw", staticBearerToken: "apr-test-token", setGlobalSettings: false);
        var app = host.BuildWebApplication();
        await app.StartAsync();

        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };

            // 1. /ui includes Approvals console panel
            string uiHtml = await client.GetStringAsync("/ui");
            Assert.Contains("/api/approvals", uiHtml);
            Assert.Contains("decideApproval", uiHtml);

            // 2. Create two pending approvals via host.Approvals (short wait won't run if we cancel quickly? Use separate CheckOrEnqueueAsync with canceled ct? No, create with immediate cancel or Task)
            // Start enqueue tasks concurrently so they stay Pending while we inspect/decide via HTTP
            using var enqueueCts1 = new CancellationTokenSource();
            var enqueueTask1 = host.Approvals.CheckOrEnqueueAsync(
                "run_cmd", "netsh advfirewall set allprofiles state off", "涉及 Windows 防火墙规则修改",
                null, "sess-http-1", tempDir, enqueueCts1.Token);

            ApprovalRecord? rec1 = null;
            for (int i = 0; i < 30 && rec1 is null; i++)
            {
                rec1 = host.Approvals.ListAll().FirstOrDefault(r => r.SessionId == "sess-http-1");
                if (rec1 is null) await Task.Delay(25);
            }
            Assert.NotNull(rec1);

            // 3. GET /api/approvals returns the pending record
            var listResp = await client.GetAsync("/api/approvals");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            using (var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
            {
                var items = doc.RootElement.GetProperty("items");
                Assert.True(items.GetArrayLength() >= 1);
                var first = items.EnumerateArray().First(el => el.GetProperty("id").GetString() == rec1!.Id);
                Assert.Equal("pending", first.GetProperty("status").GetString());
                Assert.Equal("run_cmd", first.GetProperty("tool").GetString());
            }

            // 4. GET /ui/approve/{id} rejects missing or tampered signature with 403
            var noSigGet = await client.GetAsync($"/ui/approve/{rec1!.Id}");
            Assert.Equal(HttpStatusCode.Forbidden, noSigGet.StatusCode);

            var badSigGet = await client.GetAsync($"/ui/approve/{rec1.Id}?sig=00000000000000000000000000000000");
            Assert.Equal(HttpStatusCode.Forbidden, badSigGet.StatusCode);

            // Valid signature GET returns 200 with approval buttons
            var goodSigGet = await client.GetAsync($"/ui/approve/{rec1.Id}?sig={rec1.Signature}");
            Assert.Equal(HttpStatusCode.OK, goodSigGet.StatusCode);
            string goodHtml = await goodSigGet.Content.ReadAsStringAsync();
            Assert.Contains("允许执行", goodHtml);
            Assert.Contains(rec1.Id, goodHtml);

            // 5. POST /ui/approve/{id} rejects tampered signature with 403
            var badSigPost = await client.PostAsync(
                $"/ui/approve/{rec1.Id}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["sig"] = "deadbeefdeadbeefdeadbeefdeadbeef",
                    ["decision"] = "approve",
                }));
            Assert.Equal(HttpStatusCode.Forbidden, badSigPost.StatusCode);
            Assert.Equal(ApprovalStatus.Pending, host.Approvals.GetById(rec1.Id)!.Status);

            // Cancel waiter before deciding via mobile link so status remains Approved (not auto-consumed by in-flight waiter)
            enqueueCts1.Cancel();
            try { await enqueueTask1; } catch { }

            // 6. POST /ui/approve/{id} with valid signature transitions Pending -> Approved
            var goodSigPost = await client.PostAsync(
                $"/ui/approve/{rec1.Id}",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["sig"] = rec1.Signature,
                    ["decision"] = "approve",
                }));
            Assert.Equal(HttpStatusCode.OK, goodSigPost.StatusCode);
            Assert.Equal(ApprovalStatus.Approved, host.Approvals.GetById(rec1.Id)!.Status);

            // 7. POST /api/approvals/{id}/decide on a second pending record approves via JSON API
            using var enqueueCts2 = new CancellationTokenSource();
            var enqueueTask2 = host.Approvals.CheckOrEnqueueAsync(
                "run_cmd", "sc stop demo2", "涉及 Windows 系统服务变更",
                null, "sess-http-2", tempDir, enqueueCts2.Token);

            ApprovalRecord? rec2 = null;
            for (int i = 0; i < 30 && rec2 is null; i++)
            {
                rec2 = host.Approvals.ListAll().FirstOrDefault(r => r.SessionId == "sess-http-2");
                if (rec2 is null) await Task.Delay(25);
            }
            Assert.NotNull(rec2);
            enqueueCts2.Cancel();
            try { await enqueueTask2; } catch { }

            // Non-JSON Content-Type -> 415
            var wrongCt = await client.PostAsync(
                $"/api/approvals/{rec2!.Id}/decide",
                new StringContent("{\"approve\":true}", Encoding.UTF8, "text/plain"));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongCt.StatusCode);

            // Valid JSON approve -> 200 & status becomes approved
            var decideResp = await client.PostAsync(
                $"/api/approvals/{rec2.Id}/decide",
                new StringContent("{\"approve\":true}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, decideResp.StatusCode);
            using (var decDoc = JsonDocument.Parse(await decideResp.Content.ReadAsStringAsync()))
            {
                Assert.True(decDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("approved", decDoc.RootElement.GetProperty("status").GetString());
            }
            Assert.Equal(ApprovalStatus.Approved, host.Approvals.GetById(rec2.Id)!.Status);

            // Re-deciding an already approved record -> 409 Conflict
            var replayDecide = await client.PostAsync(
                $"/api/approvals/{rec2.Id}/decide",
                new StringContent("{\"approve\":false}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Conflict, replayDecide.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ApprovalRefactor_ShortHoldApprovedWithinWindow_ExecutesInSameTurn()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_apr_sync_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"), persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                HighRiskConfirmEnabled = true,
                ApprovalSyncWaitMs = 5_000,
            });
            var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(5));
            var server = new McpServer(settings: settings, approvalQueue: queue);

            // Start high-risk call; approve out-of-band while short-hold is active
            Task<JsonObject?> callTask = server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 101,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "echo HKLM same_turn_ok",
                        ["shell"] = OperatingSystem.IsWindows() ? "cmd" : "sh",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-sync-ok");

            ApprovalRecord? rec = null;
            for (int i = 0; i < 40 && rec is null; i++)
            {
                rec = queue.ListAll().FirstOrDefault(r => r.SessionId == "sess-sync-ok");
                if (rec is null) await Task.Delay(25);
            }
            Assert.NotNull(rec);
            Assert.True(queue.TryDecide(rec!.Id, approve: true, decidedBy: "toast"));

            JsonObject? resp = await callTask;
            Assert.NotNull(resp);
            Assert.True(resp!["result"]?["isError"]?.GetValue<bool>() != true, resp.ToJsonString());
            Assert.Contains("HKLM same_turn_ok", resp.ToJsonString());
            Assert.Equal(ApprovalStatus.Consumed, queue.GetById(rec.Id)!.Status);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ApprovalRefactor_TimeoutFallbackToJobId_AutoExecutesAndEnforcesPollingGate()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_apr_defer_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"), persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                HighRiskConfirmEnabled = true,
                ApprovalSyncWaitMs = 50,
            });
            var queue = new ApprovalQueue(
                TimeSpan.FromMinutes(5),
                TimeSpan.FromMilliseconds(50),
                approveUrlBuilder: r => $"https://gw.test/ui/approve/{r.Id}?sig={r.Signature}");
            var server = new McpServer(settings: settings, approvalQueue: queue);

            // 1. Short-hold times out -> returns awaiting_approval + jobId + approveUrl
            var firstResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 201,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "echo HKLM auto_exec_ok",
                        ["shell"] = OperatingSystem.IsWindows() ? "cmd" : "sh",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-defer-1");

            JsonNode? structured = firstResp!["result"]?["structuredContent"];
            Assert.NotNull(structured);
            Assert.Equal("awaiting_approval", structured!["status"]!.GetValue<string>());
            string approvalId = structured["approvalId"]!.GetValue<string>();
            string jobId = structured["jobId"]!.GetValue<string>();
            Assert.Equal("job-" + approvalId, jobId);
            Assert.Contains("/ui/approve/", structured["approveUrl"]!.GetValue<string>());

            // 2. Poll job_ctl(status) while pending: polls 1 & 2 allow wait, poll 3 trips stopPolling hard gate
            for (int poll = 1; poll <= 3; poll++)
            {
                var pollResp = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 210 + poll,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject
                        {
                            ["action"] = "status",
                            ["jobId"] = jobId,
                        },
                    },
                }, sessionId: "sess-defer-1");

                string text = pollResp!["result"]!["content"]![0]!["text"]!.GetValue<string>();
                using var doc = JsonDocument.Parse(text);
                Assert.Equal("awaiting_approval", doc.RootElement.GetProperty("status").GetString());
                Assert.Equal(poll, doc.RootElement.GetProperty("pollCount").GetInt32());
                if (poll <= 2)
                {
                    Assert.False(doc.RootElement.GetProperty("stopPolling").GetBoolean());
                }
                else
                {
                    Assert.True(doc.RootElement.GetProperty("stopPolling").GetBoolean());
                    Assert.Equal("hand_off_approve_url_to_user", doc.RootElement.GetProperty("nextAction").GetString());
                }
            }

            // 3. Approve out-of-band -> server auto-executes snapshot without confirmToken retry
            Assert.True(queue.TryDecide(approvalId, approve: true, decidedBy: "mobile-link"));

            string finalText = "";
            for (int i = 0; i < 40; i++)
            {
                var statusResp = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 230 + i,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject
                        {
                            ["action"] = "status",
                            ["jobId"] = jobId,
                        },
                    },
                }, sessionId: "sess-defer-1");
                finalText = statusResp!["result"]!["content"]![0]!["text"]!.GetValue<string>();
                if (finalText.Contains("\"completed\"", StringComparison.Ordinal)
                    && finalText.Contains("HKLM auto_exec_ok", StringComparison.Ordinal))
                {
                    break;
                }
                await Task.Delay(50);
            }

            Assert.Contains("HKLM auto_exec_ok", finalText);
            using var finalDoc = JsonDocument.Parse(finalText);
            Assert.Equal("completed", finalDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(0, finalDoc.RootElement.GetProperty("exitCode").GetInt32());
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ApprovalHardening_OnCreatedSyncApprove_DoesNotDoubleExecute()
    {
        int deferredRuns = 0;
        var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(2));
        queue.OnCreated += rec => queue.TryDecide(rec.Id, approve: true, decidedBy: "oncreated-hook");

        ApprovalCheckResult res = await queue.CheckOrEnqueueAsync(
            "run_cmd",
            "sc stop demo_sync_hook",
            "高危服务操作",
            null,
            "sess-hook",
            null,
            deferredExecutor: () =>
            {
                Interlocked.Increment(ref deferredRuns);
                return Task.FromResult<object>(new { ok = true });
            });

        Assert.True(res.Allowed);
        Assert.Equal("consumed", res.Status);
        await Task.Delay(100);
        Assert.Equal(0, Volatile.Read(ref deferredRuns));
    }

    [Fact]
    public async Task ApprovalHardening_CrossSessionJobCtl_AndNoExecutorJobId_AndPausedGuard()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"cmcp_apr_sec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string targetFile = Path.Combine(tempDir, "a.txt");
        File.WriteAllText(targetFile, "hello\n", Encoding.UTF8);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"), persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                HighRiskConfirmEnabled = true,
                ApprovalSyncWaitMs = 50,
            });
            var queue = new ApprovalQueue(
                TimeSpan.FromMinutes(5),
                TimeSpan.FromMilliseconds(50),
                isPausedProvider: () => settings.Paused);
            var server = new McpServer(settings: settings, approvalQueue: queue);

            // 1. P0-6: edit_file (no deferredExecutor) returns jobId == null, and job_ctl after approve returns approved_awaiting_retry
            var editResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 301,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "edit_file",
                    ["arguments"] = new JsonObject
                    {
                        ["path"] = targetFile,
                        ["oldText"] = "hello",
                        ["newText"] = "world",
                        ["verifyCmd"] = "echo HKLM test",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-owner");

            JsonNode? editStructured = editResp!["result"]?["structuredContent"];
            Assert.NotNull(editStructured);
            Assert.Null(editStructured!["jobId"]);
            string editAprId = editStructured["approvalId"]!.GetValue<string>();
            Assert.True(queue.TryDecide(editAprId, approve: true, decidedBy: "ui"));

            var retryStatus = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 302,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "status", ["jobId"] = "job-" + editAprId },
                },
            }, sessionId: "sess-owner");
            Assert.Contains("approved_awaiting_retry", retryStatus!.ToJsonString());

            // 2. P0-5: cross-session job_ctl(status) must be blocked with ERR_APPROVAL_MISMATCH
            var crossResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 303,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "status", ["jobId"] = "job-" + editAprId },
                },
            }, sessionId: "sess-attacker");
            Assert.True(crossResp!["result"]?["isError"]?.GetValue<bool>() == true);
            Assert.Contains("ERR_APPROVAL_MISMATCH", crossResp.ToJsonString());

            // 3. P1-8: Paused gateway blocks deferred background auto-execution
            var cmdResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 304,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "echo HKLM paused_block",
                        ["shell"] = OperatingSystem.IsWindows() ? "cmd" : "sh",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-paused");
            string pausedAprId = cmdResp!["result"]!["structuredContent"]!["approvalId"]!.GetValue<string>();
            string pausedJobId = cmdResp["result"]!["structuredContent"]!["jobId"]!.GetValue<string>();

            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });
            Assert.True(queue.TryDecide(pausedAprId, approve: true, decidedBy: "ui"));

            string pausedStatusText = "";
            for (int i = 0; i < 30; i++)
            {
                var st = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 310 + i,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject { ["action"] = "status", ["jobId"] = pausedJobId },
                    },
                }, sessionId: "sess-paused");
                pausedStatusText = st!["result"]!["content"]![0]!["text"]!.GetValue<string>();
                if (pausedStatusText.Contains("ERR_PAUSED", StringComparison.Ordinal)) break;
                await Task.Delay(30);
            }
            Assert.Contains("ERR_PAUSED", pausedStatusText);
            Assert.Contains("\"failed\"", pausedStatusText);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ApprovalHardening_WaitTimeoutOverrideAboveDefault_IsHonored()
    {
        var queue = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.FromMilliseconds(50));
        Task<ApprovalCheckResult> waitTask = queue.CheckOrEnqueueAsync(
            "run_cmd",
            "sc stop demo_override_wait",
            "高危服务操作",
            null,
            "sess-override",
            null,
            waitTimeoutOverride: TimeSpan.FromMilliseconds(800));

        ApprovalRecord? rec = null;
        for (int i = 0; i < 30 && rec is null; i++)
        {
            rec = queue.ListAll().FirstOrDefault(r => r.SessionId == "sess-override");
            if (rec is null) await Task.Delay(15);
        }
        Assert.NotNull(rec);

        // Approve AFTER queue default (50ms) but BEFORE override (800ms) -> must succeed synchronously
        await Task.Delay(150);
        Assert.True(queue.TryDecide(rec!.Id, approve: true, decidedBy: "ui"));

        ApprovalCheckResult res = await waitTask;
        Assert.True(res.Allowed);
        Assert.Equal("consumed", res.Status);
    }

    [Fact]
    public async Task V172Hardening_ProcessJobSessionIsolation_PausedSyncRecheck_DeferredCompletionSync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cmcp-v172-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new RuntimeSettings(Path.Combine(tempDir, "settings.json"), persistOnChange: false);
            settings.ApplyPatch(new RuntimeSettingsPatch
            {
                HighRiskConfirmEnabled = true,
                ApprovalSyncWaitMs = 0,
            });
            var queue = new ApprovalQueue(
                TimeSpan.FromMinutes(5),
                TimeSpan.FromMilliseconds(50),
                isPausedProvider: () => settings.Paused);
            var jobMgr = new ProcessJobManager();
            var server = new McpServer(jobManager: jobMgr, settings: settings, approvalQueue: queue);

            // 1. P1-4 + P1-6: Deferred run_cmd completes -> ApprovalRecord syncs, preserves jobId/approvalId,
            //    and Session B cannot list or inspect Session A's underlying SpawnedProcessJobId.
            var runResp = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 401,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "echo HKLM v172_sync_ok",
                        ["shell"] = OperatingSystem.IsWindows() ? "cmd" : "sh",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-v172-a");
            string aprId = runResp!["result"]!["structuredContent"]!["approvalId"]!.GetValue<string>();
            string defJobId = runResp["result"]!["structuredContent"]!["jobId"]!.GetValue<string>();

            Assert.True(queue.TryDecide(aprId, approve: true, decidedBy: "ui"));

            string? spawnedJobId = null;
            string statusJson = "";
            for (int i = 0; i < 60; i++)
            {
                var st = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 410 + i,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject { ["action"] = "status", ["jobId"] = defJobId },
                    },
                }, sessionId: "sess-v172-a");
                statusJson = st!["result"]!["content"]![0]!["text"]!.GetValue<string>();
                if (statusJson.Contains("\"completed\"", StringComparison.Ordinal))
                {
                    using var doc = JsonDocument.Parse(statusJson);
                    Assert.Equal(defJobId, doc.RootElement.GetProperty("jobId").GetString());
                    Assert.Equal(aprId, doc.RootElement.GetProperty("approvalId").GetString());
                    if (doc.RootElement.TryGetProperty("spawnedJobId", out var sp))
                    {
                        spawnedJobId = sp.GetString();
                    }
                    break;
                }
                await Task.Delay(50);
            }
            Assert.Contains("\"completed\"", statusJson);
            var recAfter = queue.GetById(aprId);
            Assert.NotNull(recAfter);
            Assert.Equal("completed", queue.GetExecutionSnapshot(recAfter!).ExecutionStatus);

            // Session B calls job_ctl(list) -> must NOT see Session A's spawned job
            var listB = await server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 480,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "job_ctl",
                    ["arguments"] = new JsonObject { ["action"] = "list" },
                },
            }, sessionId: "sess-v172-b");
            if (!string.IsNullOrWhiteSpace(spawnedJobId))
            {
                Assert.DoesNotContain(spawnedJobId, listB!.ToJsonString());

                // Session B directly targeting Session A's spawnedJobId must get ERR_APPROVAL_MISMATCH
                var directB = await server.HandleMessageAsync(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 481,
                    ["method"] = "tools/call",
                    ["params"] = new JsonObject
                    {
                        ["name"] = "job_ctl",
                        ["arguments"] = new JsonObject { ["action"] = "status", ["jobId"] = spawnedJobId },
                    },
                }, sessionId: "sess-v172-b");
                Assert.True(directB!["result"]!["isError"]!.GetValue<bool>());
                Assert.Contains("ERR_APPROVAL_MISMATCH", directB.ToJsonString());
            }

            // 2. P1-5: Paused toggled during sync short-wait blocks execution after approval
            settings.ApplyPatch(new RuntimeSettingsPatch { ApprovalSyncWaitMs = 1500, Paused = false });
            Task<JsonObject?> syncWaitCall = server.HandleMessageAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 490,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "run_cmd",
                    ["arguments"] = new JsonObject
                    {
                        ["command"] = "echo HKLM paused_sync_race",
                        ["shell"] = OperatingSystem.IsWindows() ? "cmd" : "sh",
                        ["cwd"] = tempDir,
                    },
                },
            }, sessionId: "sess-v172-pause");

            ApprovalRecord? pauseRec = null;
            for (int i = 0; i < 40 && pauseRec is null; i++)
            {
                pauseRec = queue.ListAll().FirstOrDefault(r => r.SessionId == "sess-v172-pause");
                if (pauseRec is null) await Task.Delay(20);
            }
            Assert.NotNull(pauseRec);
            settings.ApplyPatch(new RuntimeSettingsPatch { Paused = true });
            Assert.True(queue.TryDecide(pauseRec!.Id, approve: true, decidedBy: "ui"));

            JsonObject? pauseResp = await syncWaitCall;
            Assert.True(pauseResp!["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("ERR_PAUSED", pauseResp.ToJsonString());
            Assert.Equal("failed", queue.GetExecutionSnapshot(pauseRec).ExecutionStatus);

            // 3. P2-11: External ct cancellation of no-executor approval transitions to approved_awaiting_retry
            using var cts = new CancellationTokenSource();
            var queue2 = new ApprovalQueue(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(5));
            Task<ApprovalCheckResult> noExecTask = queue2.CheckOrEnqueueAsync(
                "run_cmd",
                "sc stop no_exec_cancel",
                "高危服务操作",
                null,
                "sess-cancel-noexec",
                null,
                ct: cts.Token,
                deferredExecutor: null);

            ApprovalRecord? noExecRec = null;
            for (int i = 0; i < 40 && noExecRec is null; i++)
            {
                noExecRec = queue2.ListAll().FirstOrDefault(r => r.SessionId == "sess-cancel-noexec");
                if (noExecRec is null) await Task.Delay(15);
            }
            Assert.NotNull(noExecRec);
            cts.Cancel();
            Assert.True(queue2.TryDecide(noExecRec!.Id, approve: true, decidedBy: "ui"));
            try { await noExecTask; } catch (OperationCanceledException) { }
            var snapNoExec = queue2.GetExecutionSnapshot(noExecRec);
            Assert.True(
                snapNoExec.ExecutionStatus is "approved_awaiting_retry" or "running",
                $"Unexpected ExecutionStatus: {snapNoExec.ExecutionStatus}");
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
