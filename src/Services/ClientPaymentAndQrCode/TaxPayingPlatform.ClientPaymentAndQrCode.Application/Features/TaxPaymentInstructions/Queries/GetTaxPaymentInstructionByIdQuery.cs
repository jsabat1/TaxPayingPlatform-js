using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;

public sealed record GetTaxPaymentInstructionByIdQuery(Guid InstructionId) : IQuery<TaxPaymentInstructionDto?>;

internal sealed class GetTaxPaymentInstructionByIdQueryHandler
    : IQueryHandler<GetTaxPaymentInstructionByIdQuery, TaxPaymentInstructionDto?>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public GetTaxPaymentInstructionByIdQueryHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<TaxPaymentInstructionDto?> HandleAsync(
        GetTaxPaymentInstructionByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        var instruction = await _repository.GetByIdReadOnlyAsync(query.InstructionId, cancellationToken);
        return instruction is null ? null : TaxPaymentInstructionDto.FromDomain(instruction);
    }
}