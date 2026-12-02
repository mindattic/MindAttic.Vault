using System.Text;
using System.Text.Json;

namespace MindAttic.Vault.Credentials;

/// <summary>
/// A probe result in plain words: what is wrong with the key (null when nothing is) and the page that fixes
/// it, the provider's keys page or its billing page.
/// </summary>
public sealed record KeyDiagnosis(KeyFailureKind? Failure, string Plain, string? FixUrl)
{
    public bool IsOk => Failure is null;

    public static KeyDiagnosis Ok { get; } = new(null, "working", null);

    public static KeyDiagnosis For(ProviderInfo provider, KeyFailureKind failure) =>
        new(failure, Describe(failure), FixUrlFor(provider, failure));

    /// <summary>
    /// Classifies a refused call from its status and the provider's error code and message, or returns null
    /// when the response doesn't blame the key (a 5xx, or a 400/404 that names no key, account or billing cause).
    /// </summary>
    public static KeyDiagnosis? Classify(ProviderInfo provider, int status, JsonElement? body = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (status is >= 200 and < 300) return Ok;
        if (status is < 400 or >= 500) return null;
        var signals = Signals(body);
        var failure = FromSignals(signals) ?? status switch
        {
            401 => KeyFailureKind.Auth,
            402 => KeyFailureKind.Quota,
            403 => KeyFailureKind.Blocked,
            429 => KeyFailureKind.RateLimited,
            _ => (KeyFailureKind?)null,
        };
        return failure is { } kind ? For(provider, kind) : null;
    }

    /// <summary>The fix page: billing for credit and spend problems (keys page when billing isn't known), else the keys page.</summary>
    public static string? FixUrlFor(ProviderInfo provider, KeyFailureKind failure) => failure switch
    {
        KeyFailureKind.Quota or KeyFailureKind.SpendCap or KeyFailureKind.RateLimited => provider.BillingUrl ?? provider.KeyPageUrl,
        _ => provider.KeyPageUrl,
    };

    public static string Describe(KeyFailureKind failure) => failure switch
    {
        KeyFailureKind.Auth => "wrong or revoked",
        KeyFailureKind.AccountNotFound => "account not found",
        KeyFailureKind.Quota => "out of credits",
        KeyFailureKind.SpendCap => "spend cap reached",
        KeyFailureKind.RateLimited => "rate limited",
        KeyFailureKind.WrongRegion => "wrong region or platform",
        KeyFailureKind.Blocked => "blocked or no permission",
        _ => failure.ToString(),
    };

    // Most specific first: a 429 that says "spend limit" or "credit" is not a plain rate limit.
    private static readonly (KeyFailureKind Kind, string[] Words)[] Rules =
    {
        (KeyFailureKind.SpendCap, new[] { "spend_limit", "spend limit", "spending limit", "spend cap", "usage limit", "openrouter_key_limit", "in_flight_budget" }),
        (KeyFailureKind.Quota, new[] { "credit", "insufficient_quota", "insufficient balance", "insufficient_balance", "billing", "arrearage", "allocationquota", "prepay", "payment required" }),
        (KeyFailureKind.AccountNotFound, new[] { "user not found", "account not found", "account_not_found", "organization not found", "no such organization", "account_deactivated" }),
        (KeyFailureKind.WrongRegion, new[] { "region", "location is not supported", "country", "territory", "401002" }),
        (KeyFailureKind.Auth, new[] { "invalid_api_key", "api_key_invalid", "invalidapikey", "invalid api key", "invalid x-api-key", "incorrect api key", "api key not valid", "authentication_error", "unauthorized" }),
        (KeyFailureKind.Blocked, new[] { "permission", "forbidden", "blocked", "restricted", "suspended", "leaked" }),
        (KeyFailureKind.RateLimited, new[] { "rate limit", "rate_limit", "ratequota", "throttl", "resource_exhausted", "too many requests" }),
    };

    private static KeyFailureKind? FromSignals(string signals)
    {
        if (signals.Length == 0) return null;
        foreach (var (kind, words) in Rules)
            if (words.Any(w => signals.Contains(w, StringComparison.Ordinal))) return kind;
        return null;
    }

    // Every string and number in the error body, lowercased: providers put the code in error.code, error.type,
    // error.status, error.details[].reason, metadata.limit_source, detail or message, so all of them count.
    private static string Signals(JsonElement? body)
    {
        if (body is not { } root) return "";
        var text = new StringBuilder();
        Collect(root, text, 0);
        return text.ToString().ToLowerInvariant();
    }

    private static void Collect(JsonElement element, StringBuilder text, int depth)
    {
        if (depth > 6 || text.Length > 4096) return;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Collect(property.Value, text, depth + 1);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Collect(item, text, depth + 1);
                break;
            case JsonValueKind.String:
            case JsonValueKind.Number:
                text.Append(element.ToString()).Append(' ');
                break;
        }
    }
}
