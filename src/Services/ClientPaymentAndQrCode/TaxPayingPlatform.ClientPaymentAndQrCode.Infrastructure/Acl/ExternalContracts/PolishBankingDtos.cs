namespace TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl.ExternalContracts;

internal sealed class PRZELEW_QR_REQ_DTO
{
    public string NRB_MIKRO { get; init; } = string.Empty;
    public string KWOTA_PLN { get; init; } = string.Empty;
    public string KOD_URZ { get; init; } = string.Empty;
    public string CIAG_QR { get; init; } = string.Empty;
    public string DATA_TERM { get; init; } = string.Empty;
}

internal sealed class PRZELEW_QR_ODP_DTO
{
    public int KOD_BL { get; init; }
    public string NR_REF_BANK { get; init; } = string.Empty;
}

internal sealed class POTW_ZUS_ODP_DTO
{
    public int KOD_BL { get; init; }
    public string NR_POTW { get; init; } = string.Empty;
    public string DATA_POTW { get; init; } = string.Empty;
}
