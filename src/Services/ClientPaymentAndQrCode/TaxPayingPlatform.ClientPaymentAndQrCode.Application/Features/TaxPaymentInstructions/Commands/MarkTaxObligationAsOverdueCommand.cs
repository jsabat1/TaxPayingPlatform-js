using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record MarkTaxObligationAsOverdueCommand(
    Guid InstructionId,
    DateTimeOffset CurrentTime) : ICommand<TaxPaymentInstructionDto>;

internal sealed class MarkTaxObligationAsOverdueCommandHandler
    : ICommandHandler<MarkTaxObligationAsOverdueCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public MarkTaxObligationAsOverdueCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        MarkTaxObligationAsOverdueCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.MarkTaxObligationAsOverdue(command.CurrentTime);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}