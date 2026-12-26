// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa & ComputerMcp contributors

using System.Text.Json.Nodes;
using ComputerMcp.Core;
using Xunit;

namespace ComputerMcp.Tests;

public sealed class AndroidRootGuiTests
{
    private const string SampleUiXml = """
        <?xml version='1.0' encoding='UTF-8' standalone='yes' ?>
        <hierarchy rotation="0">
          <node index="0" text="" resource-id="" class="android.widget.FrameLayout" bounds="[0,0][1080,2400]" clickable="false">
            <node index="1" text="搜索应用" resource-id="com.android.launcher:id/search_box" class="android.widget.EditText" bounds="[60,120][1020,220]" clickable="true" enabled="true" focused="false" />
            <node index="2" text="" content-desc="设置" resource-id="com.android.launcher:id/btn_settings" class="android.widget.ImageButton" bounds="[900,120][1040,220]" clickable="true" enabled="true" />
            <node index="3" text="微信" resource-id="" class="android.widget.TextView" bounds="[100,400][260,560]" clickable="true" enabled="true" />
          </node>
        </hierarchy>
        """;

    [Fact]
    public void ParseUiAutomatorXml_ExtractsMeaningfulNodesAndCenters()
    {
        var nodes = AndroidRootGuiBackend.ParseUiAutomatorXml(SampleUiXml);
        Assert.Equal(3, nodes.Count);

        Assert.Equal("e1", nodes[0].Id);
        Assert.Equal("EditText", nodes[0].ShortClass);
        Assert.Equal("搜索应用", nodes[0].Text);
        Assert.Equal("search_box", nodes[0].ResourceId);
        Assert.Equal(540, nodes[0].Cx);
        Assert.Equal(170, nodes[0].Cy);

        Assert.Equal("e2", nodes[1].Id);
        Assert.Equal("设置", nodes[1].ContentDesc);
        Assert.Equal(970, nodes[1].Cx);
        Assert.Equal(170, nodes[1].Cy);

        Assert.Equal("e3", nodes[2].Id);
        Assert.Equal("微信", nodes[2].Text);
    }

    [Fact]
    public async Task SnapshotClickTypeKeyScreenshotAndRunSteps_DispatchExpectedAndroidCommands()
    {
        var commands = new List<string>();
        byte[] fakePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];

        var runner = new FakeAndroidShellRunner((file, args, captureBytes) =>
        {
            commands.Add($"{file} {string.Join(' ', args)}");
            if (file == "wm") return new AndroidShellResult(0, "Physical size: 1080x2400\n", "");
            if (file == "dumpsys" && args.Count > 0 && args[0] == "window")
                return new AndroidShellResult(0, "  mCurrentFocus=Window{abc u0 com.android.launcher/.Launcher}\n", "");
            if (file == "uiautomator") return new AndroidShellResult(0, SampleUiXml, "");
            if (file == "screencap") return new AndroidShellResult(0, "", "", fakePng);
            return new AndroidShellResult(0, "", "");
        });

        var backend = new AndroidRootGuiBackend(runner, dumpPath: Path.Combine(Path.GetTempPath(), "nonexistent-cmcp-dump.xml"));
        Assert.True(backend.IsAvailable);
        Assert.Equal("android-root-gui", backend.BackendName);

        // 1. tools/list exposes standard L2-L4 tool names
        var listResp = await backend.HandleMessageAsync(new JsonObject { ["id"] = 1, ["method"] = "tools/list" });
        var tools = listResp!["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("get_screen_snapshot", tools);
        Assert.Contains("click_element", tools);
        Assert.Contains("take_screenshot", tools);
        Assert.Contains("run_steps", tools);

        // 2. get_screen_snapshot
        var snapResp = await backend.HandleMessageAsync(Call(2, "get_screen_snapshot", new JsonObject()));
        string snapText = snapResp!["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("1080x2400", snapText);
        Assert.Contains("com.android.launcher/.Launcher", snapText);
        Assert.Contains("e1 [EditText] \"搜索应用\"", snapText);

        // 3. click_element e2 -> input tap 970 170
        await backend.HandleMessageAsync(Call(3, "click_element", new JsonObject { ["elementId"] = "e2" }));
        Assert.Contains("input tap 970 170", commands);

        // 4. type_into_element e1 with ASCII -> tap + input text + enter
        await backend.HandleMessageAsync(Call(4, "type_into_element", new JsonObject
        {
            ["elementId"] = "e1",
            ["text"] = "hello world",
            ["pressEnter"] = true,
        }));
        Assert.Contains("input tap 540 170", commands);
        Assert.Contains("input text hello%sworld", commands);
        Assert.Contains("input keyevent 66", commands);

        // 5. key_press Back -> input keyevent 4
        await backend.HandleMessageAsync(Call(5, "key_press", new JsonObject { ["key"] = "Back" }));
        Assert.Contains("input keyevent 4", commands);

        // 6. take_screenshot -> MCP image/png content
        var shotResp = await backend.HandleMessageAsync(Call(6, "take_screenshot", new JsonObject()));
        var imgBlock = shotResp!["result"]!["content"]![0]!.AsObject();
        Assert.Equal("image", imgBlock["type"]!.GetValue<string>());
        Assert.Equal("image/png", imgBlock["mimeType"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(fakePng), imgBlock["data"]!.GetValue<string>());

        // 7. run_steps batch
        var stepsResp = await backend.HandleMessageAsync(Call(7, "run_steps", new JsonObject
        {
            ["steps"] = new JsonArray
            {
                new JsonObject { ["action"] = "mouse_click", ["x"] = 100, ["y"] = 200 },
                new JsonObject { ["action"] = "mouse_drag", ["startX"] = 500, ["startY"] = 1500, ["endX"] = 500, ["endY"] = 500, ["durationMs"] = 250 },
                new JsonObject { ["action"] = "key_press", ["key"] = "Home" },
            },
        }));
        string stepsOut = stepsResp!["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("\"ok\":true", stepsOut);
        Assert.Contains("input tap 100 200", commands);
        Assert.Contains("input swipe 500 1500 500 500 250", commands);
        Assert.Contains("input keyevent 3", commands);
    }

    private static JsonObject Call(int id, string toolName, JsonObject args) => new()
    {
        ["id"] = id,
        ["method"] = "tools/call",
        ["params"] = new JsonObject
        {
            ["name"] = toolName,
            ["arguments"] = args,
        },
    };

    private sealed class FakeAndroidShellRunner(Func<string, IReadOnlyList<string>, bool, AndroidShellResult> fn) : IAndroidShellRunner
    {
        public Task<AndroidShellResult> RunAsync(string fileName, IReadOnlyList<string> args, int timeoutMs = 15000, bool captureBytes = false, CancellationToken ct = default)
            => Task.FromResult(fn(fileName, args, captureBytes));
    }
}
