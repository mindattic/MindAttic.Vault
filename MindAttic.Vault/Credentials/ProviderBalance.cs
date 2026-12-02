using System.Globalization;
using System.Text.Json;

namespace MindAttic.Vault.Credentials;

/// <summary>
/// Reads remaining credit from the providers that expose it (<see cref="ProviderInfo.BalanceRequest"/>) and turns it
/// into a key test verdict: the balance is shown, and a balance at or below the provider's cutoff is "out of credits"
/// (<see cref="KeyFailureKind.Quota"/>). Grok's balance needs a management key and team id, kept in Vault as the first
/// key of <see cref="GrokManagementProvider"/> and <see cref="GrokTeamProvider"/>.
/// </summary>
public static class ProviderBalance
{
    /// <summary>The Vault provider id whose first enabled key is the xAI management key.</summary>
    public const string GrokManagementProvider = "grok-management";

    /// <summary>The Vault provider id whose first enabled key is the xAI team id.</summary>
    public const string GrokTeamProvider = "grok-team";

    /// <summary>The xAI management API call that reads a team's prepaid balance.</summary>
    public static Uri GrokBalanceUrl(string teamId) =>
        new($"https://management-api.x.ai/v1/billing/teams/{Uri.EscapeDataString(teamId.Trim())}/prepaid/balance");

    /// <summary>DeepSeek <c>/user/balance</c>: <c>is_available</c>, <c>balance_infos[0].total_balance</c> and <c>currency</c>.</summary>
    public static KeyTestResult? DeepSeek(ProviderInfo provider, JsonElement body)
    {
        var info = body.TryGetProperty("balance_infos", out var infos) && infos.ValueKind == JsonValueKind.Array && infos.GetArrayLength() > 0
            ? infos[0] : (JsonElement?)null;
        var amount = info is { } i ? Number(i, "total_balance") : null;
        var currency = info is { } c && c.TryGetProperty("currency", out var cur) && cur.ValueKind == JsonValueKind.String ? cur.GetString() : null;
        var unavailable = body.TryGetProperty("is_available", out var available) && available.ValueKind == JsonValueKind.False;
        return Verdict(provider, amount, currency, unavailable || amount < 0);
    }

    /// <summary>Kimi <c>/v1/users/me/balance</c>: <c>data.available_balance</c>, which blocks calls at or below zero.</summary>
    public static KeyTestResult? Kimi(ProviderInfo provider, JsonElement body)
    {
        var amount = body.TryGetProperty("data", out var data) ? Number(data, "available_balance") : null;
        return Verdict(provider, amount, null, amount <= 0);
    }

    /// <summary>OpenRouter <c>/api/v1/key</c>: <c>data.limit_remaining</c> in USD, null when the key has no limit.</summary>
    public static KeyTestResult? OpenRouter(ProviderInfo provider, JsonElement body)
    {
        var amount = body.TryGetProperty("data", out var data) ? Number(data, "limit_remaining") : null;
        return Verdict(provider, amount, "USD", amount <= 0);
    }

    /// <summary>xAI prepaid balance: <c>total.val</c> in USD cents.</summary>
    public static KeyTestResult? Grok(ProviderInfo provider, JsonElement body)
    {
        var amount = body.TryGetProperty("total", out var total) ? Number(total, "val") / 100m : null;
        return Verdict(provider, amount, "USD", amount < 0);
    }

    /// <summary>The verdict for a read balance, or null when there's nothing to add to a plain "accepted".</summary>
    public static KeyTestResult? Verdict(ProviderInfo provider, decimal? amount, string? unit, bool outOfCredits)
    {
        var shown = amount is { } a ? $" (balance {Format(a, unit)})" : "";
        if (outOfCredits)
            return new(KeyTestOutcome.KeyFailed, $"{provider.DisplayName} accepted the key but the account is out of credits{shown}",
                KeyFailureKind.Quota, FixUrl: KeyDiagnosis.FixUrlFor(provider, KeyFailureKind.Quota));
        return amount is null ? null : new(KeyTestOutcome.Ok, $"{provider.DisplayName} accepted the key{shown}");
    }

    private static string Format(decimal amount, string? unit) =>
        amount.ToString("0.00", CultureInfo.InvariantCulture) + (string.IsNullOrWhiteSpace(unit) ? "" : " " + unit);

    // Providers send money as a JSON number or a numeric string ("12.50").
    private static decimal? Number(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) return number;
        return value.ValueKind == JsonValueKind.String
               && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }
}
