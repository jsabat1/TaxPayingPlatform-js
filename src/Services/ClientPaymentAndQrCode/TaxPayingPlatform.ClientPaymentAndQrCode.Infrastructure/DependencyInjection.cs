using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Repositories;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;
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

        // Anti-Corruption Layer (ACL) for Polish Mobile Banking Gateway
        var gatewaySection = configuration.GetSection("BankingGateway");
        var baseUrl = gatewaySection["BaseUrl"];
        var useSimulatedMode = gatewaySection.GetValue<bool?>("UseSimulatedMode")
            ?? string.IsNullOrWhiteSpace(baseUrl);
        var timeoutSeconds = gatewaySection.GetValue<int?>("TimeoutSeconds") ?? 16;

        var gatewayOptions = new PolishBankingGatewayOptions
        {
            UseSimulatedMode = useSimulatedMode,
            BaseUrl = baseUrl,
            TimeoutSeconds = timeoutSeconds
        };

        services.AddSingleton(gatewayOptions);
        services.AddSingleton<PolishBankingModelTranslator>();
        services.AddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<PolishBankingGatewayOptions>();
            var httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds)
            };
            if (!string.IsNullOrWhiteSpace(opts.BaseUrl))
            {
                httpClient.BaseAddress = new Uri(opts.BaseUrl, UriKind.Absolute);
            }
            return new PolishBankingHttpAdapter(httpClient, opts);
        });
        services.AddScoped<IPolishBankingQrGatewayPort, PolishBankingQrAcl>();

        return services;
    }
}