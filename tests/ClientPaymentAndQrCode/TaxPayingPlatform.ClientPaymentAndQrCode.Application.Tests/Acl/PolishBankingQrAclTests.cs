using System.Net;
using System.Text;
using System.Text.Json;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;
using Xunit;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests.Acl;

public sealed class PolishBankingQrAclTests
{
    private const string ValidMicroAccount = "12345678901234567890123456";
    private static readonly DateTimeOffset SampleDeadline = new(2026, 11, 20, 23, 59, 59, TimeSpan.Zero);

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        public string? LastRequestBody { get; private set; }
        public Uri? LastRequestUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastRequestBody = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            return await handler(request, cancellationToken);
        }
    }

    private static TaxPaymentInstruction CreateInstructionWithQr()
    {
        var instruction = new TaxPaymentInstruction(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1450.75m,
            ValidMicroAccount,
            "US-VAT7",
            SampleDeadline);
        instruction.GenerateBankingPaymentQrCode();
        return instruction;
    }

    private static PolishBankingQrAcl CreateAcl(FakeHttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://legacy-bank.local")
        };
        var options = new PolishBankingGatewayOptions
        {
            UseSimulatedMode = false,
            BaseUrl = "https://legacy-bank.local",
            TimeoutSeconds = 16
        };
        var adapter = new PolishBankingHttpAdapter(httpClient, options);
        return new PolishBankingQrAcl(adapter, new PolishBankingModelTranslator());
    }

    [Fact]
    public async Task RegisterQrPaymentInstructionAsync_WhenGatewayReturnsKodBlZero_TranslatesRequestAndReturnsDispatchRef()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var json = JsonSerializer.Serialize(new PRZELEW_QR_ODP_DTO
            {
                KOD_BL = 0,
                NR_REF_BANK = "ELIXIR/2026/11/88412"
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var sut = CreateAcl(handler);
        var instruction = CreateInstructionWithQr();

        // Act
        BankTransferDispatchRef dispatchRef = await sut.RegisterQrPaymentInstructionAsync(instruction);

        // Assert
        Assert.Equal("ELIXIR/2026/11/88412", dispatchRef.BankReferenceNumber);
        Assert.Equal("/api/legacy/zlecenie-qr", handler.LastRequestUri?.AbsolutePath);
        Assert.NotNull(handler.LastRequestBody);
        var sentDto = JsonSerializer.Deserialize<PRZELEW_QR_REQ_DTO>(handler.LastRequestBody);
        Assert.NotNull(sentDto);
        Assert.Equal(ValidMicroAccount, sentDto.NRB_MIKRO);
        Assert.Equal("1450.75", sentDto.KWOTA_PLN);
        Assert.Equal("US-VAT7", sentDto.KOD_URZ);
        Assert.Equal("20261120", sentDto.DATA_TERM);
    }

    [Fact]
    public async Task RegisterQrPaymentInstructionAsync_WhenGatewayReturnsKodBlMinus22_ThrowsTaxPaymentDeadlineExpiredException()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var json = JsonSerializer.Serialize(new PRZELEW_QR_ODP_DTO { KOD_BL = -22 });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var sut = CreateAcl(handler);
        var instruction = CreateInstructionWithQr();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<TaxPaymentDeadlineExpiredException>(
            () => sut.RegisterQrPaymentInstructionAsync(instruction));
        Assert.Equal("payment_instruction.deadline_expired", ex.Code);
        Assert.Equal(instruction.Id, ex.InstructionId);
    }

    [Fact]
    public async Task RegisterQrPaymentInstructionAsync_WhenGatewayReturnsKodBlMinus11_ThrowsQrCodeGenerationFailedException()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var json = JsonSerializer.Serialize(new PRZELEW_QR_ODP_DTO { KOD_BL = -11 });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var sut = CreateAcl(handler);
        var instruction = CreateInstructionWithQr();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<QrCodeGenerationFailedException>(
            () => sut.RegisterQrPaymentInstructionAsync(instruction));
        Assert.Equal("payment_instruction.qr_code_generation_failed", ex.Code);
    }

    [Fact]
    public async Task RegisterQrPaymentInstructionAsync_WhenHttpRequestFails_ThrowsBankingGatewayIntegrationException()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Simulated banking gateway outage"));
        var sut = CreateAcl(handler);
        var instruction = CreateInstructionWithQr();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<BankingGatewayIntegrationException>(
            () => sut.RegisterQrPaymentInstructionAsync(instruction));
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task RegisterQrPaymentInstructionAsync_WhenGatewayTimesOut_ThrowsBankingGatewayIntegrationException()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new TaskCanceledException("Simulated HTTP timeout"));
        var sut = CreateAcl(handler);
        var instruction = CreateInstructionWithQr();

        // Act & Assert
        await Assert.ThrowsAsync<BankingGatewayIntegrationException>(
            () => sut.RegisterQrPaymentInstructionAsync(instruction));
    }

    [Fact]
    public async Task VerifyTransferReceiptAsync_WhenGatewayReturnsKodBlZero_ReturnsReceiptConfirmation()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var json = JsonSerializer.Serialize(new POTW_ZUS_ODP_DTO
            {
                KOD_BL = 0,
                NR_POTW = "RECEIPT-ZUS-2026-9981",
                DATA_POTW = "20261119143045"
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var sut = CreateAcl(handler);

        // Act
        BankTransferReceiptConfirmation confirmation = await sut.VerifyTransferReceiptAsync(
            Guid.NewGuid(),
            "RECEIPT-ZUS-2026-9981");

        // Assert
        Assert.Equal("RECEIPT-ZUS-2026-9981", confirmation.ReceiptReference);
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 14, 30, 45, TimeSpan.Zero), confirmation.ConfirmedAtUtc);
    }

    [Fact]
    public async Task VerifyTransferReceiptAsync_WhenGatewayReturnsKodBlMinus33_ThrowsPaymentVerificationFailedException()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            var json = JsonSerializer.Serialize(new POTW_ZUS_ODP_DTO { KOD_BL = -33 });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        var sut = CreateAcl(handler);
        var instructionId = Guid.NewGuid();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<PaymentVerificationFailedException>(
            () => sut.VerifyTransferReceiptAsync(instructionId, "RECEIPT-INVALID"));
        Assert.Equal("payment_instruction.verification_failed", ex.Code);
        Assert.Equal(instructionId, ex.InstructionId);
    }
}
