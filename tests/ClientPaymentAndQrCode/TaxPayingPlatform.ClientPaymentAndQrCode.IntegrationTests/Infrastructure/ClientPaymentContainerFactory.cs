using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using Testcontainers.MsSql;
using Testcontainers.Redis;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.IntegrationTests.Infrastructure;

public sealed class ClientPaymentContainerFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _msSqlContainer = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .Build();

    private readonly RedisContainer _redisContainer = new RedisBuilder()
        .WithImage("redis:7-alpine")
        .Build();

    public async Task InitializeAsync()
    {
        // Boot real SQL Server and Redis containers in parallel on dynamic ephemeral host ports
        await Task.WhenAll(
            _msSqlContainer.StartAsync(),
            _redisContainer.StartAsync());

        // Trigger WebApplicationFactory host build and apply real EF Core SQL Server migrations
        await Services.ApplyClientPaymentMigrationsAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            // Switch MsSqlContainer's default 'master' catalog to the dedicated microservice database
            string taxPaymentDbConnection = _msSqlContainer.GetConnectionString()
                .Replace("Database=master", "Database=TaxPaymentDb", StringComparison.OrdinalIgnoreCase);

            var testOverrides = new Dictionary<string, string?>
            {
                ["Persistence:UseInMemoryDatabase"] = "false",
                ["BankingGateway:UseSimulatedMode"] = "true",
                ["ConnectionStrings:TaxPaymentDb"] = taxPaymentDbConnection,
                ["ConnectionStrings:Redis"] = _redisContainer.GetConnectionString()
            };

            configBuilder.AddInMemoryCollection(testOverrides);
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await Task.WhenAll(
            _msSqlContainer.DisposeAsync().AsTask(),
            _redisContainer.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class ClientPaymentIntegrationCollection : ICollectionFixture<ClientPaymentContainerFactory>
{
    public const string Name = "ClientPaymentIntegration";
}
