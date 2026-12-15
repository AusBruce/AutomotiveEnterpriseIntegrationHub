namespace AEIH.Core.Inventory;

public sealed record OemInventoryPayload(
    ReadOnlyMemory<byte> Body,
    DateTimeOffset ObservedAtUtc,
    string? ContentType);

public sealed record OemInventorySnapshot(
    DateTimeOffset ObservedAtUtc,
    IReadOnlyList<OemInventoryRowResult> Rows);

/// <summary>A source row at a zero-based index. A filtered row retains its valid item for diagnostics.</summary>
public sealed record OemInventoryRowResult(
    int Index,
    InventoryItem? Item,
    IReadOnlyList<OemWireError> WireErrors,
    IReadOnlyList<InventoryValidationCode> ValidationErrors,
    bool IsFiltered);

public sealed record OemWireError(string Field, OemWireErrorCode Code);

public enum OemWireErrorCode
{
    MissingRequiredValue,
    InvalidType,
    InvalidNumber,
    InvalidString
}
