using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl;

internal sealed class PolishBankingGatewayOptions
{
    public bool UseSimulatedMode { get; init; } = true;
    public string? BaseUrl { get; init; }
    public int TimeoutSeconds { get; init; } = 16;
}

internal sealed class PolishBankingHttpAdapter
{
    private const string RegisterQrEndpoint = "/api/legacy/zlecenie-qr";
    private const string VerifyReceiptEndpoint = "/api/legacy/potwierdzenie-zus";

    private static readonly JsonSerializerOptions LegacyJsonOptions = new()
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly PolishBankingGatewayOptions _options;

    public PolishBankingHttpAdapter(HttpClient httpClient, PolishBankingGatewayOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public async Task<PRZELEW_QR_ODP_DTO> WyslijZlecenieQrAsync(
        PRZELEW_QR_REQ_DTO request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_options.UseSimulatedMode || _httpClient.BaseAddress is null)
        {
            string simulatedRef = $"ELIXIR/{DateTimeOffset.UtcNow:yyyy/MM}/{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            return new PRZELEW_QR_ODP_DTO
            {
                KOD_BL = 0,
                NR_REF_BANK = simulatedRef
            };
        }

        try
        {
            using HttpResponseMessage response = await _httpClient.PostAsJsonAsync(
                RegisterQrEndpoint,
                request,
                LegacyJsonOptions,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new BankingGatewayIntegrationException(
                    $"Polish banking gateway returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) for '{RegisterQrEndpoint}'.");
            }

            PRZELEW_QR_ODP_DTO? payload = await response.Content.ReadFromJsonAsync<PRZELEW_QR_ODP_DTO>(
                LegacyJsonOptions,
                cancellationToken);

            return payload ?? throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned an empty response body for QR registration.");
        }
        catch (BankingGatewayIntegrationException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Network failure while communicating with Polish banking gateway.",
                ex);
        }
        catch (TimeoutException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway request timed out.",
                ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway request timed out.",
                ex);
        }
        catch (JsonException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned malformed JSON.",
                ex);
        }
    }

    public async Task<POTW_ZUS_ODP_DTO> ZweryfikujPotwierdzenieAsync(
        Guid instructionId,
        string receiptReference,
        CancellationToken cancellationToken = default)
    {
        if (_options.UseSimulatedMode || _httpClient.BaseAddress is null)
        {
            return new POTW_ZUS_ODP_DTO
            {
                KOD_BL = 0,
                NR_POTW = receiptReference.Trim(),
                DATA_POTW = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
            };
        }

        try
        {
            var payloadRequest = new
            {
                ID_ZLEC = instructionId.ToString("D"),
                NR_POTW = receiptReference.Trim()
            };

            using HttpResponseMessage response = await _httpClient.PostAsJsonAsync(
                VerifyReceiptEndpoint,
                payloadRequest,
                LegacyJsonOptions,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new BankingGatewayIntegrationException(
                    $"Polish banking gateway returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}) for '{VerifyReceiptEndpoint}'.");
            }

            POTW_ZUS_ODP_DTO? payload = await response.Content.ReadFromJsonAsync<POTW_ZUS_ODP_DTO>(
                LegacyJsonOptions,
                cancellationToken);

            return payload ?? throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned an empty response body for receipt verification.");
        }
        catch (BankingGatewayIntegrationException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Network failure while verifying payment receipt with Polish banking gateway.",
                ex);
        }
        catch (TimeoutException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway receipt verification request timed out.",
                ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway receipt verification request timed out.",
                ex);
        }
        catch (JsonException ex)
        {
            throw new BankingGatewayIntegrationException(
                "Polish banking gateway returned malformed JSON for receipt verification.",
                ex);
        }
    }
}
