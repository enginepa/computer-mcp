namespace ComputerMcp.Gui;

internal sealed record AuditEntry(
    string Ts,
    string Tool,
    string? Tier,
    string? OcrStatus,
    string? OcrTrigger,
    string? CaptureMode,
    int? Uia,
    int? Ocr,
    long ElapsedMs,
    bool Ok,
    string? ErrorCode);

/// <summary>
/// No-op stub for migrated GuiServer; unified PulseDesk-compatible auditing is performed by ComputerMcp.Core.AuditLogger.
/// </summary>
internal sealed class AuditLogger
{
    public void Write(AuditEntry _) { }
}
