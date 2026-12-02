using Microsoft.Extensions.Configuration;
using MindAttic.Vault.Configuration;
using MindAttic.Vault.Credentials;

namespace MindAttic.Vault.Resolution;

/// <summary>
/// Chained credential resolver. Each delegate is tried in order; the first
/// non-empty value wins. Keys come from the Vault store; an explicit in-code
/// key is for tests only. Environment variables are never read:
///
/// <code>
///   explicit (tests) &gt; vault store
/// </code>
///
/// <para>Build one with <see cref="From"/> + <see cref="Then"/>, or use the
/// convenience helpers (<see cref="Explicit"/>, <see cref="FromStore"/>,
/// <see cref="FromConfiguration"/>) to wire common steps.</para>
///
/// <para>A throwing step is treated as "no value" so a misbehaving step can't
/// kill the chain. All values are trimmed before being returned.</para>
/// </summary>
public sealed class KeyResolver
{
    private readonly List<Func<string, string?>> resolvers = new();

    /// <summary>Start a new chain with an initial resolver step.</summary>
    /// <param name="resolver">The first step. Required.</param>
    /// <returns>A new <see cref="KeyResolver"/> with the step appended.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolver"/> is null.</exception>
    public static KeyResolver From(Func<string, string?> resolver) => new KeyResolver().Then(resolver);

    /// <summary>Append a step to the chain.</summary>
    /// <param name="resolver">The step to append. Required.</param>
    /// <returns>This instance, for fluent chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolver"/> is null.</exception>
    public KeyResolver Then(Func<string, string?> resolver)
    {
        if (resolver is null) throw new ArgumentNullException(nameof(resolver));
        resolvers.Add(resolver);
        return this;
    }

    /// <summary>Resolve a provider id by walking the chain.</summary>
    /// <param name="providerId">
    /// Provider id (e.g. <c>"claude"</c>). Empty/whitespace returns <c>null</c>.
    /// </param>
    /// <returns>
    /// The first non-empty value from any step (trimmed), or <c>null</c> if
    /// nothing matched.
    /// </returns>
    public string? Resolve(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId)) return null;
        foreach (var step in resolvers)
        {
            string? value;
            // A throwing step is treated as "no value" so a misbehaving step
            // (e.g. a network-backed lookup that timed out) doesn't kill the chain.
            try { value = step(providerId); }
            catch { value = null; }
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return null;
    }

    // ── convenience step builders ───────────────────────────────────────────────

    /// <summary>
    /// Step that returns a single hard-coded value when the resolver's
    /// provider id matches <paramref name="forProviderId"/>. For tests only;
    /// production keys come from the Vault store.
    /// </summary>
    /// <param name="forProviderId">The provider id this step matches. Case-insensitive.</param>
    /// <param name="value">The value to return on match. Empty/whitespace yields no match.</param>
    public static Func<string, string?> Explicit(string forProviderId, string? value) =>
        id => string.Equals(id, forProviderId, StringComparison.OrdinalIgnoreCase)
              && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    /// <summary>
    /// Step that delegates to a <see cref="ICredentialStore"/> (e.g. the LLM or
    /// broker keyring). A null store yields no match.
    /// </summary>
    /// <param name="store">The credential store to query.</param>
    public static Func<string, string?> FromStore(ICredentialStore store) =>
        id => store?.GetKey(id);

    /// <summary>
    /// Step that reads <c>{bucketSection}:{providerId}:apiKey</c> from
    /// <paramref name="configuration"/>. Use
    /// <see cref="VaultConfigurationKeys.LlmSection"/> or
    /// <see cref="VaultConfigurationKeys.BrokersSection"/> for the standard
    /// MindAttic schema, or any custom path you have set up.
    /// </summary>
    /// <param name="configuration">The configuration root. Required.</param>
    /// <param name="bucketSection">Colon-delimited section path. Required.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="configuration"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="bucketSection"/> is null/whitespace.</exception>
    public static Func<string, string?> FromConfiguration(IConfiguration configuration, string bucketSection)
    {
        if (configuration is null) throw new ArgumentNullException(nameof(configuration));
        if (string.IsNullOrWhiteSpace(bucketSection))
            throw new ArgumentException("Bucket section is required.", nameof(bucketSection));

        return id =>
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var path = VaultConfigurationKeys.ProviderApiKeyPath(bucketSection, id);
            return configuration[path];
        };
    }
}
