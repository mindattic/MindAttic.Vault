using System.Net.Http.Headers;
using System.Text.Json;

namespace MindAttic.Vault.Credentials;

/// <summary>How a key test came out.</summary>
public enum KeyTestOutcome
{
    /// <summary>The provider accepted the key.</summary>
    Ok,
    /// <summary>The provider refused the key (401/402/403/429, or a check that answered "not valid").</summary>
    KeyFailed,
    /// <summary>No free authenticated call is known for this provider.</summary>
    NotAvailable,
    /// <summary>Network trouble or an unexpected status: the key isn't blamed.</summary>
    Inconclusive,
}

/// <summary>
/// A key test's result. Its message names the provider and status, never the key; <paramref name="FixUrl"/> is
/// the page that fixes a refusal (the provider's keys or billing page).
/// </summary>
public sealed record KeyTestResult(KeyTestOutcome Outcome, string Message, KeyFailureKind? FailureKind = null, TimeSpan? RetryAfter = null, string? FixUrl = null);

/// <summary>One cheap authenticated call per provider, to see whether a key works.</summary>
public interface IKeyTester
{
    bool CanTest(string providerId);
    Task<KeyTestResult> TestAsync(string providerId, string key, CancellationToken cancellationToken = default);
}

/// <summary>
/// One probe for every provider, driven by <see cref="ProviderCatalog"/>: the catalog's
/// <see cref="ProviderInfo.KeyCheckRequest"/> (<c>GET /path</c> on the base URL's host) or else
/// <c>GET {BaseUrl}/models</c>, with the key as a bearer token. Overrides: <c>claude</c> sends <c>x-api-key</c> and
/// <c>anthropic-version</c>; <c>cohere</c> POSTs <c>/v1/check-api-key</c> and reads <c>valid</c>; <c>deepseek</c>,
/// <c>kimi</c> and <c>openrouter</c> read their balance call through <see cref="ProviderBalance"/>; <c>elevenlabs</c>
/// sends <c>xi-api-key</c>; <c>perplexity</c> has no call that doesn't spend credit, so it says so. An accepted
/// <c>grok</c> key also reads the team's prepaid balance with the management key and team id Vault keeps under
/// <see cref="ProviderBalance.GrokManagementProvider"/> and <see cref="ProviderBalance.GrokTeamProvider"/>. Refusals
/// are classified from status plus the provider's error code by <see cref="KeyDiagnosis.Classify"/>. Outbound HTTPS only, through an injectable handler.
/// </summary>
public sealed class KeyProbe : IKeyTester
{
    public const string AnthropicVersion = "2023-06-01";

    private sealed record Probe(HttpMethod Method, Uri Url, Action<HttpRequestHeaders, string> Authorize, Func<JsonElement, KeyTestResult?>? ReadBody = null);

    private sealed record Override(Func<ProviderInfo, Probe?>? Build, string? NotCheckable = null);

    private static readonly Action<HttpRequestHeaders, string> Bearer = (h, key) => h.Authorization = new AuthenticationHeaderValue("Bearer", key);

