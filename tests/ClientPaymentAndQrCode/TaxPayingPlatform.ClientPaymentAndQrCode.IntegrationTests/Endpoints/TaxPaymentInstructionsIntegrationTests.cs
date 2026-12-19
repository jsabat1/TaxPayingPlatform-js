using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using TaxPayingPlatform.ClientPaymentAndQrCode.IntegrationTests.Infrastructure;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.IntegrationTests.Endpoints;

[Collection(ClientPaymentIntegrationCollection.Name)]
public sealed class TaxPaymentInstructionsIntegrationTests
{
    private const string ValidMicroAccount = "12345678901234567890123456";
    private readonly ClientPaymentContainerFactory _factory;
    private readonly HttpClient _client;

    public TaxPaymentInstructionsIntegrationTests(ClientPaymentContainerFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateAndGetTaxPaymentInstruction_WithValidOpenApiContract_PersistsInSqlContainerAndSerializesStringEnum()
    {
        // Arrange – unique GUIDs guarantee isolation from other tests sharing the collection container
        var clientId = Guid.NewGuid();
        var settlementId = Guid.NewGuid();
        var createIdempotencyKey = Guid.NewGuid();
        var paymentDeadline = DateTimeOffset.UtcNow.AddDays(14);

        var createBody = new
        {
            clientId,
            monthlyTaxSettlementId = settlementId,
            obligationAmount = 1450.75m,
            currency = "PLN",
            microAccountNumber = ValidMicroAccount,
            taxAuthorityCode = "US-VAT7",
            paymentDeadline
        };

        // Act 1 – POST /api/v1/tax-payment-instructions across full HTTP -> CQRS -> EF Core -> MSSQL stack
        HttpResponseMessage createResponse = await SendPostAsync(
            "/api/v1/tax-payment-instructions",
            createIdempotencyKey,
            createBody);

        // Assert 1 – 201 Created + Location header + raw JSON contract validation (FF-06)
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);

        using JsonDocument createJson = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        JsonElement createdRoot = createJson.RootElement;

        Guid instructionId = createdRoot.GetProperty("instructionId").GetGuid();
        Assert.NotEqual(Guid.Empty, instructionId);
        Assert.Equal(clientId, createdRoot.GetProperty("clientId").GetGuid());
        Assert.Equal(settlementId, createdRoot.GetProperty("monthlyTaxSettlementId").GetGuid());
        Assert.Equal(1450.75m, createdRoot.GetProperty("obligationAmount").GetDecimal());
        Assert.Equal("PLN", createdRoot.GetProperty("currency").GetString());
        Assert.Equal(ValidMicroAccount, createdRoot.GetProperty("microAccountNumber").GetString());
        Assert.Equal("US-VAT7", createdRoot.GetProperty("taxAuthorityCode").GetString());

        // Critical OpenAPI 3.1 contract assertion: status MUST be string "Pending", never integer 0!
        Assert.Equal(JsonValueKind.String, createdRoot.GetProperty("status").ValueKind);
        Assert.Equal("Pending", createdRoot.GetProperty("status").GetString());
        Assert.False(createdRoot.GetProperty("isQrCodeDisplayed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, createdRoot.GetProperty("encodedQrCode").ValueKind);
        Assert.Equal(0, createdRoot.GetProperty("transferAttempts").GetArrayLength());

        // Act 2 – Read persisted state via GET /api/v1/tax-payment-instructions/{instructionId} from real SQL Server
        HttpResponseMessage getResponse = await _client.GetAsync($"/api/v1/tax-payment-instructions/{instructionId}");

        // Assert 2
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        using JsonDocument getJson = JsonDocument.Parse(await getResponse.Content.ReadAsStringAsync());
        JsonElement fetchedRoot = getJson.RootElement;
        Assert.Equal(instructionId, fetchedRoot.GetProperty("instructionId").GetGuid());
        Assert.Equal(1450.75m, fetchedRoot.GetProperty("obligationAmount").GetDecimal());
        Assert.Equal("PLN", fetchedRoot.GetProperty("currency").GetString());
        Assert.Equal(JsonValueKind.String, fetchedRoot.GetProperty("status").ValueKind);
        Assert.Equal("Pending", fetchedRoot.GetProperty("status").GetString());

        // Act 3 – Generate QR code -> Initiate transfer -> Confirm payment against real SQL Server
        HttpResponseMessage qrResponse = await SendPostAsync(
            $"/api/v1/tax-payment-instructions/{instructionId}/qr-codes",
            Guid.NewGuid(),
            body: null);
        Assert.Equal(HttpStatusCode.OK, qrResponse.StatusCode);
        using JsonDocument qrJson = JsonDocument.Parse(await qrResponse.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.String, qrJson.RootElement.GetProperty("status").ValueKind);
        Assert.Equal("QrCodeGenerated", qrJson.RootElement.GetProperty("status").GetString());
        JsonElement encodedQr = qrJson.RootElement.GetProperty("encodedQrCode");
        Assert.Equal("PLN", encodedQr.GetProperty("currency").GetString());
        Assert.Contains("145075", encodedQr.GetProperty("payload").GetString());

        HttpResponseMessage transferResponse = await SendPostAsync(
            $"/api/v1/tax-payment-instructions/{instructionId}/bank-transfers",
            Guid.NewGuid(),
            new { bankingApplicationName = "mBank Mobile", initiatedAt = DateTimeOffset.UtcNow });
        Assert.Equal(HttpStatusCode.OK, transferResponse.StatusCode);
        using JsonDocument transferJson = JsonDocument.Parse(await transferResponse.Content.ReadAsStringAsync());
        Assert.Equal("TransferInitiated", transferJson.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, transferJson.RootElement.GetProperty("transferAttempts").GetArrayLength());

        HttpResponseMessage confirmResponse = await SendPostAsync(
            $"/api/v1/tax-payment-instructions/{instructionId}/payment-confirmations",
            Guid.NewGuid(),
            new { receiptReference = "RECEIPT-ZUS-2026-9981", confirmedAt = DateTimeOffset.UtcNow });
        Assert.Equal(HttpStatusCode.OK, confirmResponse.StatusCode);

        // Assert 3 – Verify final Paid state persisted in SQL Server (including confirmed child attempt)
        HttpResponseMessage finalGet = await _client.GetAsync($"/api/v1/tax-payment-instructions/{instructionId}");
        Assert.Equal(HttpStatusCode.OK, finalGet.StatusCode);
        using JsonDocument finalJson = JsonDocument.Parse(await finalGet.Content.ReadAsStringAsync());
        JsonElement finalRoot = finalJson.RootElement;
        Assert.Equal(JsonValueKind.String, finalRoot.GetProperty("status").ValueKind);
        Assert.Equal("Paid", finalRoot.GetProperty("status").GetString());
        Assert.Equal("RECEIPT-ZUS-2026-9981", finalRoot.GetProperty("paymentReceiptReference").GetString());
        Assert.NotEqual(JsonValueKind.Null, finalRoot.GetProperty("confirmedAt").ValueKind);
        Assert.True(finalRoot.GetProperty("transferAttempts")[0].GetProperty("isConfirmed").GetBoolean());
    }

    [Fact]
    public async Task CreateTaxPaymentInstruction_SameIdempotencyKey_ReplaysIdenticalPayloadAndBlocksModifiedPayloadWith409ProblemDetails()
    {
        // Arrange
        var clientId = Guid.NewGuid();
        var settlementId = Guid.NewGuid();
        var sharedIdempotencyKey = Guid.NewGuid();
        var deadline = DateTimeOffset.UtcNow.AddDays(10);

        var originalBody = new
        {
            clientId,
            monthlyTaxSettlementId = settlementId,
            obligationAmount = 950.00m,
            currency = "PLN",
            microAccountNumber = ValidMicroAccount,
            taxAuthorityCode = "ZUS-DRA",
            paymentDeadline = deadline
        };

        // Act 1 – Initial POST persists both TaxPaymentInstruction and client_payment.IdempotentRequests
        HttpResponseMessage firstResponse = await SendPostAsync(
            "/api/v1/tax-payment-instructions",
            sharedIdempotencyKey,
            originalBody);

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        using JsonDocument firstJson = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync());
        Guid firstInstructionId = firstJson.RootElement.GetProperty("instructionId").GetGuid();

        // Act 2 – Replay exact same POST with identical Idempotency-Key
        HttpResponseMessage replayResponse = await SendPostAsync(
            "/api/v1/tax-payment-instructions",
            sharedIdempotencyKey,
            originalBody);

        // Assert 2 – Replayed response returns original instructionId, Idempotent-Replayed: true, and creates 0 duplicates
        Assert.Equal(HttpStatusCode.Created, replayResponse.StatusCode);
        Assert.True(replayResponse.Headers.TryGetValues("Idempotent-Replayed", out var replayValues));
        Assert.Contains("true", replayValues);

        using JsonDocument replayJson = JsonDocument.Parse(await replayResponse.Content.ReadAsStringAsync());
        Assert.Equal(firstInstructionId, replayJson.RootElement.GetProperty("instructionId").GetGuid());

        HttpResponseMessage clientListResponse = await _client.GetAsync($"/api/v1/tax-payment-instructions/client/{clientId}");
        Assert.Equal(HttpStatusCode.OK, clientListResponse.StatusCode);
        using JsonDocument clientListJson = JsonDocument.Parse(await clientListResponse.Content.ReadAsStringAsync());
        Assert.Equal(1, clientListJson.RootElement.GetArrayLength());

        // Act 3 – Reuse the same Idempotency-Key with a modified amount (2999.00 PLN vs 950.00 PLN)
        var tamperedBody = new
        {
            clientId,
            monthlyTaxSettlementId = settlementId,
            obligationAmount = 2999.00m,
            currency = "PLN",
            microAccountNumber = ValidMicroAccount,
            taxAuthorityCode = "ZUS-DRA",
            paymentDeadline = deadline
        };

        HttpResponseMessage conflictResponse = await SendPostAsync(
            "/api/v1/tax-payment-instructions",
            sharedIdempotencyKey,
            tamperedBody);

        // Assert 3 – 409 Conflict formatted as RFC 9457 application/problem+json with errorCode
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
        Assert.Equal("application/problem+json", conflictResponse.Content.Headers.ContentType?.MediaType);

        ProblemDetails? problem = await conflictResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(409, problem.Status);
        Assert.True(problem.Extensions.ContainsKey("errorCode"));
        Assert.Equal("payment_instruction.idempotency_conflict", problem.Extensions["errorCode"]?.ToString());

        // Act 4 – Missing Idempotency-Key and invalid contract input return 400 application/problem+json
        HttpResponseMessage missingKeyResponse = await _client.PostAsJsonAsync("/api/v1/tax-payment-instructions", originalBody);
        Assert.Equal(HttpStatusCode.BadRequest, missingKeyResponse.StatusCode);
        Assert.Equal("application/problem+json", missingKeyResponse.Content.Headers.ContentType?.MediaType);
        ProblemDetails? missingKeyProblem = await missingKeyResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(missingKeyProblem);
        Assert.Equal("payment_instruction.missing_idempotency_key", missingKeyProblem.Extensions["errorCode"]?.ToString());

        HttpResponseMessage invalidInputResponse = await SendPostAsync(
            "/api/v1/tax-payment-instructions",
            Guid.NewGuid(),
            new
            {
                clientId,
                monthlyTaxSettlementId = settlementId,
                obligationAmount = -50.00m,
                currency = "pln",
                microAccountNumber = "12345",
                taxAuthorityCode = "US-VAT7",
                paymentDeadline = deadline
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidInputResponse.StatusCode);
        Assert.Equal("application/problem+json", invalidInputResponse.Content.Headers.ContentType?.MediaType);
        ProblemDetails? validationProblem = await invalidInputResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(validationProblem);
        Assert.Equal("payment_instruction.validation_failed", validationProblem.Extensions["errorCode"]?.ToString());
    }

    [Fact]
    public async Task DistributedCache_ConfiguredAgainstRedisContainer_StoresAndRetrievesValuesOverTcp()
    {
        // Arrange – resolve IDistributedCache wired to our live Redis 7 container (StackExchange.Redis)
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        IDistributedCache cache = scope.ServiceProvider.GetRequiredService<IDistributedCache>();

        string cacheKey = $"instruction-status:{Guid.NewGuid()}";
        const string expectedPayload = "{\"status\":\"QrCodeGenerated\",\"currency\":\"PLN\"}";

        // Act – physical write over TCP (RESP protocol) to RedisContainer and read-back
        await cache.SetStringAsync(cacheKey, expectedPayload, new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
        });
        string? cachedValue = await cache.GetStringAsync(cacheKey);

        // Assert
        Assert.Equal(expectedPayload, cachedValue);
    }

    private async Task<HttpResponseMessage> SendPostAsync(string url, Guid idempotencyKey, object? body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
