using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;

public sealed record CreateTaxPaymentInstructionCommand(
    Guid ClientId,
    Guid MonthlyTaxSettlementId,
    decimal ObligationAmount,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    string Currency = "PLN") : ICommand<TaxPaymentInstructionDto>;

internal sealed class CreateTaxPaymentInstructionCommandHandler
    : ICommandHandler<CreateTaxPaymentInstructionCommand, TaxPaymentInstructionDto>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public CreateTaxPaymentInstructionCommandHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto> HandleAsync(
        CreateTaxPaymentInstructionCommand command,
        CancellationToken cancellationToken = default)
    {
        var instruction = new TaxPaymentInstruction(
            command.ClientId,
            command.MonthlyTaxSettlementId,
            command.ObligationAmount,
            command.MicroAccountNumber,
            command.TaxAuthorityCode,
            command.PaymentDeadline,
            command.Currency);

        await _repository.SaveAsync(instruction, cancellationToken);
        return TaxPaymentInstructionDto.FromDomain(instruction);
    }
}