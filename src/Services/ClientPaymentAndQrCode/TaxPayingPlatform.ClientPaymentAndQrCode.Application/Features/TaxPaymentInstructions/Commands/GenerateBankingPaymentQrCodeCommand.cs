using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record GenerateBankingPaymentQrCodeCommand(Guid InstructionId) : ICommand<TaxPaymentInstructionDto>;

public sealed class GenerateBankingPaymentQrCodeCommandHandler
    : ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public GenerateBankingPaymentQrCodeCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        GenerateBankingPaymentQrCodeCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.GenerateBankingPaymentQrCode();

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}