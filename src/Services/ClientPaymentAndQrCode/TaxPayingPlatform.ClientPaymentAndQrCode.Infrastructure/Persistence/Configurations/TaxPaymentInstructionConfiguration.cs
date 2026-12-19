using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence.Configurations;

internal sealed class TaxPaymentInstructionConfiguration : IEntityTypeConfiguration<TaxPaymentInstruction>
{
    public void Configure(EntityTypeBuilder<TaxPaymentInstruction> builder)
    {
        builder.ToTable("TaxPaymentInstructions", "client_payment");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever(); // wazne bo id is created in C sharp

        builder.Property(x => x.ClientId).IsRequired();
        builder.Property(x => x.MonthlyTaxSettlementId).IsRequired();
        builder.Property(x => x.ObligationAmount).HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Currency)
            .HasColumnType("char(3)")
            .HasMaxLength(3)
            .IsFixedLength()
            .IsRequired();
        builder.Property(x => x.MicroAccountNumber).HasMaxLength(26).IsRequired();
        builder.Property(x => x.TaxAuthorityCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.PaymentReceiptReference).HasMaxLength(100);
        
        builder.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.OwnsOne(x => x.EncodedQrCode, qr =>
        {
            qr.Property(q => q.MicroAccountNumber).HasColumnName("QrMicroAccountNumber").HasMaxLength(26);
            qr.Property(q => q.Amount).HasColumnName("QrAmount").HasPrecision(18, 2);
            qr.Property(q => q.Currency).HasColumnName("QrCurrency").HasColumnType("char(3)").HasMaxLength(3).IsFixedLength();
            qr.Property(q => q.TaxAuthorityCode).HasColumnName("QrTaxAuthorityCode").HasMaxLength(16);
            qr.Property(q => q.Payload).HasColumnName("QrPayload").HasMaxLength(256);
            qr.Property(q => q.GeneratedAt).HasColumnName("QrGeneratedAt");
        });

        builder.OwnsMany(x => x.TransferAttempts, attempt =>
        {
            attempt.ToTable("BankTransferAttempts", "client_payment");
            attempt.WithOwner().HasForeignKey("InstructionId");
            attempt.HasKey("Id");
            attempt.Property(a => a.Id).ValueGeneratedNever();
            attempt.Property(a => a.BankingApplicationName).HasMaxLength(100).IsRequired();
            attempt.Property(a => a.InitiatedAt).IsRequired();
            attempt.Property(a => a.IsConfirmed).IsRequired();
        });

        builder.Navigation(x => x.TransferAttempts)
            .HasField("_transferAttempts")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}