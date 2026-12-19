using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Domain.ValueObjects;
//record, zeby nie dalo sie zmienic po stworzeniu, value object, tylko wartosc
public sealed record EncodedBankingQrCode
{
    public const int RequiredMicroAccountLength = 26;

    public string MicroAccountNumber { get; }
    public decimal Amount { get; }
    public string Currency { get; }
    public string TaxAuthorityCode { get; }
    public string Payload { get; }
    public DateTimeOffset GeneratedAt { get; }

    // Private constructor for EF Core
    private EncodedBankingQrCode()
    {
        MicroAccountNumber = null!;
        Currency = null!;
        TaxAuthorityCode = null!;
        Payload = null!;
    }

    internal EncodedBankingQrCode(
        string microAccountNumber,
        decimal amount,
        string taxAuthorityCode,
        DateTimeOffset generatedAt,
        string currency = "PLN")
    {
        if (amount <= 0)
        {
            throw new QrCodeGenerationFailedException(amount, microAccountNumber, "Tax obligation amount must be greater than zero.");
        }

        var normalizedAccount = microAccountNumber?.Trim() ?? string.Empty;
        if (normalizedAccount.Length != RequiredMicroAccountLength || !normalizedAccount.All(char.IsDigit))
        {
            throw new QrCodeGenerationFailedException(amount, microAccountNumber ?? string.Empty, "Polish tax microaccount must consist of exactly 26 digits.");
        }

        var normalizedCurrency = currency?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedCurrency.Length != 3 || !normalizedCurrency.All(c => c is >= 'A' and <= 'Z'))
        {
            throw new QrCodeGenerationFailedException(amount, normalizedAccount, "Currency must be a valid 3-letter ISO-4217 code.");
        }

        if (string.IsNullOrWhiteSpace(taxAuthorityCode))
        {
            throw new QrCodeGenerationFailedException(amount, normalizedAccount, "Tax authority code cannot be empty.");
        }

        MicroAccountNumber = normalizedAccount;
        Amount = amount;
        Currency = normalizedCurrency;
        TaxAuthorityCode = taxAuthorityCode.Trim().ToUpperInvariant();
        GeneratedAt = generatedAt;

        var amountInGrosze = (long)Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        Payload = $"||PL|{MicroAccountNumber}|{amountInGrosze:D6}|{TaxAuthorityCode}|||";
    }
}