    private static readonly Dictionary<string, Override> Overrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude"] = new(p => On(p, HttpMethod.Get, "/v1/models", (h, key) =>
        {
            h.Add("x-api-key", key);
            h.Add("anthropic-version", AnthropicVersion);
        })),
        ["cohere"] = new(p => On(p, HttpMethod.Post, "/v1/check-api-key", Bearer, body =>
            body.TryGetProperty("valid", out var valid) && valid.ValueKind == JsonValueKind.False
                ? new(KeyTestOutcome.KeyFailed, $"{p.DisplayName} says the key isn't valid", KeyFailureKind.Auth, FixUrl: KeyDiagnosis.FixUrlFor(p, KeyFailureKind.Auth))
                : null)),
        ["deepseek"] = new(p => On(p, HttpMethod.Get, "/user/balance", Bearer, body => ProviderBalance.DeepSeek(p, body))),
        ["kimi"] = new(p => On(p, HttpMethod.Get, "/v1/users/me/balance", Bearer, body => ProviderBalance.Kimi(p, body))),
        ["openrouter"] = new(p => On(p, HttpMethod.Get, "/api/v1/key", Bearer, body => ProviderBalance.OpenRouter(p, body))),
        ["elevenlabs"] = new(_ => new(HttpMethod.Get, new Uri("https://api.elevenlabs.io/v1/models"), (h, key) => h.Add("xi-api-key", key))),
        ["perplexity"] = new(null, "Perplexity has no free key check: every call it offers spends credit, so the key wasn't tested"),
    };

    private readonly HttpClient http;
    private readonly Func<string, string?>? firstKey;

    /// <param name="handler">The HTTP handler; a fresh socket handler when null.</param>
    /// <param name="timeout">How long a provider gets to answer; 15 seconds when null.</param>
    /// <param name="firstKey">The first enabled key Vault holds for a provider id, or null; used for Grok's balance.</param>
    public KeyProbe(HttpMessageHandler? handler = null, TimeSpan? timeout = null, Func<string, string?>? firstKey = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler(), disposeHandler: handler is null) { Timeout = timeout ?? TimeSpan.FromSeconds(15) };
        this.firstKey = firstKey;
    }

    public bool CanTest(string providerId) => ProbeFor(ProviderCatalog.Get(providerId)) is not null;

    /// <summary>
    /// The exact request <see cref="TestAsync"/> sends for this provider, as a curl command line (method, URL and
    /// auth headers), with <paramref name="key"/> in it as given: pass <see cref="Mask"/>'s result to show it, the
    /// real key to copy it. Null when the provider has no key check.
    /// </summary>
    public static string? CurlCommand(string providerId, string key)
    {
        if (ProbeFor(ProviderCatalog.Get(providerId)) is not { } probe) return null;
        using var request = new HttpRequestMessage(probe.Method, probe.Url);
        probe.Authorize(request.Headers, key.Trim());
        var headers = request.Headers.Select(h => $" -H \"{h.Key}: {string.Join(", ", h.Value)}\"");
        return $"curl -X {probe.Method.Method} \"{probe.Url.AbsoluteUri}\"{string.Concat(headers)}";
    }

    /// <summary>A key safe to show: its first and last four characters around "...", or "****" when it's too short to reveal any.</summary>
    public static string Mask(string key)
    {
        var trimmed = key.Trim();
        return trimmed.Length >= 12 ? $"{trimmed[..4]}...{trimmed[^4..]}" : "****";
    }

    public async Task<KeyTestResult> TestAsync(string providerId, string key, CancellationToken cancellationToken = default)
    {
        var provider = ProviderCatalog.Get(providerId);
        if (Overrides.TryGetValue(provider.Id, out var o) && o.NotCheckable is { } why) return new(KeyTestOutcome.NotAvailable, why);
        if (ProbeFor(provider) is not { } probe) return new(KeyTestOutcome.NotAvailable, "Test not available");
        if (string.IsNullOrWhiteSpace(key)) return new(KeyTestOutcome.KeyFailed, "No key to test", KeyFailureKind.Auth, FixUrl: provider.KeyPageUrl);

        using var request = new HttpRequestMessage(probe.Method, probe.Url);
        probe.Authorize(request.Headers, key.Trim());
        try
        {
            var completion = probe.ReadBody is null ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
            using var response = await http.SendAsync(request, completion, cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                if (probe.ReadBody is not null && await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } body
                    && probe.ReadBody(body) is { } verdict)
                    return verdict;
                KeyTestResult accepted = new(KeyTestOutcome.Ok, $"{provider.DisplayName} accepted the key (HTTP {status})");
                return provider.Id == "grok" ? await WithGrokBalanceAsync(provider, accepted, cancellationToken).ConfigureAwait(false) : accepted;
            }
            var error = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            if (KeyDiagnosis.Classify(provider, status, error) is { Failure: { } kind } diagnosis)
            {
                var retryAfter = response.Headers.RetryAfter?.Delta
                                 ?? (response.Headers.RetryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
                return new(KeyTestOutcome.KeyFailed, $"{provider.DisplayName} refused the key (HTTP {status}, {diagnosis.Plain})", kind, retryAfter, diagnosis.FixUrl);
            }
            return new(KeyTestOutcome.Inconclusive, $"{provider.DisplayName} answered HTTP {status}; the key wasn't blamed");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(KeyTestOutcome.Inconclusive, $"{provider.DisplayName} didn't answer in time; the key wasn't blamed");
        }
        catch (HttpRequestException)
        {
            // Never the exception's message: it can carry the request URL.
            return new(KeyTestOutcome.Inconclusive, $"Couldn't reach {provider.DisplayName}; the key wasn't blamed");
        }
    }

    // No management key or team id kept: the plain "accepted". A management API failure keeps the Ok and says so.
    private async Task<KeyTestResult> WithGrokBalanceAsync(ProviderInfo provider, KeyTestResult accepted, CancellationToken cancellationToken)
    {
        if (firstKey?.Invoke(ProviderBalance.GrokManagementProvider) is not { } managementKey || string.IsNullOrWhiteSpace(managementKey)
            || firstKey(ProviderBalance.GrokTeamProvider) is not { } team || string.IsNullOrWhiteSpace(team))
            return accepted;
        var unavailable = accepted with { Message = accepted.Message + "; balance unavailable" };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ProviderBalance.GrokBalanceUrl(team));
            Bearer(request.Headers, managementKey.Trim());
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return unavailable;
            return await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } body
                   && ProviderBalance.Grok(provider, body) is { } verdict
                ? verdict
                : unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return unavailable;
        }
        catch (HttpRequestException)
        {
            return unavailable;
        }
    }

    private static Probe? ProbeFor(ProviderInfo provider)
    {
        if (Overrides.TryGetValue(provider.Id, out var o)) return o.Build?.Invoke(provider);
        if (BaseUri(provider) is not { } baseUri || provider.AuthStyle?.Contains("Bearer", StringComparison.OrdinalIgnoreCase) != true) return null;
        if (CheckPath(provider.KeyCheckRequest) is { } path) return new(HttpMethod.Get, new Uri(baseUri, path), Bearer);
        return new(HttpMethod.Get, new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/models"), Bearer);
    }

    private static Probe? On(ProviderInfo provider, HttpMethod method, string path, Action<HttpRequestHeaders, string> authorize, Func<JsonElement, KeyTestResult?>? readBody = null) =>
        BaseUri(provider) is { } baseUri ? new(method, new Uri(baseUri, path), authorize, readBody) : null;

    // The catalog's base URL can trail a note ("https://api.cerebras.ai/v1 (unverified)"): its first word is the URL.
    private static Uri? BaseUri(ProviderInfo provider) =>
        provider.BaseUrl?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } url
        && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    // "GET /v1/models (unverified)" -> "/v1/models"; anything but a GET of a rooted path is ignored.
    private static string? CheckPath(string? keyCheckRequest)
    {
        var words = keyCheckRequest?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words is { Length: >= 2 } && words[0] == "GET" && words[1].StartsWith('/') ? words[1] : null;
    }

    private static async Task<JsonElement?> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            return document.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
