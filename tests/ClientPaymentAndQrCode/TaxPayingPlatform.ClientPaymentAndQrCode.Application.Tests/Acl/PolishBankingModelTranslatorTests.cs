using System.Globalization;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;
using Xunit;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests.Acl;

public sealed class PolishBankingModelTranslatorTests
{
    private const string ValidMicroAccount = "12345678901234567890123456";
    private static readonly DateTimeOffset SampleDeadline = new(2026, 11, 20, 23, 59, 59, TimeSpan.Zero);

    private readonly PolishBankingModelTranslator _sut = new();

    private static TaxPaymentInstruction CreateInstructionWithQr(
        decimal amount = 1450.75m,
        string microAccount = ValidMicroAccount,
        string taxAuthorityCode = "us-vat7")
    {
        var instruction = new TaxPaymentInstruction(
            Guid.NewGuid(),
            Guid.NewGuid(),
            amount,
            microAccount,
            taxAuthorityCode,
            SampleDeadline);
        instruction.GenerateBankingPaymentQrCode();
        return instruction;
    }

    [Fact]
    public void ToBankRequestDto_WithValidEncodedQrCode_MapsAllFieldsUsingInvariantCulture()
    {
        // Arrange – simulate Polish OS culture (comma decimal separator) to prove CultureInfo.InvariantCulture is enforced
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
            var instruction = CreateInstructionWithQr(1450.75m, ValidMicroAccount, "us-vat7");

            // Act
            PRZELEW_QR_REQ_DTO dto = _sut.ToBankRequestDto(instruction);

            // Assert
            Assert.Equal(ValidMicroAccount, dto.NRB_MIKRO);
            Assert.Equal("1450.75", dto.KWOTA_PLN);
            Assert.Equal("US-VAT7", dto.KOD_URZ);
            Assert.Equal("||PL|12345678901234567890123456|145075|US-VAT7|||", dto.CIAG_QR);
            Assert.Equal("20261120", dto.DATA_TERM);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ToBankRequestDto_WhenEncodedQrCodeIsNull_ThrowsQrCodeGenerationFailedException()
    {
        // Arrange
        var instructionWithoutQr = new TaxPaymentInstruction(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1450.75m,
            ValidMicroAccount,
            "US-VAT7",
            SampleDeadline);

        // Act & Assert
        var ex = Assert.Throws<QrCodeGenerationFailedException>(() => _sut.ToBankRequestDto(instructionWithoutQr));
        Assert.Equal("payment_instruction.qr_code_generation_failed", ex.Code);
        Assert.Equal(1450.75m, ex.AttemptedAmount);
        Assert.Equal(ValidMicroAccount, ex.AttemptedMicroAccount);
    }

    [Fact]
    public void ParseBankAmount_WithDotDecimalString_ParsesCorrectlyUnderCommaLocale()
    {
        // Arrange
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");

            // Act
            decimal parsed = _sut.ParseBankAmount("1450.75");

            // Assert
            Assert.Equal(1450.75m, parsed);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ToDispatchRef_WhenSuccessWithValidReference_ReturnsBankTransferDispatchRef()
    {
        // Arrange
        var response = new PRZELEW_QR_ODP_DTO
        {
            KOD_BL = 0,
            NR_REF_BANK = "ELIXIR/2026/11/88412"
        };

        // Act
        BankTransferDispatchRef dispatchRef = _sut.ToDispatchRef(response);

        // Assert
        Assert.Equal("ELIXIR/2026/11/88412", dispatchRef.BankReferenceNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ToDispatchRef_WhenBankReferenceIsEmptyOrWhitespace_ThrowsBankingGatewayIntegrationException(string invalidReference)
    {
        // Arrange
        var response = new PRZELEW_QR_ODP_DTO
        {
            KOD_BL = 0,
            NR_REF_BANK = invalidReference
        };

        // Act & Assert
        Assert.Throws<BankingGatewayIntegrationException>(() => _sut.ToDispatchRef(response));
    }

    [Fact]
    public void ToReceiptConfirmation_WithValidDataPotw_ParsesUtcTimestampUsingInvariantCulture()
    {
        // Arrange
        var response = new POTW_ZUS_ODP_DTO
        {
            KOD_BL = 0,
            NR_POTW = "RECEIPT-ZUS-2026-9981",
            DATA_POTW = "20261119143045"
        };

        // Act
        BankTransferReceiptConfirmation confirmation = _sut.ToReceiptConfirmation(response, "FALLBACK-REF");

        // Assert
        Assert.Equal("RECEIPT-ZUS-2026-9981", confirmation.ReceiptReference);
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 14, 30, 45, TimeSpan.Zero), confirmation.ConfirmedAtUtc);
    }

    [Fact]
    public void ToReceiptConfirmation_WhenDataPotwFormatIsInvalid_ThrowsBankingGatewayIntegrationException()
    {
        // Arrange
        var response = new POTW_ZUS_ODP_DTO
        {
            KOD_BL = 0,
            NR_POTW = "RECEIPT-ZUS-2026-9981",
            DATA_POTW = "2026-11-19"
        };

        // Act & Assert
        Assert.Throws<BankingGatewayIntegrationException>(
            () => _sut.ToReceiptConfirmation(response, "RECEIPT-ZUS-2026-9981"));
    }

    [Fact]
    public void ToException_WhenKodBlIsMinus11_ReturnsQrCodeGenerationFailedException()
    {
        // Arrange
        var instruction = CreateInstructionWithQr();

        // Act
        Exception exception = _sut.ToException(-11, instruction);

        // Assert
        var domainEx = Assert.IsType<QrCodeGenerationFailedException>(exception);
        Assert.Equal("payment_instruction.qr_code_generation_failed", domainEx.Code);
        Assert.Equal(instruction.ObligationAmount, domainEx.AttemptedAmount);
        Assert.Equal(instruction.MicroAccountNumber, domainEx.AttemptedMicroAccount);
    }

    [Fact]
    public void ToException_WhenKodBlIsMinus22_ReturnsTaxPaymentDeadlineExpiredException()
    {
        // Arrange
        var instruction = CreateInstructionWithQr();

        // Act
        Exception exception = _sut.ToException(-22, instruction);

        // Assert
        var domainEx = Assert.IsType<TaxPaymentDeadlineExpiredException>(exception);
        Assert.Equal("payment_instruction.deadline_expired", domainEx.Code);
        Assert.Equal(instruction.Id, domainEx.InstructionId);
        Assert.Equal(instruction.PaymentDeadline, domainEx.PaymentDeadline);
    }

    [Fact]
    public void ToException_WhenKodBlIsMinus33_ReturnsPaymentVerificationFailedException()
    {
        // Arrange
        var instruction = CreateInstructionWithQr();

        // Act
        Exception exception = _sut.ToException(-33, instruction);

        // Assert
        var domainEx = Assert.IsType<PaymentVerificationFailedException>(exception);
        Assert.Equal("payment_instruction.verification_failed", domainEx.Code);
        Assert.Equal(instruction.Id, domainEx.InstructionId);
    }

    [Fact]
    public void ToException_WhenKodBlIsUnknown_ReturnsBankingGatewayIntegrationExceptionWithCodeInMessage()
    {
        // Arrange
        var instruction = CreateInstructionWithQr();

        // Act
        Exception exception = _sut.ToException(-999, instruction);

        // Assert
        var integrationEx = Assert.IsType<BankingGatewayIntegrationException>(exception);
        Assert.Contains("-999", integrationEx.Message);
    }

    [Fact]
    public void ToReceiptVerificationException_WhenKodBlIsMinus33_ReturnsPaymentVerificationFailedException()
    {
        // Arrange
        var instructionId = Guid.NewGuid();
        const string receipt = "RECEIPT-BAD-99";

        // Act
        Exception exception = _sut.ToReceiptVerificationException(-33, instructionId, receipt);

        // Assert
        var domainEx = Assert.IsType<PaymentVerificationFailedException>(exception);
        Assert.Equal("payment_instruction.verification_failed", domainEx.Code);
        Assert.Equal(instructionId, domainEx.InstructionId);
        Assert.Equal(receipt, domainEx.AttemptedReceiptReference);
    }

    [Fact]
    public void ToReceiptVerificationException_WhenKodBlIsUnknown_ReturnsBankingGatewayIntegrationException()
    {
        // Arrange
        var instructionId = Guid.NewGuid();

        // Act
        Exception exception = _sut.ToReceiptVerificationException(-500, instructionId, "RECEIPT-ZUS-0001");

        // Assert
        var integrationEx = Assert.IsType<BankingGatewayIntegrationException>(exception);
        Assert.Contains("-500", integrationEx.Message);
    }
}
