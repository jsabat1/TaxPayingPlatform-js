using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record InitiateBankTransferViaQrCodeCommand(
    Guid InstructionId,
    string BankingApplicationName,
    DateTimeOffset InitiatedAt) : ICommand<TaxPaymentInstructionDto>;

internal sealed class InitiateBankTransferViaQrCodeCommandHandler
    : ICommandHandler<InitiateBankTransferViaQrCodeCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public InitiateBankTransferViaQrCodeCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        InitiateBankTransferViaQrCodeCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.DisplayTaxPaymentQrCode();
        instruction.InitiateBankTransferViaQrCode(command.BankingApplicationName, command.InitiatedAt);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}