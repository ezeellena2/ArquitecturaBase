using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Arca;

public static class ArcaRegistryErrors
{
    private const string BackgroundQuotaCode = "Arca.Registry.BackgroundQuotaReached";
    private const string RetryAtUtcKey = "retryAtUtc";

    public static readonly Error CuitInvalid = Error.Validation("Arca.Registry.CuitInvalid", "The CUIT to look up is not valid.");
    public static readonly Error VatConditionUnclear = Error.Validation("Arca.Registry.VatConditionUnclear", "The constancia has errors in what decides the VAT condition.");
    public static readonly Error PersonNotFound = Error.NotFound("Arca.Registry.PersonNotFound", "ARCA has no registry data for that CUIT.");
    public static readonly Error TooManyLookups = Error.TooManyRequests("Arca.Registry.TooManyLookups", "Too many new CUITs were looked up in ARCA in the last minute.");

    public static Error BackgroundQuotaReached(DateTime retryAtUtc) =>
        Error.TooManyRequests(BackgroundQuotaCode, "The background registry lookup limit was reached.",
            new Dictionary<string, object?> { [RetryAtUtcKey] = retryAtUtc });

    public static DateTime? BackgroundRetryAtUtc(Error error) =>
        error.Code == BackgroundQuotaCode && error.Metadata?.TryGetValue(RetryAtUtcKey, out var retryAt) == true
            && retryAt is DateTime retryAtUtc
            ? retryAtUtc
            : null;
}
