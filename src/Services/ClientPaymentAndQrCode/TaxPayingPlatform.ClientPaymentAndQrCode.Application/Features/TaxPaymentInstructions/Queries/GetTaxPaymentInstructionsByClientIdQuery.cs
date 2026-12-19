using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;

public sealed record GetTaxPaymentInstructionsByClientIdQuery(Guid ClientId)
    : IQuery<IReadOnlyList<TaxPaymentInstructionDto>>;

internal sealed class GetTaxPaymentInstructionsByClientIdQueryHandler
    : IQueryHandler<GetTaxPaymentInstructionsByClientIdQuery, IReadOnlyList<TaxPaymentInstructionDto>>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public GetTaxPaymentInstructionsByClientIdQueryHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<TaxPaymentInstructionDto>> HandleAsync(
        GetTaxPaymentInstructionsByClientIdQuery query,
        CancellationToken cancellationToken = default)
    {
        var instructions = await _repository.GetByClientIdAsync(query.ClientId, cancellationToken);
        return instructions.Select(TaxPaymentInstructionDto.FromDomain).ToList();
    }
}