namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

public interface IPaymentDataSeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}