using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

internal sealed class PaymentDataSeeder : IPaymentDataSeeder
{
    private readonly ClientPaymentDbContext _dbContext;
    private readonly ILogger<PaymentDataSeeder> _logger;

    public static readonly Guid DemoClientId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public PaymentDataSeeder(ClientPaymentDbContext dbContext, ILogger<PaymentDataSeeder> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (_dbContext.Database.IsRelational())
            await _dbContext.Database.MigrateAsync(cancellationToken);
        else
            await _dbContext.Database.EnsureCreatedAsync(cancellationToken);

        if (await _dbContext.TaxPaymentInstructions.AnyAsync(cancellationToken))
        {
            _logger.LogInformation("Database already contains records. Skipping Seed.");
            return;
        }

        // qr operations
        var validInstruction = new TaxPaymentInstruction(
            DemoClientId, Guid.NewGuid(), 1500m, "12345678901234567890123456", "US-VAT7", DateTimeOffset.UtcNow.AddDays(7));
        validInstruction.GenerateBankingPaymentQrCode();

        // business excepttion throwing edge case
        var paidInstruction = new TaxPaymentInstruction(
            DemoClientId, Guid.NewGuid(), 500m, "12345678901234567890123456", "US-VAT7", DateTimeOffset.UtcNow.AddDays(7));
        paidInstruction.GenerateBankingPaymentQrCode();
        paidInstruction.DisplayTaxPaymentQrCode();
        paidInstruction.InitiateBankTransferViaQrCode("mBank", DateTimeOffset.UtcNow.AddDays(-1));
        paidInstruction.ConfirmTaxPaymentCompletion("RECEIPT-12345", DateTimeOffset.UtcNow);

        await _dbContext.TaxPaymentInstructions.AddRangeAsync([validInstruction, paidInstruction], cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        
        _logger.LogInformation("Seeded Initial Instructions. Valid: {VId}, Paid: {PId}", validInstruction.Id, paidInstruction.Id);
    }
}