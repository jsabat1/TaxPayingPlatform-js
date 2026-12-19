using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record DeleteTaxPaymentInstructionCommand(Guid InstructionId) : ICommand<bool>;

internal sealed class DeleteTaxPaymentInstructionCommandHandler
    : ICommandHandler<DeleteTaxPaymentInstructionCommand, bool>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public DeleteTaxPaymentInstructionCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<bool> HandleAsync(
        DeleteTaxPaymentInstructionCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken);
        if (instruction is null)
        {
            return false;
        }

        instruction.EnsureCanBeDeleted();

        await _repository.DeleteAsync(instruction, cancellationToken);
        return true;
    }
}