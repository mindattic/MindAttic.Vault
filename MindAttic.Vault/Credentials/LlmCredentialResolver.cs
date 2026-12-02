namespace MindAttic.Vault.Credentials;

/// <summary>
/// LLM credential resolver. Reads keys only from the Vault store
/// (<see cref="LlmCredentialStore"/> at <c>%APPDATA%\MindAttic\LLM\</c>);
/// .NET configuration (User Secrets, environment variables, App Service
/// settings) is never consulted for LLM keys.
///
/// <para>This is the type apps should inject (replaces direct dependency on
/// <see cref="LlmCredentialStore"/>). The DI registration in
/// <c>AddMindAtticVault(IConfiguration)</c> wires it automatically.</para>
///
/// <para>Tests that need a key without touching the store pass an explicit
/// in-code key through <see cref="Resolution.KeyResolver.Explicit"/>.</para>
/// </summary>
public sealed class LlmCredentialResolver : CompositeCredentialStore
{
    /// <summary>Constructs a resolver over the Vault <paramref name="fileStore"/>.</summary>
    /// <param name="fileStore">The Vault LLM store. Required.</param>
    public LlmCredentialResolver(LlmCredentialStore fileStore)
        : base(fileStore ?? throw new ArgumentNullException(nameof(fileStore))) { }
}
