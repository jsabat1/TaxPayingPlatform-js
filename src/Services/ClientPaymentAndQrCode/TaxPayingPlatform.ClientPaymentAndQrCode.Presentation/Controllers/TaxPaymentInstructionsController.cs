using Microsoft.AspNetCore.Mvc;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Abstractions.Messaging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.Contracts;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Presentation.Controllers;

[ApiController]
[Route("api/tax-payment-instructions")]
public sealed class TaxPaymentInstructionsController : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TaxPaymentInstructionDto>>> GetAll(
        [FromServices] IQueryHandler<GetAllTaxPaymentInstructionsQuery, IReadOnlyList<TaxPaymentInstructionDto>> handler,
        CancellationToken cancellationToken)
    {
        var instructions = await handler.HandleAsync(new GetAllTaxPaymentInstructionsQuery(), cancellationToken);
        return Ok(instructions);
    }

    [HttpGet("{instructionId:guid}")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> GetInstruction(
        Guid instructionId,
        [FromServices] IQueryHandler<GetTaxPaymentInstructionByIdQuery, TaxPaymentInstructionDto?> handler,
        CancellationToken cancellationToken)
    {
        var instruction = await handler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(instructionId), cancellationToken);
        if (instruction is null)
        {
            return NotFound(new
            {
                code = "payment_instruction.not_found",
                message = $"Tax payment instruction '{instructionId}' was not found."
            });
        }

        return Ok(instruction);
    }

    [HttpGet("client/{clientId:guid}")]
    public async Task<ActionResult<IReadOnlyList<TaxPaymentInstructionDto>>> GetByClient(
        Guid clientId,
        [FromServices] IQueryHandler<GetTaxPaymentInstructionsByClientIdQuery, IReadOnlyList<TaxPaymentInstructionDto>> handler,
        CancellationToken cancellationToken)
    {
        var instructions = await handler.HandleAsync(new GetTaxPaymentInstructionsByClientIdQuery(clientId), cancellationToken);
        return Ok(instructions);
    }

    [HttpPost]
    public async Task<ActionResult<TaxPaymentInstructionDto>> CreateInstruction(
        [FromBody] CreateTaxPaymentInstructionRequest request,
        [FromServices] ICommandHandler<CreateTaxPaymentInstructionCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            var command = new CreateTaxPaymentInstructionCommand(
                request.ClientId,
                request.MonthlyTaxSettlementId,
                request.ObligationAmount,
                request.MicroAccountNumber,
                request.TaxAuthorityCode,
                request.PaymentDeadline);

            var created = await handler.HandleAsync(command, cancellationToken);

            return CreatedAtAction(
                nameof(GetInstruction),
                new { instructionId = created.InstructionId },
                created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { code = "validation.invalid_argument", message = ex.Message });
        }
    }

    [HttpPost("{instructionId:guid}/qr-code")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> GenerateBankingPaymentQrCode(
        Guid instructionId,
        [FromServices] ICommandHandler<GenerateBankingPaymentQrCodeCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            var updated = await handler.HandleAsync(new GenerateBankingPaymentQrCodeCommand(instructionId), cancellationToken);
            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (BankingGatewayIntegrationException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                code = "banking_gateway.unavailable",
                message = ex.Message
            });
        }
    }

    [HttpPost("{instructionId:guid}/initiate-transfer")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> InitiateBankTransferViaQrCode(
        Guid instructionId,
        [FromBody] InitiateBankTransferRequest request,
        [FromServices] ICommandHandler<InitiateBankTransferViaQrCodeCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            var command = new InitiateBankTransferViaQrCodeCommand(
                instructionId,
                request.BankingApplicationName,
                request.InitiatedAt ?? DateTimeOffset.UtcNow);

            var updated = await handler.HandleAsync(command, cancellationToken);
            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { code = "validation.invalid_argument", message = ex.Message });
        }
    }

    [HttpPost("{instructionId:guid}/confirm-payment")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> ConfirmTaxPaymentCompletion(
        Guid instructionId,
        [FromBody] ConfirmTaxPaymentRequest request,
        [FromServices] ICommandHandler<ConfirmTaxPaymentCompletionCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            var command = new ConfirmTaxPaymentCompletionCommand(
                instructionId,
                request.ReceiptReference,
                request.ConfirmedAt ?? DateTimeOffset.UtcNow);

            var updated = await handler.HandleAsync(command, cancellationToken);
            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
        catch (BankingGatewayIntegrationException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                code = "banking_gateway.unavailable",
                message = ex.Message
            });
        }
    }

    [HttpPost("{instructionId:guid}/mark-overdue")]
    public async Task<ActionResult<TaxPaymentInstructionDto>> MarkTaxObligationAsOverdue(
        Guid instructionId,
        [FromBody] MarkOverdueRequest request,
        [FromServices] ICommandHandler<MarkTaxObligationAsOverdueCommand, TaxPaymentInstructionDto> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            var command = new MarkTaxObligationAsOverdueCommand(
                instructionId,
                request.CurrentTime ?? DateTimeOffset.UtcNow);

            var updated = await handler.HandleAsync(command, cancellationToken);
            return Ok(updated);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
    }

    [HttpDelete("{instructionId:guid}")]
    public async Task<IActionResult> DeleteInstruction(
        Guid instructionId,
        [FromServices] ICommandHandler<DeleteTaxPaymentInstructionCommand, bool> handler,
        CancellationToken cancellationToken)
    {
        try
        {
            bool deleted = await handler.HandleAsync(new DeleteTaxPaymentInstructionCommand(instructionId), cancellationToken);
            return deleted ? NoContent() : NotFound(new
            {
                code = "payment_instruction.not_found",
                message = $"Tax payment instruction '{instructionId}' was not found."
            });
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }
    }

    private ActionResult MapDomainException(DomainException ex) => ex switch
    {
        TaxPaymentInstructionNotFoundException => NotFound(new { code = ex.Code, message = ex.Message }),
        QrCodeGenerationFailedException qrEx => BadRequest(new
        {
            code = qrEx.Code,
            message = qrEx.Message,
            attemptedAmount = qrEx.AttemptedAmount,
            attemptedMicroAccount = qrEx.AttemptedMicroAccount
        }),
        TaxPaymentDeadlineExpiredException deadlineEx => UnprocessableEntity(new
        {
            code = deadlineEx.Code,
            message = deadlineEx.Message,
            instructionId = deadlineEx.InstructionId,
            paymentDeadline = deadlineEx.PaymentDeadline,
            attemptedAt = deadlineEx.AttemptedAt
        }),
        PaymentVerificationFailedException verifyEx => UnprocessableEntity(new
        {
            code = verifyEx.Code,
            message = verifyEx.Message,
            instructionId = verifyEx.InstructionId,
            attemptedReceiptReference = verifyEx.AttemptedReceiptReference
        }),
        _ => UnprocessableEntity(new { code = ex.Code, message = ex.Message })
    };
}