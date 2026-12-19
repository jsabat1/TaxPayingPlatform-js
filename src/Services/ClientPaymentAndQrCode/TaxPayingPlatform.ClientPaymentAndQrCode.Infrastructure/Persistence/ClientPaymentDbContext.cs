using Microsoft.EntityFrameworkCore;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence;

internal sealed class ClientPaymentDbContext : DbContext
{
    public ClientPaymentDbContext(DbContextOptions<ClientPaymentDbContext> options) : base(options) { }

    public DbSet<TaxPaymentInstruction> TaxPaymentInstructions => Set<TaxPaymentInstruction>();
    public DbSet<IdempotentRequestRecord> IdempotentRequests => Set<IdempotentRequestRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ClientPaymentDbContext).Assembly);
    }
}