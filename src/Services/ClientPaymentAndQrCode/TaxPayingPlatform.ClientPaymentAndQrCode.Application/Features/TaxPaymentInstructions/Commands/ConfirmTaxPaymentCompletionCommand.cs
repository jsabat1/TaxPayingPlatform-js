using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record ConfirmTaxPaymentCompletionCommand(
    Guid InstructionId,
    string ReceiptReference,
    DateTimeOffset ConfirmedAt) : ICommand<TaxPaymentInstructionDto>;

internal sealed class ConfirmTaxPaymentCompletionCommandHandler
    : ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;
    private readonly IPolishBankingQrGatewayPort _bankingGatewayPort;

    public ConfirmTaxPaymentCompletionCommandHandler(
        ITaxPaymentInstructionRepository repository,
        IPolishBankingQrGatewayPort bankingGatewayPort)
    {
        _repository = repository;
        _bankingGatewayPort = bankingGatewayPort;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        ConfirmTaxPaymentCompletionCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.ConfirmTaxPaymentCompletion(command.ReceiptReference, command.ConfirmedAt);

        await _bankingGatewayPort.VerifyTransferReceiptAsync(
            instruction.Id,
            instruction.PaymentReceiptReference!,
            cancellationToken);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}