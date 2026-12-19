using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Idempotency;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.Contracts;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.Controllers;

[ApiController]
[Route("api/v1/tax-payment-instructions")]
public sealed class TaxPaymentInstructionsController : ControllerBase
{
    private static readonly JsonSerializerOptions IdempotencyJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IIdempotencyStore _idempotencyStore;

    public TaxPaymentInstructionsController(IIdempotencyStore idempotencyStore)
    {
        _idempotencyStore = idempotencyStore;
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<TaxPaymentInstructionDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<ActionResult<IReadOnlyList<TaxPaymentInstructionDto>>> GetAll(
        [FromServices] IQueryHandler<GetAllTaxPaymentInstructionsQuery, IReadOnlyList<TaxPaymentInstructionDto>> handler,
        CancellationToken cancellationToken)
    {
        var instructions = await handler.HandleAsync(new GetAllTaxPaymentInstructionsQuery(), cancellationToken);
        return Ok(instructions);
    }

    [HttpGet("{instructionId:guid}", Name = "getTaxPaymentInstructionStatus")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> GetInstruction(
        [FromRoute] Guid instructionId,
        [FromServices] IQueryHandler<GetTaxPaymentInstructionByIdQuery, TaxPaymentInstructionDto?> handler,
        CancellationToken cancellationToken)
    {
        var instruction = await handler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(instructionId), cancellationToken);
        if (instruction is null)
        {
            return CreateProblem(
                StatusCodes.Status404NotFound,
                "Tax Payment Instruction Not Found",
                $"Tax payment instruction '{instructionId}' was not found.",
                "payment_instruction.not_found");
        }

        return Ok(instruction);
    }

    [HttpGet("client/{clientId:guid}")]
    [ProducesResponseType<IReadOnlyList<TaxPaymentInstructionDto>>(StatusCodes.Status200OK, "application/json")]
    public async Task<ActionResult<IReadOnlyList<TaxPaymentInstructionDto>>> GetByClient(
        [FromRoute] Guid clientId,
        [FromServices] IQueryHandler<GetTaxPaymentInstructionsByClientIdQuery, IReadOnlyList<TaxPaymentInstructionDto>> handler,
        CancellationToken cancellationToken)
    {
        var instructions = await handler.HandleAsync(new GetTaxPaymentInstructionsByClientIdQuery(clientId), cancellationToken);
        return Ok(instructions);
    }

    [HttpPost(Name = "createTaxPaymentInstruction")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> CreateInstruction(
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromBody] CreateTaxPaymentInstructionRequest request,
        [FromServices] ICommandHandler<CreateTaxPaymentInstructionCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is null || idempotencyKey == Guid.Empty)
        {
            return CreateMissingIdempotencyKeyProblem();
        }

        const string path = "/api/v1/tax-payment-instructions";
        string payloadHash = ComputePayloadHash(request);

        IActionResult? replayedOrConflict = await TryReplayOrRejectIdempotentAsync<TaxPaymentInstructionDto>(
            idempotencyKey.Value, path, payloadHash, cancellationToken);
        if (replayedOrConflict is not null)
        {
            return replayedOrConflict;
        }

        try
        {
            var command = new CreateTaxPaymentInstructionCommand(
                request.ClientId,
                request.MonthlyTaxSettlementId,
                request.ObligationAmount,
                request.MicroAccountNumber,
                request.TaxAuthorityCode,
                request.PaymentDeadline,
                request.Currency);

            TaxPaymentInstructionDto created = await _idempotencyStore.ExecuteAtomicallyAsync(
                idempotencyKey.Value,
                path,
                payloadHash,
                async ct =>
                {
                    TaxPaymentInstructionDto dto = await handler.HandleAsync(command, ct);
                    string location = $"/api/v1/tax-payment-instructions/{dto.InstructionId}";
                    string json = JsonSerializer.Serialize(dto, IdempotencyJsonOptions);
                    return (dto, StatusCodes.Status201Created, json, (string?)location);
                },
                cancellationToken);

            return Created($"/api/v1/tax-payment-instructions/{created.InstructionId}", created);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (ArgumentException ex)
        {
            return CreateProblem(
                StatusCodes.Status400BadRequest,
                "Contract input data validation error",
                ex.Message,
                "payment_instruction.validation_failed");
        }
    }

    [HttpPost("{instructionId:guid}/qr-codes", Name = "generateBankingPaymentQrCode")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GenerateBankingPaymentQrCode(
        [FromRoute] Guid instructionId,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromServices] ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is null || idempotencyKey == Guid.Empty)
        {
            return CreateMissingIdempotencyKeyProblem();
        }

        string path = $"/api/v1/tax-payment-instructions/{instructionId}/qr-codes";
        string payloadHash = ComputePayloadHash(new { instructionId });

        IActionResult? replayedOrConflict = await TryReplayOrRejectIdempotentAsync<TaxPaymentInstructionDto>(
            idempotencyKey.Value, path, payloadHash, cancellationToken);
        if (replayedOrConflict is not null)
        {
            return replayedOrConflict;
        }

        try
        {
            TaxPaymentInstructionDto updated = await _idempotencyStore.ExecuteAtomicallyAsync(
                idempotencyKey.Value,
                path,
                payloadHash,
                async ct =>
                {
                    TaxPaymentInstructionDto dto = await handler.HandleAsync(
                        new GenerateBankingPaymentQrCodeCommand(instructionId), ct);
                    string json = JsonSerializer.Serialize(dto, IdempotencyJsonOptions);
                    return (dto, StatusCodes.Status200OK, json, (string?)null);
                },
                cancellationToken);

            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (BankingGatewayIntegrationException ex)
        {
            return CreateProblem(
                StatusCodes.Status503ServiceUnavailable,
                "External Banking Gateway Unavailable",
                ex.Message,
                "banking_gateway.unavailable");
        }
    }

    [HttpPost("{instructionId:guid}/bank-transfers", Name = "initiateBankTransferViaQrCode")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> InitiateBankTransferViaQrCode(
        [FromRoute] Guid instructionId,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromBody] InitiateBankTransferRequest request,
        [FromServices] ICommandHandler<InitiateBankTransferViaQrCodeCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is null || idempotencyKey == Guid.Empty)
        {
            return CreateMissingIdempotencyKeyProblem();
        }

        string path = $"/api/v1/tax-payment-instructions/{instructionId}/bank-transfers";
        string payloadHash = ComputePayloadHash(request);

        IActionResult? replayedOrConflict = await TryReplayOrRejectIdempotentAsync<TaxPaymentInstructionDto>(
            idempotencyKey.Value, path, payloadHash, cancellationToken);
        if (replayedOrConflict is not null)
        {
            return replayedOrConflict;
        }

        try
        {
            var command = new InitiateBankTransferViaQrCodeCommand(
                instructionId,
                request.BankingApplicationName,
                request.InitiatedAt ?? DateTimeOffset.UtcNow);

            TaxPaymentInstructionDto updated = await _idempotencyStore.ExecuteAtomicallyAsync(
                idempotencyKey.Value,
                path,
                payloadHash,
                async ct =>
                {
                    TaxPaymentInstructionDto dto = await handler.HandleAsync(command, ct);
                    string json = JsonSerializer.Serialize(dto, IdempotencyJsonOptions);
                    return (dto, StatusCodes.Status200OK, json, (string?)null);
                },
                cancellationToken);

            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (ArgumentException ex)
        {
            return CreateProblem(
                StatusCodes.Status400BadRequest,
                "Contract input data validation error",
                ex.Message,
                "payment_instruction.validation_failed");
        }
    }

    [HttpPost("{instructionId:guid}/payment-confirmations", Name = "confirmTaxPaymentCompletion")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> ConfirmTaxPaymentCompletion(
        [FromRoute] Guid instructionId,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromBody] ConfirmTaxPaymentRequest request,
        [FromServices] ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is null || idempotencyKey == Guid.Empty)
        {
            return CreateMissingIdempotencyKeyProblem();
        }

        string path = $"/api/v1/tax-payment-instructions/{instructionId}/payment-confirmations";
        string payloadHash = ComputePayloadHash(request);

        IActionResult? replayedOrConflict = await TryReplayOrRejectIdempotentAsync<TaxPaymentInstructionDto>(
            idempotencyKey.Value, path, payloadHash, cancellationToken);
        if (replayedOrConflict is not null)
        {
            return replayedOrConflict;
        }

        try
        {
            var command = new ConfirmTaxPaymentCompletionCommand(
                instructionId,
                request.ReceiptReference,
                request.ConfirmedAt ?? DateTimeOffset.UtcNow);

            TaxPaymentInstructionDto updated = await _idempotencyStore.ExecuteAtomicallyAsync(
                idempotencyKey.Value,
                path,
                payloadHash,
                async ct =>
                {
                    TaxPaymentInstructionDto dto = await handler.HandleAsync(command, ct);
                    string json = JsonSerializer.Serialize(dto, IdempotencyJsonOptions);
                    return (dto, StatusCodes.Status200OK, json, (string?)null);
                },
                cancellationToken);

            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (BankingGatewayIntegrationException ex)
        {
            return CreateProblem(
                StatusCodes.Status503ServiceUnavailable,
                "External Banking Gateway Unavailable",
                ex.Message,
                "banking_gateway.unavailable");
        }
    }

    [HttpPost("{instructionId:guid}/overdue-markings", Name = "markTaxObligationAsOverdue")]
    [ProducesResponseType<TaxPaymentInstructionDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> MarkTaxObligationAsOverdue(
        [FromRoute] Guid instructionId,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromBody] MarkOverdueRequest request,
        [FromServices] ICommandHandler<MarkTaxObligationAsOverdueCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        if (idempotencyKey is null || idempotencyKey == Guid.Empty)
        {
            return CreateMissingIdempotencyKeyProblem();
        }

        string path = $"/api/v1/tax-payment-instructions/{instructionId}/overdue-markings";
        string payloadHash = ComputePayloadHash(request);

        IActionResult? replayedOrConflict = await TryReplayOrRejectIdempotentAsync<TaxPaymentInstructionDto>(
            idempotencyKey.Value, path, payloadHash, cancellationToken);
        if (replayedOrConflict is not null)
        {
            return replayedOrConflict;
        }

        try
        {
            var command = new MarkTaxObligationAsOverdueCommand(
                instructionId,
                request.CurrentTime ?? DateTimeOffset.UtcNow);

            TaxPaymentInstructionDto updated = await _idempotencyStore.ExecuteAtomicallyAsync(
                idempotencyKey.Value,
                path,
                payloadHash,
                async ct =>
                {
                    TaxPaymentInstructionDto dto = await handler.HandleAsync(command, ct);
                    string json = JsonSerializer.Serialize(dto, IdempotencyJsonOptions);
                    return (dto, StatusCodes.Status200OK, json, (string?)null);
                },
                cancellationToken);

            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
    }

    [HttpDelete("{instructionId:guid}", Name = "deleteTaxPaymentInstruction")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<IActionResult> DeleteInstruction(
        [FromRoute] Guid instructionId,
        [FromServices] ICommandHandler<DeleteTaxPaymentInstructionCommand, bool> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            bool deleted = await handler.HandleAsync(new DeleteTaxPaymentInstructionCommand(instructionId), cancellationToken);
            if (!deleted)
            {
                return CreateProblem(
                    StatusCodes.Status404NotFound,
                    "Tax Payment Instruction Not Found",
                    $"Tax payment instruction '{instructionId}' was not found.",
                    "payment_instruction.not_found");
            }

            return NoContent();
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
    }

    private async Task<IActionResult?> TryReplayOrRejectIdempotentAsync<TResponse>(
        Guid idempotencyKey,
        string requestPath,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        StoredIdempotentResponse? existing = await _idempotencyStore.FindAsync(idempotencyKey, requestPath, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (!string.Equals(existing.RequestPayloadHash, payloadHash, StringComparison.Ordinal))
        {
            var conflict = new IdempotencyConflictException(idempotencyKey);
            return CreateProblem(
                StatusCodes.Status409Conflict,
                "Idempotency Key Conflict",
                conflict.Message,
                conflict.Code);
        }

        Response.Headers["Idempotent-Replayed"] = "true";
        if (!string.IsNullOrWhiteSpace(existing.ResponseLocation))
        {
            Response.Headers.Location = existing.ResponseLocation;
        }

        TResponse replayed = JsonSerializer.Deserialize<TResponse>(existing.ResponseBodyJson, IdempotencyJsonOptions)!;
        return StatusCode(existing.StatusCode, replayed);
    }

    private ObjectResult CreateMissingIdempotencyKeyProblem() =>
        CreateProblem(
            StatusCodes.Status400BadRequest,
            "Missing Idempotency-Key",
            "Header 'Idempotency-Key' with a valid non-empty UUID is required.",
            "payment_instruction.missing_idempotency_key");

    private ObjectResult MapDomainException(DomainException ex) => ex switch
    {
        TaxPaymentInstructionNotFoundException => CreateProblem(
            StatusCodes.Status404NotFound,
            "Tax Payment Instruction Not Found",
            ex.Message,
            ex.Code),
        QrCodeGenerationFailedException qrEx => CreateProblem(
            StatusCodes.Status400BadRequest,
            "QR Code Generation Failed",
            qrEx.Message,
            qrEx.Code,
            extensions =>
            {
                extensions["attemptedAmount"] = qrEx.AttemptedAmount;
                extensions["attemptedMicroAccount"] = qrEx.AttemptedMicroAccount;
            }),
        TaxPaymentDeadlineExpiredException deadlineEx => CreateProblem(
            StatusCodes.Status422UnprocessableEntity,
            "Tax Payment Deadline Expired",
            deadlineEx.Message,
            deadlineEx.Code,
            extensions =>
            {
                extensions["instructionId"] = deadlineEx.InstructionId;
                extensions["paymentDeadline"] = deadlineEx.PaymentDeadline;
                extensions["attemptedAt"] = deadlineEx.AttemptedAt;
            }),
        PaymentVerificationFailedException verifyEx => CreateProblem(
            StatusCodes.Status422UnprocessableEntity,
            "Payment Verification Failed",
            verifyEx.Message,
            verifyEx.Code,
            extensions =>
            {
                extensions["instructionId"] = verifyEx.InstructionId;
                extensions["attemptedReceiptReference"] = verifyEx.AttemptedReceiptReference;
            }),
        IdempotencyConflictException => CreateProblem(
            StatusCodes.Status409Conflict,
            "Idempotency Key Conflict",
            ex.Message,
            ex.Code),
        _ => CreateProblem(
            StatusCodes.Status422UnprocessableEntity,
            "Business Rule Violation",
            ex.Message,
            ex.Code)
    };

    private ObjectResult CreateProblem(
        int statusCode,
        string title,
        string detail,
        string errorCode,
        Action<IDictionary<string, object?>>? enrich = null)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://taxpayingplatform.local/errors/{errorCode}",
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = HttpContext.Request.Path
        };
        problem.Extensions["errorCode"] = errorCode;
        enrich?.Invoke(problem.Extensions);

        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }

    private static string ComputePayloadHash<T>(T payload)
    {
        string canonicalJson = JsonSerializer.Serialize(payload, IdempotencyJsonOptions);
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
