using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Configurations;

internal sealed class IdempotentRequestConfiguration : IEntityTypeConfiguration<IdempotentRequestRecord>
{
    public void Configure(EntityTypeBuilder<IdempotentRequestRecord> builder)
    {
        builder.ToTable("IdempotentRequests", "client_payment");

        builder.HasKey(x => new { x.IdempotencyKey, x.RequestPath });

        builder.Property(x => x.RequestPath)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(x => x.RequestPayloadHash)
            .HasColumnType("char(64)")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();

        builder.Property(x => x.Status)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(x => x.ResponseStatusCode)
            .IsRequired();

        builder.Property(x => x.ResponseLocation)
            .HasMaxLength(300);

        builder.Property(x => x.ResponseBodyJson)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .IsRequired();

        builder.Property(x => x.ExpiresAtUtc)
            .IsRequired();

        builder.HasIndex(x => x.ExpiresAtUtc)
            .HasDatabaseName("IX_IdempotentRequests_ExpiresAtUtc");
    }
}
