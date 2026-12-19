using Microsoft.EntityFrameworkCore;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Commands;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Features.TaxPaymentInstructions.Queries;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Repositories;
using Xunit;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests;

public sealed class TaxPaymentInstructionCqrsTests
{
    private const string ValidMicroAccount = "12345678901234567890123456";
    private static readonly DateTimeOffset FutureDeadline = new(2026, 12, 20, 23, 59, 59, TimeSpan.Zero);

    private sealed class AcceptingBankingGatewayStub : IPolishBankingQrGatewayPort
    {
        public Task<BankTransferDispatchRef> RegisterQrPaymentInstructionAsync(
            TaxPaymentInstruction instruction,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BankTransferDispatchRef($"ELIXIR/2026/TEST/{instruction.Id:N}"));

        public Task<BankTransferReceiptConfirmation> VerifyTransferReceiptAsync(
            Guid instructionId,
            string receiptReference,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BankTransferReceiptConfirmation(receiptReference, DateTimeOffset.UtcNow));
    }

    private static ClientPaymentDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ClientPaymentDbContext>()
            .UseInMemoryDatabase(databaseName: $"TaxPaymentTests-{Guid.NewGuid()}")
            .Options;

        return new ClientPaymentDbContext(options);
    }

    [Fact]
    public async Task CreateAndReadQueries_WhenValidCommand_PersistsAndReadsWithAsNoTracking()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var createHandler = new CreateTaxPaymentInstructionCommandHandler(repository);
        var getByIdHandler = new GetTaxPaymentInstructionByIdQueryHandler(repository);
        var getAllHandler = new GetAllTaxPaymentInstructionsQueryHandler(repository);

        var clientId = Guid.NewGuid();
        var command = new CreateTaxPaymentInstructionCommand(
            clientId,
            Guid.NewGuid(),
            1250.00m,
            ValidMicroAccount,
            "US-VAT7",
            FutureDeadline);

        // Act
        var created = await createHandler.HandleAsync(command);
        dbContext.ChangeTracker.Clear();

        var fetchedById = await getByIdHandler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(created.InstructionId));
        var fetchedAll = await getAllHandler.HandleAsync(new GetAllTaxPaymentInstructionsQuery());

        // Assert
        Assert.NotNull(fetchedById);
        Assert.Equal(created.InstructionId, fetchedById.InstructionId);
        Assert.Equal(TaxPaymentStatus.Pending, fetchedById.Status);
        Assert.Single(fetchedAll);
        Assert.Empty(dbContext.ChangeTracker.Entries()); // Confirms AsNoTracking() on Read queries
    }

    [Fact]
    public async Task GenerateQrCodeAndConfirmPayment_WhenValid_PersistsStateTransitionsToDatabase()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var createHandler = new CreateTaxPaymentInstructionCommandHandler(repository);
        var bankingPort = new AcceptingBankingGatewayStub();
        var qrHandler = new GenerateBankingPaymentQrCodeCommandHandler(repository, bankingPort);
        var initiateHandler = new InitiateBankTransferViaQrCodeCommandHandler(repository);
        var confirmHandler = new ConfirmTaxPaymentCompletionCommandHandler(repository, bankingPort);
        var getByIdHandler = new GetTaxPaymentInstructionByIdQueryHandler(repository);

        var created = await createHandler.HandleAsync(new CreateTaxPaymentInstructionCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1800.50m,
            ValidMicroAccount,
            "ZUS-DRA",
            FutureDeadline));

        var initiatedAt = FutureDeadline.AddDays(-2);

        // Act
        var withQr = await qrHandler.HandleAsync(new GenerateBankingPaymentQrCodeCommand(created.InstructionId));
        await initiateHandler.HandleAsync(new InitiateBankTransferViaQrCodeCommand(
            created.InstructionId,
            "mBank Mobile",
            initiatedAt));
        var paid = await confirmHandler.HandleAsync(new ConfirmTaxPaymentCompletionCommand(
            created.InstructionId,
            "RECEIPT-ZUS-2026-9981",
            FutureDeadline.AddDays(-1)));

        dbContext.ChangeTracker.Clear();
        var reloaded = await getByIdHandler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(created.InstructionId));

        // Assert
        Assert.Equal(TaxPaymentStatus.QrCodeGenerated, withQr.Status);
        Assert.Equal(TaxPaymentStatus.Paid, paid.Status);
        Assert.NotNull(reloaded);
        Assert.Equal(TaxPaymentStatus.Paid, reloaded.Status);
        Assert.Equal("RECEIPT-ZUS-2026-9981", reloaded.PaymentReceiptReference);
        Assert.NotNull(reloaded.EncodedQrCode);
        var attempt = Assert.Single(reloaded.TransferAttempts);
        Assert.Equal("mBank Mobile", attempt.BankingApplicationName);
        Assert.Equal(initiatedAt, attempt.InitiatedAt);
        Assert.True(attempt.IsConfirmed);
    }

    [Fact]
    public async Task GenerateQrCode_WhenInstructionDoesNotExist_ThrowsNotFoundException()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var handler = new GenerateBankingPaymentQrCodeCommandHandler(repository, new AcceptingBankingGatewayStub());
        var missingId = Guid.NewGuid();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<TaxPaymentInstructionNotFoundException>(
            () => handler.HandleAsync(new GenerateBankingPaymentQrCodeCommand(missingId)));

        Assert.Equal("payment_instruction.not_found", ex.Code);
        Assert.Equal(missingId, ex.InstructionId);
    }

    [Fact]
    public async Task DeleteCommand_WhenInstructionIsPending_RemovesRecordFromDatabase()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var createHandler = new CreateTaxPaymentInstructionCommandHandler(repository);
        var deleteHandler = new DeleteTaxPaymentInstructionCommandHandler(repository);
        var getByIdHandler = new GetTaxPaymentInstructionByIdQueryHandler(repository);

        var created = await createHandler.HandleAsync(new CreateTaxPaymentInstructionCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            400.00m,
            ValidMicroAccount,
            "US-PIT5",
            FutureDeadline));

        // Act
        bool deleted = await deleteHandler.HandleAsync(new DeleteTaxPaymentInstructionCommand(created.InstructionId));
        var afterDelete = await getByIdHandler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(created.InstructionId));

        // Assert
        Assert.True(deleted);
        Assert.Null(afterDelete);
    }

    [Fact]
    public async Task DeleteCommand_WhenInstructionIsPaid_ThrowsDomainExceptionAndKeepsRecordInDatabase()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var createHandler = new CreateTaxPaymentInstructionCommandHandler(repository);
        var bankingPort = new AcceptingBankingGatewayStub();
        var qrHandler = new GenerateBankingPaymentQrCodeCommandHandler(repository, bankingPort);
        var confirmHandler = new ConfirmTaxPaymentCompletionCommandHandler(repository, bankingPort);
        var deleteHandler = new DeleteTaxPaymentInstructionCommandHandler(repository);
        var getByIdHandler = new GetTaxPaymentInstructionByIdQueryHandler(repository);

        var created = await createHandler.HandleAsync(new CreateTaxPaymentInstructionCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            900.00m,
            ValidMicroAccount,
            "ZUS-DRA",
            FutureDeadline));

        await qrHandler.HandleAsync(new GenerateBankingPaymentQrCodeCommand(created.InstructionId));
        await confirmHandler.HandleAsync(new ConfirmTaxPaymentCompletionCommand(
            created.InstructionId,
            "RECEIPT-ZUS-7777",
            FutureDeadline.AddDays(-1)));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<PaymentVerificationFailedException>(
            () => deleteHandler.HandleAsync(new DeleteTaxPaymentInstructionCommand(created.InstructionId)));

        Assert.Equal("payment_instruction.verification_failed", ex.Code);

        var stillExists = await getByIdHandler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(created.InstructionId));
        Assert.NotNull(stillExists);
    }

    [Fact]
    public async Task GenerateQrCode_WhenBankingGatewayUnavailable_ThrowsIntegrationExceptionAndDoesNotPersistQrState()
    {
        // Arrange
        await using var dbContext = CreateInMemoryDbContext();
        var repository = new SqlTaxPaymentInstructionRepository(dbContext);
        var createHandler = new CreateTaxPaymentInstructionCommandHandler(repository);
        var failingPort = new FailingBankingGatewayStub();
        var qrHandler = new GenerateBankingPaymentQrCodeCommandHandler(repository, failingPort);
        var getByIdHandler = new GetTaxPaymentInstructionByIdQueryHandler(repository);

        var created = await createHandler.HandleAsync(new CreateTaxPaymentInstructionCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            750.00m,
            ValidMicroAccount,
            "US-VAT7",
            FutureDeadline));

        // Act & Assert
        await Assert.ThrowsAsync<BankingGatewayIntegrationException>(
            () => qrHandler.HandleAsync(new GenerateBankingPaymentQrCodeCommand(created.InstructionId)));

        dbContext.ChangeTracker.Clear();
        var reloaded = await getByIdHandler.HandleAsync(new GetTaxPaymentInstructionByIdQuery(created.InstructionId));
        Assert.NotNull(reloaded);
        Assert.Equal(TaxPaymentStatus.Pending, reloaded.Status);
        Assert.Null(reloaded.EncodedQrCode);
    }

    private sealed class FailingBankingGatewayStub : IPolishBankingQrGatewayPort
    {
        public Task<BankTransferDispatchRef> RegisterQrPaymentInstructionAsync(
            TaxPaymentInstruction instruction,
            CancellationToken cancellationToken = default) =>
            throw new BankingGatewayIntegrationException("Banking gateway temporarily unavailable.");

        public Task<BankTransferReceiptConfirmation> VerifyTransferReceiptAsync(
            Guid instructionId,
            string receiptReference,
            CancellationToken cancellationToken = default) =>
            throw new BankingGatewayIntegrationException("Banking gateway temporarily unavailable.");
    }
}