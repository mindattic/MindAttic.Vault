namespace MindAttic.Vault.Credentials;

/// <summary>What kind of service a provider is; Vault.Desktop's Keys tab groups by it.</summary>
public enum ProviderCategory { Llm, Broker, Media, Tts, Other }

/// <summary>One provider every MindAttic app can share keys for.</summary>
/// <param name="Id">Canonical lowercase id (e.g. <c>claude</c>).</param>
/// <param name="DisplayName">Name shown in the UI.</param>
/// <param name="Category">Grouping on the Keys tab.</param>
/// <param name="Bucket">Credential bucket folder under <c>%APPDATA%\MindAttic\</c> holding its keys (LLM for every API key except brokers).</param>
/// <param name="KeyPageUrl">Where to get a key, or null.</param>
/// <param name="Aliases">Other ids that mean the same provider (merged on read).</param>
/// <param name="BaseUrl">The provider's API base URL, or null when not yet researched (M.VALT-T200).</param>
/// <param name="AuthStyle">How the key goes on the wire (e.g. <c>Bearer</c>, <c>x-api-key</c>), or null.</param>
/// <param name="KeyCheckRequest">A cheap request that proves a key works (e.g. <c>GET /v1/models</c>), or null.</param>
/// <param name="BalanceRequest">The request that reads remaining credit, or null when the provider has none.</param>
/// <param name="ErrorCodeMap">How to tell invalid key, no credits, spend cap and rate limit apart by status/code, or null.</param>
/// <param name="BillingUrl">Where to see or top up billing, or null when only <see cref="KeyPageUrl"/> is known.</param>
public sealed record ProviderInfo(
    string Id,
    string DisplayName,
    ProviderCategory Category,
    string Bucket,
    string? KeyPageUrl,
    IReadOnlyList<string> Aliases,
    string? BaseUrl = null,
    string? AuthStyle = null,
    string? KeyCheckRequest = null,
    string? BalanceRequest = null,
    string? ErrorCodeMap = null,
    string? BillingUrl = null);

