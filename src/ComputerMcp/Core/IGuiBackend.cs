using System.Text.Json.Nodes;

namespace ComputerMcp.Core;

public interface IGuiBackend
{
    bool IsAvailable { get; }
    string BackendName { get; }
    JsonObject? HandleMessage(JsonObject msg);
    Task<JsonObject?> HandleMessageAsync(JsonObject msg);
}
