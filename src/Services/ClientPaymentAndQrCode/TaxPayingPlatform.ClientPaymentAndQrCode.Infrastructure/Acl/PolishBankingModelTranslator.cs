using System.Globalization;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.ValueObjects;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;

internal sealed class PolishBankingModelTranslator
{
    private const string BankDateFormat = "yyyyMMdd";
    private const string BankConfirmationTimestampFormat = "yyyyMMddHHmmss";

    public PRZELEW_QR_REQ_DTO ToBankRequestDto(TaxPaymentInstruction instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        if (instruction.EncodedQrCode is null)
        {
            throw new QrCodeGenerationFailedException(
                instruction.ObligationAmount,
                instruction.MicroAccountNumber,
                "Cannot translate tax payment instruction to banking gateway DTO before EncodedBankingQrCode is generated.");
        }

        EncodedBankingQrCode qr = instruction.EncodedQrCode;
        string normalizedMicroAccount = qr.MicroAccountNumber
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

        if (normalizedMicroAccount.Length != EncodedBankingQrCode.RequiredMicroAccountLength
            || !normalizedMicroAccount.All(char.IsDigit))
        {
            throw new QrCodeGenerationFailedException(
                qr.Amount,
                qr.MicroAccountNumber,
                "Polish banking gateway requires strictly 26 numeric digits for NRB_MIKRO.");
        }

        return new PRZELEW_QR_REQ_DTO
        {
            NRB_MIKRO = normalizedMicroAccount,
            KWOTA_PLN = qr.Amount.ToString("F2", CultureInfo.InvariantCulture),
            KOD_URZ = qr.TaxAuthorityCode.Trim().ToUpperInvariant(),
            CIAG_QR = qr.Payload,
            DATA_TERM = instruction.PaymentDeadline.UtcDateTime.ToString(BankDateFormat, CultureInfo.InvariantCulture)
        };
    }

    public decimal ParseBankAmount(string kwotaPln)
    {
        if (string.IsNullOrWhiteSpace(kwotaPln)
            || !decimal.TryParse(kwotaPln.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount))
        {
            throw new BankingGatewayIntegrationException(
                $"Polish banking gateway returned an unparseable amount value '{kwotaPln}'.");
        }

        return amount;
    }

    public BankTransferDispatchRef ToDispatchRef(PRZELEW_QR_ODP_DTO response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (string.IsNullOrWhiteSpace(response.NR_REF_BANK))
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned an empty bank reference number (NR_REF_BANK).");
        }

        return new BankTransferDispatchRef(response.NR_REF_BANK);
    }

    public BankTransferReceiptConfirmation ToReceiptConfirmation(
        POTW_ZUS_ODP_DTO response,
        string fallbackReceiptReference)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (!DateTimeOffset.TryParseExact(
                response.DATA_POTW,
                BankConfirmationTimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset confirmedAtUtc))
        {
            throw new BankingGatewayIntegrationException(
                $"Polish banking gateway returned an invalid confirmation timestamp '{response.DATA_POTW}'. Expected format '{BankConfirmationTimestampFormat}'.");
        }

        string receiptReference = !string.IsNullOrWhiteSpace(response.NR_POTW)
            ? response.NR_POTW
            : fallbackReceiptReference;

        if (string.IsNullOrWhiteSpace(receiptReference))
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned an empty receipt confirmation reference (NR_POTW).");
        }

        return new BankTransferReceiptConfirmation(receiptReference, confirmedAtUtc);
    }

    public Exception ToException(int kodBl, TaxPaymentInstruction instruction)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        return kodBl switch
        {
            -11 => new QrCodeGenerationFailedException(
                instruction.ObligationAmount,
                instruction.MicroAccountNumber,
                "Polish banking gateway rejected the QR payload or 26-digit tax micro-account checksum."),
            -22 => new TaxPaymentDeadlineExpiredException(
                instruction.Id,
                instruction.PaymentDeadline,
                DateTimeOffset.UtcNow),
            -33 => new PaymentVerificationFailedException(
                instruction.Id,
                instruction.PaymentReceiptReference,
                "Polish banking gateway rejected the payment receipt or flagged a verification conflict."),
            _ => new BankingGatewayIntegrationException(
                $"Polish banking gateway rejected QR registration for instruction '{instruction.Id}' with error code KOD_BL={kodBl}.")
        };
    }

    public Exception ToReceiptVerificationException(int kodBl, Guid instructionId, string receiptReference) =>
        kodBl switch
        {
            -33 => new PaymentVerificationFailedException(
                instructionId,
                receiptReference,
                "Polish banking gateway rejected the ZUS/US receipt reference or flagged a verification conflict."),
            _ => new BankingGatewayIntegrationException(
                $"Polish banking gateway rejected receipt verification for instruction '{instructionId}' with error code KOD_BL={kodBl}.")
        };
}
