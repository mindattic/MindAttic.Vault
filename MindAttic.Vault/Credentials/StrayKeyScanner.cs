using System.Collections;

namespace MindAttic.Vault.Credentials;

/// <summary>An LLM key set as a user or machine environment variable instead of in Vault. Holds no key value.</summary>
public sealed record StrayKey(string Variable, EnvironmentVariableTarget Scope, string ProviderId)
{
    /// <summary>The one-line PowerShell command that removes the variable (machine scope needs an elevated prompt).</summary>
    public string RemovalCommand => $"[Environment]::SetEnvironmentVariable('{Variable}', $null, '{Scope}')";
}

/// <summary>
/// Finds LLM keys living outside Vault: user and machine environment variables named for an LLM provider, the
/// known ones (<c>OPENAI_API_KEY</c>, <c>DEEPSEEK_API_KEY</c>) and app-specific ones built on their prefix
/// (<c>OPENAI_TUTOR_API_KEY</c>, <c>OPENAI_IDIOTPROOF_API_KEY</c>).
/// </summary>
public static class StrayKeyScanner
{
    private const string Suffix = "_API_KEY";

    private static readonly EnvironmentVariableTarget[] Scopes = { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine };

    /// <summary>Every LLM key variable set in the user or machine environment, user first, then by name.</summary>
    public static IReadOnlyList<StrayKey> Find(Func<EnvironmentVariableTarget, IDictionary>? readScope = null)
    {
        readScope ??= Environment.GetEnvironmentVariables;
        var found = new List<StrayKey>();
        foreach (var scope in Scopes)
        {
            IDictionary variables;
            try
            {
                variables = readScope(scope);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (DictionaryEntry entry in variables)
            {
                if (entry.Key is not string name || string.IsNullOrWhiteSpace(entry.Value as string)) continue;
                if (ProviderFor(name) is { } provider) found.Add(new StrayKey(name, scope, provider));
            }
        }
        return found
            .OrderBy(s => s.Scope == EnvironmentVariableTarget.User ? 0 : 1)
            .ThenBy(s => s.Variable, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The LLM provider a variable's name holds a key for, or null when it isn't an LLM key variable.</summary>
    public static string? ProviderFor(string variable)
    {
        if (string.IsNullOrWhiteSpace(variable)) return null;
        if (KeyImporter.EnvironmentVariables.TryGetValue(variable, out var known)) return IsLlm(known) ? known : null;
        if (!variable.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var underscore = variable.IndexOf('_');
        if (underscore <= 0) return null;
        return KeyImporter.EnvironmentVariables.TryGetValue(variable[..underscore] + Suffix, out var provider) && IsLlm(provider) ? provider : null;
    }

    private static bool IsLlm(string providerId) => ProviderCatalog.Get(providerId).Category == ProviderCategory.Llm;
}
