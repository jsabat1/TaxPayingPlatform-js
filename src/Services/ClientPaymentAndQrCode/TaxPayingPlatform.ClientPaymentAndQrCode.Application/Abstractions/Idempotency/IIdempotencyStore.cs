using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Idempotency;

public sealed record StoredIdempotentResponse(
    string RequestPayloadHash,
    int StatusCode,
    string ResponseBodyJson,
    string? ResponseLocation);

public sealed class IdempotencyConflictException : DomainException
{
    public Guid IdempotencyKey { get; }

    public IdempotencyConflictException(Guid idempotencyKey)
        : base(
            "payment_instruction.idempotency_conflict",
            $"Idempotency-Key '{idempotencyKey}' was already used with different request parameters.")
    {
        IdempotencyKey = idempotencyKey;
    }
}

public interface IIdempotencyStore
{
    Task<StoredIdempotentResponse?> FindAsync(
        Guid idempotencyKey,
        string requestPath,
        CancellationToken cancellationToken = default);

    Task<TResult> ExecuteAtomicallyAsync<TResult>(
        Guid idempotencyKey,
        string requestPath,
        string payloadHash,
        Func<CancellationToken, Task<(TResult Result, int StatusCode, string ResponseBodyJson, string? ResponseLocation)>> action,
        CancellationToken cancellationToken = default);
}
