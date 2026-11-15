using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Seeders;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var useInMemory = configuration.GetValue<bool>("Persistence:UseInMemoryDatabase");
        
        services.AddDbContext<ClientPaymentDbContext>(options =>
        {
            if (useInMemory)
            {
                var dbName = configuration["Persistence:InMemoryDatabaseName"] ?? "TaxPaymentLabDb";
                options.UseInMemoryDatabase(dbName);
            }
            else
            {
                var connectionString = configuration.GetConnectionString("TaxPaymentDb") 
                    ?? throw new InvalidOperationException("Missing connection string");
                options.UseSqlServer(connectionString, sqlOptions =>
                {
                    sqlOptions.MigrationsHistoryTable("__EFMigrationsHistory", "client_payment");
                });
            }
        });

        services.AddScoped<ITaxPaymentInstructionRepository, SqlTaxPaymentInstructionRepository>();
        services.AddScoped<IPaymentDataSeeder, PaymentDataSeeder>();

        return services;
    }
}