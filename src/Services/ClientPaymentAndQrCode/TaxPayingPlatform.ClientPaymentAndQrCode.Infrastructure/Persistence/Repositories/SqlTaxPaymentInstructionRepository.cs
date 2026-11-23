using Microsoft.EntityFrameworkCore;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Repositories;

internal sealed class SqlTaxPaymentInstructionRepository : ITaxPaymentInstructionRepository
{
    private readonly ClientPaymentDbContext _dbContext;

    public SqlTaxPaymentInstructionRepository(ClientPaymentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<TaxPaymentInstruction?> GetByIdAsync(Guid instructionId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TaxPaymentInstructions
            .Include(x => x.TransferAttempts)
            .FirstOrDefaultAsync(x => x.Id == instructionId, cancellationToken);
    }

    public async Task<TaxPaymentInstruction?> GetByIdReadOnlyAsync(Guid instructionId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TaxPaymentInstructions
            .AsNoTracking()
            .Include(x => x.TransferAttempts)
            .FirstOrDefaultAsync(x => x.Id == instructionId, cancellationToken);
    }

    public async Task<IReadOnlyList<TaxPaymentInstruction>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _dbContext.TaxPaymentInstructions
            .AsNoTracking()
            .Include(x => x.TransferAttempts)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TaxPaymentInstruction>> GetByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TaxPaymentInstructions
            .AsNoTracking()
            .Include(x => x.TransferAttempts)
            .Where(x => x.ClientId == clientId)
            .ToListAsync(cancellationToken);
    }

    public async Task SaveAsync(TaxPaymentInstruction instruction, CancellationToken cancellationToken = default)
    {
        if (_dbContext.Entry(instruction).State == EntityState.Detached)
        {
            await _dbContext.TaxPaymentInstructions.AddAsync(instruction, cancellationToken);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(TaxPaymentInstruction instruction, CancellationToken cancellationToken = default)
    {
        _dbContext.TaxPaymentInstructions.Remove(instruction);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}