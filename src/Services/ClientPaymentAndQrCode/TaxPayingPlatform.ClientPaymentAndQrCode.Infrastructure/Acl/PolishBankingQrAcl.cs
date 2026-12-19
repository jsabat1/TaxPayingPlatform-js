using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;

internal sealed class PolishBankingQrAcl : IPolishBankingQrGatewayPort
{
    private readonly PolishBankingHttpAdapter _adapter;
    private readonly PolishBankingModelTranslator _translator;

    public PolishBankingQrAcl(
        PolishBankingHttpAdapter adapter,
        PolishBankingModelTranslator translator)
    {
        _adapter = adapter;
        _translator = translator;
    }

    public async Task<BankTransferDispatchRef> RegisterQrPaymentInstructionAsync(
        TaxPaymentInstruction instruction,
        CancellationToken cancellationToken = default)
    {
        PRZELEW_QR_REQ_DTO requestDto = _translator.ToBankRequestDto(instruction);
        PRZELEW_QR_ODP_DTO responseDto = await _adapter.WyslijZlecenieQrAsync(requestDto, cancellationToken);

        if (responseDto.KOD_BL != 0)
        {
            throw _translator.ToException(responseDto.KOD_BL, instruction);
        }

        return _translator.ToDispatchRef(responseDto);
    }

    public async Task<BankTransferReceiptConfirmation> VerifyTransferReceiptAsync(
        Guid instructionId,
        string receiptReference,
        CancellationToken cancellationToken = default)
    {
        POTW_ZUS_ODP_DTO responseDto = await _adapter.ZweryfikujPotwierdzenieAsync(
            instructionId,
            receiptReference,
            cancellationToken);

        if (responseDto.KOD_BL != 0)
        {
            throw _translator.ToReceiptVerificationException(responseDto.KOD_BL, instructionId, receiptReference);
        }

        return _translator.ToReceiptConfirmation(responseDto, receiptReference);
    }
}