/// <summary>
/// The one list of providers for the whole workspace. Aliases (<c>anthropic</c>, <c>google</c>,
/// <c>xai</c>) resolve to their canonical id so their keys merge into one named list. Unknown ids
/// pass through unchanged as their own provider, in their family's bucket when they extend a known id
/// (<c>alpaca-paper</c> → Broker), otherwise in the LLM bucket.
/// </summary>
public static class ProviderCatalog
{
    /// <summary>Every known provider.</summary>
    public static IReadOnlyList<ProviderInfo> All { get; } = new ProviderInfo[]
    {
        // claude-api: the id Legion 24 used for Claude; LLM\providers.json still holds an entry under it (M.VALT-T70).
        new("claude",     "Claude",     ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://console.anthropic.com/settings/keys", new[] { "anthropic", "claude-api" },
            BaseUrl: "https://api.anthropic.com", AuthStyle: "x-api-key (or Bearer) + anthropic-version",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: null,
            ErrorCodeMap: "401 authentication_error (key invalid); 402 billing_error (no credits); 403 permission_error; 429 rate_limit_error; 429 with error.details.error_code: enforced_spend_limit_reached = spend cap (no retry-after); 400 = user-set spend limit",
            BillingUrl: "https://platform.claude.com/settings/billing"),
        new("openai",     "OpenAI",     ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.openai.com/api-keys", Array.Empty<string>(),
            BaseUrl: "https://api.openai.com/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: null,
            ErrorCodeMap: "401 invalid key / wrong org / IP; 429 error.code credit_balance_exhausted (no credits) or organization_spend_limit_exceeded; else rate limit (Retry-After)",
            BillingUrl: "https://platform.openai.com/settings/organization/billing/overview"),
        new("gemini",     "Gemini",     ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://aistudio.google.com/app/apikey", new[] { "google" },
            BaseUrl: "https://generativelanguage.googleapis.com/v1beta/openai/", AuthStyle: "Bearer (native: x-goog-api-key)",
            KeyCheckRequest: "GET /v1beta/openai/models", BalanceRequest: null,
            ErrorCodeMap: "400 INVALID_ARGUMENT / API_KEY_INVALID (key invalid, seen live); 403 PERMISSION_DENIED (leaked key, unpaid billing, verification); 402 depleted prepay; 429 RESOURCE_EXHAUSTED",
            BillingUrl: null),
        new("deepseek",   "DeepSeek",   ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.deepseek.com/api_keys", Array.Empty<string>(),
            BaseUrl: "https://api.deepseek.com", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /user/balance (doubles as the balance check)", BalanceRequest: "GET /user/balance: is_available, balance_infos[].total_balance, currency",
            ErrorCodeMap: "401 authentication_error (key invalid); out of credits = 200 with is_available:false (seen live, not 402); 402 insufficient balance; 429 rate limit",
            BillingUrl: null),
        new("kimi",       "Kimi",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.moonshot.ai/console/api-keys", new[] { "moonshot" },
            BaseUrl: "https://api.moonshot.ai/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: "GET /v1/users/me/balance: data.available_balance (<= 0 blocks calls), data.cash_balance (may be negative)",
            ErrorCodeMap: "401 also when a .ai platform key is used on .com or the reverse",
            BillingUrl: null),
        new("mistral",    "Mistral",    ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://console.mistral.ai/api-keys", Array.Empty<string>(),
            BaseUrl: "https://api.mistral.ai", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: null,
            ErrorCodeMap: "401 {detail: \"Invalid API Key\"} (key invalid, seen live)",
            BillingUrl: "https://admin.mistral.ai/organization/billing"),
        new("grok",       "Grok",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://console.x.ai", new[] { "xai" },
            BaseUrl: "https://api.x.ai/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: "GET https://management-api.x.ai/v1/billing/teams/{team_id}/prepaid/balance (needs a management key); total.val = USD cents",
            ErrorCodeMap: "400 invalid-argument (wrong key); 401 missing header; 403 permission-denied = out of credits or monthly spend cap (seen live; tell apart by the message); 429 rate limit",
            BillingUrl: null),
        new("meta",       "Meta",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://dev.meta.ai/products/meta-model-api/", new[] { "llama" },
            BaseUrl: "https://api.meta.ai/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models (unverified)", BalanceRequest: null,
            ErrorCodeMap: null,
            BillingUrl: null),
        new("qwen",       "Qwen",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, null, new[] { "dashscope", "alibaba" },
            BaseUrl: "https://dashscope-intl.aliyuncs.com (workspace domain preferred)", AuthStyle: "Bearer (unverified)",
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: "401 InvalidApiKey (also a wrong-region key: show a region hint); 403 Arrearage (overdue); 429 Throttling.RateQuota (rate); 429 Throttling.AllocationQuota / insufficient_quota (quota gone)",
            BillingUrl: null),
        new("step",       "Step",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.stepfun.ai", new[] { "stepfun" },
            BaseUrl: "https://api.stepfun.ai/v1 (global; China: https://api.stepfun.com/v1)", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models (unverified)", BalanceRequest: null,
            ErrorCodeMap: "keys work only on their own domain (unverified)",
            BillingUrl: null),
        new("hunyuan",    "Hunyuan",    ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://console.tencentcloud.com/tokenhub/apikey", new[] { "tencent" },
            BaseUrl: "https://tokenhub-intl.tencentcloudmaas.com/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: null,
            ErrorCodeMap: "401002 = key and base URL from different regions (Guangzhou vs Singapore); codes: https://www.tencentcloud.com/document/product/1300/82348",
            BillingUrl: "https://www.tencentcloud.com/document/product/1300/78936"),
        new("groq",      "Groq",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://console.groq.com/keys", Array.Empty<string>(),
            BaseUrl: "https://api.groq.com/openai/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /openai/v1/models", BalanceRequest: null,
            ErrorCodeMap: "401, 403, 429",
            BillingUrl: "https://console.groq.com/settings/billing"),
        new("perplexity", "Perplexity", ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://www.perplexity.ai/settings/api", Array.Empty<string>(),
            BaseUrl: "https://api.perplexity.ai", AuthStyle: "Bearer",
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: null,
            BillingUrl: "https://console.perplexity.ai/project/billing"),
        new("cohere",     "Cohere",     ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://dashboard.cohere.com/api-keys", Array.Empty<string>(),
            BaseUrl: "https://api.cohere.com", AuthStyle: "Bearer",
            KeyCheckRequest: "POST /v1/check-api-key (returns 200 {valid}; a bad key is 200 {valid:false}, not 401)", BalanceRequest: null,
            ErrorCodeMap: "check-api-key: 200 {valid:false} = key invalid (seen live); other routes 401 invalid; 402 billing limit; 429 (trial rate limit)",
            BillingUrl: "https://dashboard.cohere.com/billing"),
        new("openrouter", "OpenRouter", ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://openrouter.ai/keys", Array.Empty<string>(),
            BaseUrl: "https://openrouter.ai/api/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /api/v1/key (doubles as the balance check)", BalanceRequest: "GET /api/v1/key: data.limit_remaining, usage",
            ErrorCodeMap: "401 incl. \"User not found\" (account gone, seen live); 402 metadata.limit_source = openrouter_credits / openrouter_key_limit / openrouter_in_flight_budget; 429 rate_limit_exceeded",
            BillingUrl: "https://openrouter.ai/settings/credits"),
        new("ollama",     "Ollama",     ProviderCategory.Llm,    LlmCredentialStore.Bucket, null, Array.Empty<string>()),
        new("together",   "Together",   ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://api.together.ai/settings/api-keys", Array.Empty<string>(),
            BaseUrl: "https://api.together.xyz/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /v1/models", BalanceRequest: null,
            ErrorCodeMap: "401; 402 no credits; 403; 429",
            BillingUrl: "https://api.together.ai/settings/billing"),
        new("fireworks",  "Fireworks",  ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://fireworks.ai/account/api-keys", Array.Empty<string>(),
            BaseUrl: "https://api.fireworks.ai/inference/v1", AuthStyle: "Bearer",
            KeyCheckRequest: "GET /inference/v1/models", BalanceRequest: null,
            ErrorCodeMap: "401 code: UNAUTHORIZED (key invalid, seen live)",
            BillingUrl: null),
        new("glm",        "GLM",        ProviderCategory.Llm,    LlmCredentialStore.Bucket, null, new[] { "zai", "z-ai", "zhipu" },
            BaseUrl: "https://api.z.ai/api/paas/v4", AuthStyle: "Bearer",
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: null,
            BillingUrl: null),
        new("baidu",      "Baidu",      ProviderCategory.Llm,    LlmCredentialStore.Bucket, null, new[] { "qianfan", "ernie" },
            BaseUrl: "https://qianfan.baidubce.com/v2", AuthStyle: "Bearer (secondary sources)",
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: null,
            BillingUrl: null),
        new("mimo",       "MiMo",       ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.xiaomimimo.com", new[] { "xiaomi" },
            BaseUrl: "https://api.xiaomimimo.com/v1", AuthStyle: "api-key header or Bearer",
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: "Token Plan tp- keys are separate from pay-as-you-go keys",
            BillingUrl: null),
        new("minimax",    "MiniMax",    ProviderCategory.Llm,    LlmCredentialStore.Bucket, "https://platform.minimax.io/user-center/basic-information/interface-key", Array.Empty<string>(),
            BaseUrl: "https://api.minimax.io (unverified)", AuthStyle: null,
            KeyCheckRequest: null, BalanceRequest: null,
            ErrorCodeMap: null,
            BillingUrl: null),
        new("cerebras",   "Cerebras",   ProviderCategory.Llm,    LlmCredentialStore.Bucket, null, Array.Empty<string>(),
            BaseUrl: "https://api.cerebras.ai/v1 (unverified)", AuthStyle: "Bearer (unverified)",
            KeyCheckRequest: "GET /v1/models (unverified)", BalanceRequest: null,
            ErrorCodeMap: "401, 404, 429",
            BillingUrl: null),
        new("fal",        "fal",        ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://fal.ai/dashboard/keys", Array.Empty<string>()),
        new("ideogram",   "Ideogram",   ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://ideogram.ai/manage-api", Array.Empty<string>()),
        new("google-maps","Google Maps",ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://console.cloud.google.com/google/maps-apis/credentials", Array.Empty<string>()),
        new("here-maps",  "HERE Maps",  ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://platform.here.com/admin/apps", Array.Empty<string>()),
        // Declared by Prose (image/video generation) and TaxRateCollector (ZIP city lookup) (M.VALT-T70).
        new("stability",  "Stability AI", ProviderCategory.Other, LlmCredentialStore.Bucket, "https://platform.stability.ai/account/keys", Array.Empty<string>()),
        new("kling",      "Kling AI",   ProviderCategory.Other,  LlmCredentialStore.Bucket, null, Array.Empty<string>()),
        new("runway",     "Runway",     ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://dev.runwayml.com/", Array.Empty<string>()),
        new("usps",       "USPS",       ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://developers.usps.com/", Array.Empty<string>()),
        new("meshy-ai",   "Meshy.Ai",   ProviderCategory.Other,  LlmCredentialStore.Bucket, "https://www.meshy.ai/developers/keys", Array.Empty<string>()),
        new("alpaca",     "Alpaca",     ProviderCategory.Broker, BrokerCredentialStore.Bucket, "https://app.alpaca.markets/paper/dashboard/overview", Array.Empty<string>()),
        new("elevenlabs", "ElevenLabs", ProviderCategory.Tts,    LlmCredentialStore.Bucket, "https://elevenlabs.io/app/settings/api-keys", Array.Empty<string>()),
        new("jellyfin",   "Jellyfin",   ProviderCategory.Media,  LlmCredentialStore.Bucket, null, Array.Empty<string>()),
    };

    private static readonly Dictionary<string, ProviderInfo> ById = BuildIndex();

    private static Dictionary<string, ProviderInfo> BuildIndex()
    {
        var map = new Dictionary<string, ProviderInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in All)
        {
            map[p.Id] = p;
            foreach (var a in p.Aliases) map[a] = p;
        }
        return map;
    }

    /// <summary>The canonical id for <paramref name="id"/> (aliases resolved, trimmed, lowercased).</summary>
    public static string Normalize(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Provider id is required.", nameof(id));
        var trimmed = id.Trim();
        return ById.TryGetValue(trimmed, out var p) ? p.Id : trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// The catalog entry, or a synthesized entry for an unknown id. An unknown id in a known provider's
    /// family (<c>&lt;known-id&gt;-...</c>, e.g. <c>alpaca-paper</c>) takes that family's category and
    /// bucket, so a broker variant lands in the Broker bucket and its named-key lists find it; any other
    /// unknown id is its own provider in the LLM bucket.
    /// </summary>
    public static ProviderInfo Get(string id)
    {
        var canonical = Normalize(id);
        if (ById.TryGetValue(canonical, out var p)) return p;
        var family = FamilyOf(canonical);
        return family is null
            ? new ProviderInfo(canonical, canonical, ProviderCategory.Other, LlmCredentialStore.Bucket, null, Array.Empty<string>())
            : new ProviderInfo(canonical, canonical, family.Category, family.Bucket, family.KeyPageUrl, Array.Empty<string>());
    }

    // The known provider whose id or alias is the longest "<id>-" prefix of canonical, or null.
    private static ProviderInfo? FamilyOf(string canonical)
    {
        ProviderInfo? best = null;
        var bestLength = 0;
        foreach (var (key, info) in ById)
        {
            if (key.Length > bestLength
                && canonical.Length > key.Length + 1
                && canonical.StartsWith(key + "-", StringComparison.OrdinalIgnoreCase))
            {
                best = info;
                bestLength = key.Length;
            }
        }
        return best;
    }

    /// <summary>True when <paramref name="id"/> is a known id or alias.</summary>
    public static bool IsKnown(string id) => !string.IsNullOrWhiteSpace(id) && ById.ContainsKey(id.Trim());

    /// <summary>The canonical id followed by every alias, the ids whose stored keys belong to this provider.</summary>
    public static IReadOnlyList<string> IdsFor(string id)
    {
        var p = Get(id);
        return new[] { p.Id }.Concat(p.Aliases).ToList();
    }
}
