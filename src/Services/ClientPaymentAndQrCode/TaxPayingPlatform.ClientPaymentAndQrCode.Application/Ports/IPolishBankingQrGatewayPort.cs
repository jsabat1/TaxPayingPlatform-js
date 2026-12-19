using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;

public sealed record BankTransferDispatchRef(string BankReferenceNumber)
{
    public string BankReferenceNumber { get; } = !string.IsNullOrWhiteSpace(BankReferenceNumber)
        ? BankReferenceNumber.Trim()
        : throw new ArgumentException("Bank transfer dispatch reference cannot be empty.", nameof(BankReferenceNumber));
}

public sealed record BankTransferReceiptConfirmation(string ReceiptReference, DateTimeOffset ConfirmedAtUtc)
{
    public string ReceiptReference { get; } = !string.IsNullOrWhiteSpace(ReceiptReference)
        ? ReceiptReference.Trim()
        : throw new ArgumentException("Receipt reference cannot be empty.", nameof(ReceiptReference));
}

public sealed class BankingGatewayIntegrationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public interface IPolishBankingQrGatewayPort
{
    Task<BankTransferDispatchRef> RegisterQrPaymentInstructionAsync(
        TaxPaymentInstruction instruction,
        CancellationToken cancellationToken = default);

    Task<BankTransferReceiptConfirmation> VerifyTransferReceiptAsync(
        Guid instructionId,
        string receiptReference,
        CancellationToken cancellationToken = default);
}
