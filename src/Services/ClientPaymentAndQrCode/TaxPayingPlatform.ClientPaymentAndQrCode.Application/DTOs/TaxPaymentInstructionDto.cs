using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;

public sealed record EncodedBankingQrCodeDto(
    string MicroAccountNumber,
    decimal Amount,
    string Currency,
    string TaxAuthorityCode,
    string Payload,
    DateTimeOffset GeneratedAt);

public sealed record BankTransferAttemptDto(
    Guid AttemptId,
    string BankingApplicationName,
    DateTimeOffset InitiatedAt,
    bool IsConfirmed);

public sealed record TaxPaymentInstructionDto(
    Guid InstructionId,
    Guid ClientId,
    Guid MonthlyTaxSettlementId,
    decimal ObligationAmount,
    string Currency,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    TaxPaymentStatus Status,
    bool IsQrCodeDisplayed,
    EncodedBankingQrCodeDto? EncodedQrCode,
    IReadOnlyList<BankTransferAttemptDto> TransferAttempts,
    string? PaymentReceiptReference,
    DateTimeOffset? ConfirmedAt)
{
    public static TaxPaymentInstructionDto FromDomain(TaxPaymentInstruction instruction) =>
        new(
            instruction.Id,
            instruction.ClientId,
            instruction.MonthlyTaxSettlementId,
            instruction.ObligationAmount,
            instruction.Currency,
            instruction.MicroAccountNumber,
            instruction.TaxAuthorityCode,
            instruction.PaymentDeadline,
            instruction.Status,
            instruction.IsQrCodeDisplayed,
            instruction.EncodedQrCode is null
                ? null
                : new EncodedBankingQrCodeDto(
                    instruction.EncodedQrCode.MicroAccountNumber,
                    instruction.EncodedQrCode.Amount,
                    instruction.EncodedQrCode.Currency,
                    instruction.EncodedQrCode.TaxAuthorityCode,
                    instruction.EncodedQrCode.Payload,
                    instruction.EncodedQrCode.GeneratedAt),
            instruction.TransferAttempts
                .Select(a => new BankTransferAttemptDto(a.Id, a.BankingApplicationName, a.InitiatedAt, a.IsConfirmed))
                .ToList(),
            instruction.PaymentReceiptReference,
            instruction.ConfirmedAt);
}