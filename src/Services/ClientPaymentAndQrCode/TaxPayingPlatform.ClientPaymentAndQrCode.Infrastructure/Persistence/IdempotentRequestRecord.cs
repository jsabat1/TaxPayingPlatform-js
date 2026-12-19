namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence;

internal sealed class IdempotentRequestRecord
{
    public Guid IdempotencyKey { get; set; }
    public string RequestPath { get; set; } = string.Empty;
    public string RequestPayloadHash { get; set; } = string.Empty;
    public string Status { get; set; } = "Completed";
    public int ResponseStatusCode { get; set; }
    public string? ResponseLocation { get; set; }
    public string ResponseBodyJson { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
