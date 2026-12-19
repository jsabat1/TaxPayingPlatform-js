using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateTaxPaymentInstructionRequest : IValidatableObject
{
    [Required]
    public Guid ClientId { get; init; }

    [Required]
    public Guid MonthlyTaxSettlementId { get; init; }

    [Range(0.01, 10_000_000.00, ErrorMessage = "ObligationAmount must be between 0.01 and 10000000.00.")]
    public decimal ObligationAmount { get; init; }

    [Required]
    [RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must match ISO-4217 pattern ^[A-Z]{{3}}$.")]
    public string Currency { get; init; } = string.Empty;

    [Required]
    [RegularExpression("^[0-9]{26}$", ErrorMessage = "MicroAccountNumber must consist of exactly 26 digits matching ^[0-9]{{26}}$.")]
    public string MicroAccountNumber { get; init; } = string.Empty;

    [Required]
    [RegularExpression("^[A-Z0-9-]{2,16}$", ErrorMessage = "TaxAuthorityCode must match ^[A-Z0-9-]{{2,16}}$.")]
    public string TaxAuthorityCode { get; init; } = string.Empty;

    [Required]
    public DateTimeOffset PaymentDeadline { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ClientId == Guid.Empty)
        {
            yield return new ValidationResult("ClientId must be a non-empty UUID.", [nameof(ClientId)]);
        }

        if (MonthlyTaxSettlementId == Guid.Empty)
        {
            yield return new ValidationResult("MonthlyTaxSettlementId must be a non-empty UUID.", [nameof(MonthlyTaxSettlementId)]);
        }

        if (PaymentDeadline == default)
        {
            yield return new ValidationResult("PaymentDeadline is required.", [nameof(PaymentDeadline)]);
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InitiateBankTransferRequest
{
    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string BankingApplicationName { get; init; } = string.Empty;

    public DateTimeOffset? InitiatedAt { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmTaxPaymentRequest
{
    [Required]
    [StringLength(100, MinimumLength = 5)]
    public string ReceiptReference { get; init; } = string.Empty;

    public DateTimeOffset? ConfirmedAt { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MarkOverdueRequest
{
    public DateTimeOffset? CurrentTime { get; init; }
}
