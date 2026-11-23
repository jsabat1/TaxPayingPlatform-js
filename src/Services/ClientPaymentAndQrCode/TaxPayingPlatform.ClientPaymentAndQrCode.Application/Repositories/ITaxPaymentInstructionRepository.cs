using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;

public interface ITaxPaymentInstructionRepository
{
    Task<TaxPaymentInstruction?> GetByIdAsync(Guid instructionId, CancellationToken cancellationToken = default);
    Task<TaxPaymentInstruction?> GetByIdReadOnlyAsync(Guid instructionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TaxPaymentInstruction>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TaxPaymentInstruction>> GetByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task SaveAsync(TaxPaymentInstruction instruction, CancellationToken cancellationToken = default);
    Task DeleteAsync(TaxPaymentInstruction instruction, CancellationToken cancellationToken = default);
}