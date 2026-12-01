namespace EmCoreInventory.Api.Data;

public sealed class EntraAccount
{
    public string UserId { get; init; } = "";
    public string Subject { get; set; } = "";
}

public sealed class EntraFlow
{
    public string IdHash { get; init; } = "";
    public string Challenge { get; init; } = "";
    public bool Native { get; init; }
    public string? ActorSessionHash { get; init; }
    public string? ServiceId { get; init; }
    public string? OperationHash { get; init; }
    public string? Subject { get; set; }
    public string? CodeHash { get; set; }
    public long ExpiresAt { get; set; }
}
