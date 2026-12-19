using Microsoft.EntityFrameworkCore;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Idempotency;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Repositories;

internal sealed class SqlIdempotencyStore : IIdempotencyStore
{
    private readonly ClientPaymentDbContext _dbContext;

    public SqlIdempotencyStore(ClientPaymentDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<StoredIdempotentResponse?> FindAsync(
        Guid idempotencyKey,
        string requestPath,
        CancellationToken cancellationToken = default)
    {
        IdempotentRequestRecord? record = await _dbContext.IdempotentRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.IdempotencyKey == idempotencyKey && r.RequestPath == requestPath,
                cancellationToken);

        return record is null
            ? null
            : new StoredIdempotentResponse(
                record.RequestPayloadHash,
                record.ResponseStatusCode,
                record.ResponseBodyJson,
                record.ResponseLocation);
    }

    public async Task<TResult> ExecuteAtomicallyAsync<TResult>(
        Guid idempotencyKey,
        string requestPath,
        string payloadHash,
        Func<CancellationToken, Task<(TResult Result, int StatusCode, string ResponseBodyJson, string? ResponseLocation)>> action,
        CancellationToken cancellationToken = default)
    {
        if (_dbContext.Database.IsRelational())
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var (result, statusCode, responseBodyJson, responseLocation) = await action(cancellationToken);

                await AddRecordAsync(
                    idempotencyKey,
                    requestPath,
                    payloadHash,
                    statusCode,
                    responseBodyJson,
                    responseLocation,
                    cancellationToken);

                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                return result;
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        }

        var (nonRelationalResult, nonRelationalStatusCode, nonRelationalBody, nonRelationalLocation) =
            await action(cancellationToken);

        await AddRecordAsync(
            idempotencyKey,
            requestPath,
            payloadHash,
            nonRelationalStatusCode,
            nonRelationalBody,
            nonRelationalLocation,
            cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        return nonRelationalResult;
    }

    private async Task AddRecordAsync(
        Guid idempotencyKey,
        string requestPath,
        string payloadHash,
        int statusCode,
        string responseBodyJson,
        string? responseLocation,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await _dbContext.IdempotentRequests.AddAsync(new IdempotentRequestRecord
        {
            IdempotencyKey = idempotencyKey,
            RequestPath = requestPath,
            RequestPayloadHash = payloadHash,
            Status = "Completed",
            ResponseStatusCode = statusCode,
            ResponseLocation = responseLocation,
            ResponseBodyJson = responseBodyJson,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddHours(24)
        }, cancellationToken);
    }
}
