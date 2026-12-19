using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record GenerateBankingPaymentQrCodeCommand(Guid InstructionId) : ICommand<TaxPaymentInstructionDto>;

internal sealed class GenerateBankingPaymentQrCodeCommandHandler
    : ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;
    private readonly IPolishBankingQrGatewayPort _bankingGatewayPort;

    public GenerateBankingPaymentQrCodeCommandHandler(
        ITaxPaymentInstructionRepository repository,
        IPolishBankingQrGatewayPort bankingGatewayPort)
    {
        _repository = repository;
        _bankingGatewayPort = bankingGatewayPort;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        GenerateBankingPaymentQrCodeCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdAsync(command.InstructionId, cancellationToken)
            ?? throw new TaxPaymentInstructionNotFoundException(command.InstructionId);

        instruction.GenerateBankingPaymentQrCode();

        await _bankingGatewayPort.RegisterQrPaymentInstructionAsync(instruction, cancellationToken);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}