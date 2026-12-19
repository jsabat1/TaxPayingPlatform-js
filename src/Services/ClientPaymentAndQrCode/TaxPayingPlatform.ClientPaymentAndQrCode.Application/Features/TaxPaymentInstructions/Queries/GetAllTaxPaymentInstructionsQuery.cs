using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;

public sealed record GetAllTaxPaymentInstructionsQuery : IQuery<IReadOnlyList<TaxPaymentInstructionDto>>;

internal sealed class GetAllTaxPaymentInstructionsQueryHandler
    : IQueryHandler<GetAllTaxPaymentInstructionsQuery, IReadOnlyList<TaxPaymentInstructionDto>>
{
    private readonly ITaxPaymentInstructionRepository _repository;

    public GetAllTaxPaymentInstructionsQueryHandler(ITaxPaymentInstructionRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<TaxPaymentInstructionDto>> HandleAsync(
        GetAllTaxPaymentInstructionsQuery query,
        CancellationToken cancellationToken = default)
    {
        var instructions = await _repository.GetAllAsync(cancellationToken);
        return instructions.Select(TaxPaymentInstructionDto.FromDomain).ToList();
    }
}