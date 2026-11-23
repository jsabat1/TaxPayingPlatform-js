using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record ConfirmTaxPaymentCompletionCommand(
    Guid InstructionId,
    string ReceiptReference,
    DateTimeOffset ConfirmedAt) : ICommand<TaxPaymentInstructionDto>;

public sealed class ConfirmTaxPaymentCompletionCommandHandler
    : ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public ConfirmTaxPaymentCompletionCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        ConfirmTaxPaymentCompletionCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.ConfirmTaxPaymentCompletion(command.ReceiptReference, command.ConfirmedAt);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}