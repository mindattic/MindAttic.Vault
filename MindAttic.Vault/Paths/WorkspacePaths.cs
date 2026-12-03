using System.Text.Json;

namespace MindAttic.Vault.Paths;

/// <summary>
/// The machine's workspace root, Temp folder and Release folder, chosen at setup (M.ORCH-T2620, MAT-T550). The C# twin of
/// <c>mindattic-agent-standard\shared\paths.ps1</c>, so every app resolves them the same way. First match wins:
/// <list type="number">
///   <item><description>the environment variable (<c>MINDATTIC_WORKSPACE</c>, <c>MINDATTIC_TEMP</c>, <c>MINDATTIC_RELEASE</c>);</description></item>
///   <item><description><c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c> (<c>{ Workspace, TempFolder, ReleaseFolder }</c>);</description></item>
///   <item><description>today's default: <c>D:\Projects\MindAttic</c>, <c>R:\</c>, <c>&lt;Temp&gt;\Apps</c>.</description></item>
/// </list>
/// Paths come back without a trailing separator, except a drive root (<c>R:\</c>). Nothing is created.
/// </summary>
public static class WorkspacePaths
{
    /// <summary>Environment variable that names the workspace root.</summary>
    public const string WorkspaceEnvVar = "MINDATTIC_WORKSPACE";

    /// <summary>Environment variable that names the Temp folder.</summary>
    public const string TempEnvVar = "MINDATTIC_TEMP";

    /// <summary>The workspace root when neither the environment nor setup.json names one.</summary>
    public const string DefaultWorkspace = @"D:\Projects\MindAttic";

    /// <summary>The Temp folder when neither the environment nor setup.json names one.</summary>
    public const string DefaultTemp = @"R:\";

    /// <summary>Environment variable that names the Release folder.</summary>
    public const string ReleaseEnvVar = "MINDATTIC_RELEASE";

    /// <summary><c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c>, written by setup.</summary>
    public static string SetupFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MindAttic", "Setup", "setup.json");

    /// <summary>The folder that holds every MindAttic repo.</summary>
    public static string Workspace => Resolve(WorkspaceEnvVar, "Workspace", DefaultWorkspace, Environment.GetEnvironmentVariable, ReadSetupFile);

    /// <summary>The machine's Temp folder (scratch, caches, deployed apps).</summary>
    public static string Temp => Resolve(TempEnvVar, "TempFolder", DefaultTemp, Environment.GetEnvironmentVariable, ReadSetupFile);

    /// <summary>
    /// The Release folder: every app's one deployed Release build, flat, as <c>&lt;Release&gt;\&lt;repo&gt;</c>
    /// (MAT-T550). <c>MINDATTIC_RELEASE</c>, then setup.json <c>ReleaseFolder</c>, then <c>&lt;Temp&gt;\Apps</c>.
    /// </summary>
    public static string Release => Resolve(ReleaseEnvVar, "ReleaseFolder", DefaultRelease(Temp), Environment.GetEnvironmentVariable, ReadSetupFile);

    /// <summary>One app's deployed folder, <c>&lt;Release&gt;\&lt;repo&gt;</c>, e.g. <c>ReleaseApp("MindAttic.Vault")</c>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repo"/> is null/whitespace.</exception>
    public static string ReleaseApp(string repo)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new ArgumentException("Repo name is required.", nameof(repo));
        return Path.Combine(Release, repo);
    }

    /// <summary>Where deployed apps lived before MAT-T550: <c>&lt;Temp&gt;\MindAttic\Apps\&lt;repo&gt;\{Debug,Release}</c>.</summary>
    [Obsolete("Use Release (MAT-T550)")]
    public static string Apps => Path.Combine(Temp, "MindAttic", "Apps");

    /// <summary>A repo's folder under the workspace root, e.g. <c>Repo("MindAttic.Vault")</c>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repo"/> is null/whitespace.</exception>
    public static string Repo(string repo)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new ArgumentException("Repo name is required.", nameof(repo));
        return Path.Combine(Workspace, repo);
    }

    internal static string Resolve(
        string envVar, string setupKey, string fallback,
        Func<string, string?> getEnvironmentVariable, Func<string?> readSetupFile)
    {
        if (getEnvironmentVariable(envVar) is { } env && !string.IsNullOrWhiteSpace(env)) return Normalize(env);
        if (SetupValue(readSetupFile, setupKey) is { } setup) return Normalize(setup);
        return fallback;
    }

    internal static string DefaultRelease(string temp) => Path.Combine(temp, "Apps");

    internal static string Normalize(string path)
    {
        var p = path.Trim().TrimEnd('\\', '/');
        return p.Length == 2 && p[1] == ':' && char.IsLetter(p[0]) ? p + '\\' : p;
    }

    private static string? SetupValue(Func<string?> readSetupFile, string key)
    {
        try
        {
            if (readSetupFile() is not { } json || string.IsNullOrWhiteSpace(json)) return null;
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in doc.RootElement.EnumerateObject())
                if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String
                    && property.Value.GetString() is { } value && !string.IsNullOrWhiteSpace(value))
                    return value;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string? ReadSetupFile()
    {
        var file = SetupFile;
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }
}
