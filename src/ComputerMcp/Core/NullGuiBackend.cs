using System.Text.Json.Nodes;

namespace ComputerMcp.Core;

public sealed class NullGuiBackend : IGuiBackend
{
    public const string UnavailableMessage = "GUI backend is unavailable in headless/non-Windows build";

    public bool IsAvailable => false;
    public string BackendName => "headless-null";

    public JsonObject? HandleMessage(JsonObject msg)
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;

        return method switch
        {
            "notifications/initialized" or "notifications/cancelled" => null,
            "ping" => hasId ? Ok(idNode!, new JsonObject()) : null,
            "tools/list" => hasId ? Ok(idNode!, new JsonObject { ["tools"] = new JsonArray() }) : null,
            "resources/list" => hasId ? Ok(idNode!, new JsonObject { ["resources"] = new JsonArray() }) : null,
            "prompts/list" => hasId ? Ok(idNode!, new JsonObject { ["prompts"] = new JsonArray() }) : null,
            "tools/call" => hasId ? Error(idNode!, -32000, UnavailableMessage) : null,
            _ => hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null,
        };
    }

    public Task<JsonObject?> HandleMessageAsync(JsonObject msg) =>
        Task.FromResult(HandleMessage(msg));

    private static JsonObject Ok(JsonNode idNode, JsonObject result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["result"] = result,
    };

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
}
