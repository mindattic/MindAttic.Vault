using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MindAttic.Vault.Credentials;
using MindAttic.Vault.Paths;

namespace MindAttic.Vault.Databases;

/// <summary>
/// This node's named databases at <c>%APPDATA%\MindAttic\Databases\providers.json</c>, one entry per name
/// (case-insensitive):
/// <code>
/// {
///   "Prose": { "host": "100.64.0.7", "port": 1433, "database": "Prose", "user": "mesh_omni", "password": "...",
///              "serverCertificate": "C:\\certs\\mssql.pem" },
///   "Tickets": { "host": "localhost", "database": "Tickets", "trustServerCertificate": true },
///   "Shared": { "host": "100.64.0.9", "database": "Shared", "user": "meshdb_omni_shared",
///               "passwordFile": "%APPDATA%\\MindAttic\\Mesh\\db-shared.json", "trustServerCertificate": true }
/// }
/// </code>
/// An entry without a <c>password</c> may name a <c>passwordFile</c> sealed with DPAPI for this Windows user (see
/// <see cref="ConnectionString"/>); a plain <c>password</c> wins when both are set.
/// <see cref="Resolve"/> turns an entry into a SqlClient connection string, and
/// <c>AddMindAtticVaultFiles()</c> projects every entry as <c>ConnectionStrings:&lt;Name&gt;</c>.
/// Writes go through <see cref="CredentialStore"/>'s locked atomic swap, like every other bucket.
/// </summary>
public sealed class DatabaseRegistry
{
    /// <summary>Bucket folder name under <c>%APPDATA%\MindAttic\</c>.</summary>
    public const string Bucket = "Databases";

    /// <summary>Connect Timeout (seconds) when an entry sets none.</summary>
    public const int DefaultConnectTimeoutSeconds = 15;

    /// <summary>Default instance pointed at <c>%APPDATA%\MindAttic\Databases\</c>.</summary>
    public static DatabaseRegistry Default { get; } = new(VaultPaths.RoamingBucket(Bucket));

    /// <summary>Unseals a <c>passwordFile</c>'s bytes; returns null when they don't unseal here.</summary>
    public delegate byte[]? Unprotector(byte[] sealedBytes);

    private readonly CredentialStore store;
    private readonly Unprotector? unprotector;
    private readonly List<string> warnings = new();

    /// <summary>The bucket directory on disk. Created on first write.</summary>
    public string Directory => store.Directory;

    /// <summary>One line per <c>passwordFile</c> that couldn't supply a password. Never holds a secret.</summary>
    public IReadOnlyList<string> Warnings => warnings;

    /// <summary>Construct a registry rooted at <paramref name="directory"/>.</summary>
    /// <param name="directory">The bucket directory.</param>
    /// <param name="unprotector">Unseals <c>passwordFile</c>s; null uses DPAPI for the current Windows user (none elsewhere).</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="directory"/> is null or whitespace.</exception>
    public DatabaseRegistry(string directory, Unprotector? unprotector = null)
    {
        store = new CredentialStore(directory);
        this.unprotector = unprotector ?? (OperatingSystem.IsWindows() ? DpapiUnprotect : null);
    }

    /// <summary>Every readable entry by name (case-insensitive). Entries without a host or database are skipped.</summary>
    public IReadOnlyDictionary<string, DatabaseEntry> Load()
    {
        var result = new Dictionary<string, DatabaseEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, raw) in store.LoadAllRaw())
        {
            var entry = Parse(raw);
            if (entry is not null) result[name] = entry;
        }
        return result;
    }

    /// <summary>Replaces the whole bucket with <paramref name="entries"/>.</summary>
    public void Save(IReadOnlyDictionary<string, DatabaseEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entry) in entries)
        {
            RequireName(name);
            raw[name] = Serialize(entry);
        }
        store.SaveAllRaw(raw);
    }

    /// <summary>The entry named <paramref name="name"/>, or null.</summary>
    public DatabaseEntry? Get(string name) =>
        string.IsNullOrWhiteSpace(name) ? null : Load().GetValueOrDefault(name.Trim());

    /// <summary>Adds or replaces the entry named <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentException">Thrown for a blank name, or an entry without a host or database.</exception>
    public void Set(string name, DatabaseEntry entry)
    {
        RequireName(name);
        ArgumentNullException.ThrowIfNull(entry);
        store.SaveRaw(name.Trim(), Serialize(entry));
    }

    /// <summary>Removes the entry named <paramref name="name"/>. Returns false when there was none.</summary>
    public bool Remove(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var raw = store.LoadAllRaw();
        if (!raw.Remove(name.Trim())) return false;
        store.SaveAllRaw(raw);
        return true;
    }

    /// <summary>
    /// The SqlClient connection string for <paramref name="name"/>, or null when no such entry exists.
    /// </summary>
    /// <param name="name">Entry name, case-insensitive.</param>
    /// <param name="applicationName">Application Name; null uses the entry assembly's name.</param>
    /// <exception cref="InvalidOperationException">The entry has no user and Integrated Security is turned off.</exception>
    public string? Resolve(string name, string? applicationName = null)
    {
        var entry = Get(name);
        return entry is null ? null : ConnectionString(name.Trim(), entry, applicationName);
    }

    /// <summary>
    /// <see cref="BuildConnectionString"/> for <paramref name="entry"/>, its password taken from its <c>passwordFile</c> when
    /// it has none of its own. A sealed file that is missing, names another login or doesn't unseal leaves the password
    /// empty and adds a line to <see cref="Warnings"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry has no user and Integrated Security is turned off.</exception>
    public string ConnectionString(string name, DatabaseEntry entry, string? applicationName = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrEmpty(entry.Password) && !string.IsNullOrWhiteSpace(entry.PasswordFile) && !string.IsNullOrWhiteSpace(entry.User)
            && SealedPassword(name, entry.User.Trim(), entry.PasswordFile.Trim()) is { } password)
            entry = entry with { Password = password };
        return BuildConnectionString(name, entry, applicationName);
    }

    private string? SealedPassword(string name, string user, string passwordFile)
    {
        var path = Path.Combine(Directory, Environment.ExpandEnvironmentVariables(passwordFile));
        string? Warn(string why)
        {
            warnings.Add($"Database '{name}': passwordFile {path} {why}; connecting without a password.");
            return null;
        }

        if (unprotector is null) return Warn("can only be unsealed on Windows");
        try
        {
            if (!File.Exists(path)) return Warn("doesn't exist");
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject o || Text(o, "Login") is not { } login || Text(o, "Protected") is not { } hex)
                return Warn("has no Login and Protected");
            if (!string.Equals(login, user, StringComparison.OrdinalIgnoreCase))
                return Warn($"is for login {login}, not {user}");
            return unprotector(Convert.FromHexString(hex)) is { } plain ? Encoding.UTF8.GetString(plain) : Warn("doesn't unseal for this user");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException
            or CryptographicException or PlatformNotSupportedException)
        {
            return Warn($"couldn't be read ({ex.GetType().Name})");
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[]? DpapiUnprotect(byte[] sealedBytes) =>
        ProtectedData.Unprotect(sealedBytes, null, DataProtectionScope.CurrentUser);

    /// <summary>
    /// Builds a SqlClient connection string: Encrypt=True; Server Certificate when given, else TrustServerCertificate
    /// as the entry says; Integrated Security when there is no user; Connect Timeout; Application Name.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entry has no user and Integrated Security is turned off.</exception>
    public static string BuildConnectionString(string name, DatabaseEntry entry, string? applicationName = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Host) || string.IsNullOrWhiteSpace(entry.Database))
            throw new InvalidOperationException($"Database '{name}' needs a host and a database.");

        var hasUser = !string.IsNullOrWhiteSpace(entry.User);
        var integrated = entry.IntegratedSecurity ?? !hasUser;
        if (!integrated && !hasUser)
            throw new InvalidOperationException($"Database '{name}' turns Integrated Security off but names no user.");

        var builder = new DbConnectionStringBuilder
        {
            ["Server"] = entry.Port is { } port ? $"{entry.Host.Trim()},{port.ToString(CultureInfo.InvariantCulture)}" : entry.Host.Trim(),
            ["Database"] = entry.Database.Trim(),
        };
        if (integrated)
            builder["Integrated Security"] = "True";
        else
        {
            builder["User ID"] = entry.User!.Trim();
            builder["Password"] = entry.Password ?? "";
        }
        builder["Encrypt"] = "True";
        if (!string.IsNullOrWhiteSpace(entry.ServerCertificate))
            builder["Server Certificate"] = entry.ServerCertificate.Trim();
        else
            builder["TrustServerCertificate"] = entry.TrustServerCertificate == true ? "True" : "False";
        builder["Connect Timeout"] = (entry.ConnectTimeout is > 0 ? entry.ConnectTimeout.Value : DefaultConnectTimeoutSeconds)
            .ToString(CultureInfo.InvariantCulture);
        builder["Application Name"] = string.IsNullOrWhiteSpace(applicationName) ? DefaultApplicationName() : applicationName.Trim();
        return builder.ConnectionString;
    }

    private static string DefaultApplicationName() => Assembly.GetEntryAssembly()?.GetName().Name ?? "MindAttic";

    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Database name is required.", nameof(name));
    }

    /// <summary>Reads one entry, accepting numbers and booleans written as strings (the desktop editor writes text).</summary>
    internal static DatabaseEntry? Parse(string raw)
    {
        try
        {
            if (JsonNode.Parse(raw) is not JsonObject o) return null;
            var host = Text(o, "host");
            var database = Text(o, "database");
            if (host is null || database is null) return null;
            return new DatabaseEntry(host, database)
            {
                Port = Int(o, "port"),
                User = Text(o, "user"),
                Password = Field(o, "password") is JsonValue p && p.GetValueKind() == JsonValueKind.String ? p.GetValue<string>() : null,
                PasswordFile = Text(o, "passwordFile"),
                IntegratedSecurity = Bool(o, "integratedSecurity"),
                ServerCertificate = Text(o, "serverCertificate"),
                TrustServerCertificate = Bool(o, "trustServerCertificate"),
                ConnectTimeout = Int(o, "connectTimeout"),
            };
        }
        catch (JsonException) { return null; }
    }

    private static string Serialize(DatabaseEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Host) || string.IsNullOrWhiteSpace(entry.Database))
            throw new ArgumentException("A database entry needs a host and a database.", nameof(entry));
        var o = new JsonObject { ["host"] = entry.Host.Trim() };
        if (entry.Port is { } port) o["port"] = port;
        o["database"] = entry.Database.Trim();
        if (!string.IsNullOrWhiteSpace(entry.User)) o["user"] = entry.User.Trim();
        if (entry.Password is not null) o["password"] = entry.Password;
        if (!string.IsNullOrWhiteSpace(entry.PasswordFile)) o["passwordFile"] = entry.PasswordFile.Trim();
        if (entry.IntegratedSecurity is { } integrated) o["integratedSecurity"] = integrated;
        if (!string.IsNullOrWhiteSpace(entry.ServerCertificate)) o["serverCertificate"] = entry.ServerCertificate.Trim();
        if (entry.TrustServerCertificate is { } trust) o["trustServerCertificate"] = trust;
        if (entry.ConnectTimeout is { } timeout) o["connectTimeout"] = timeout;
        return o.ToJsonString();
    }

    private static JsonNode? Field(JsonObject o, string name) =>
        o.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static string? Text(JsonObject o, string name) =>
        Field(o, name) is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { } s && !string.IsNullOrWhiteSpace(s)
            ? s.Trim() : null;

    private static int? Int(JsonObject o, string name) => Field(o, name) is JsonValue v ? v.GetValueKind() switch
    {
        JsonValueKind.Number when v.TryGetValue<int>(out var n) => n,
        JsonValueKind.String when int.TryParse(v.GetValue<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    } : null;

    private static bool? Bool(JsonObject o, string name) => Field(o, name) is JsonValue v ? v.GetValueKind() switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String when bool.TryParse(v.GetValue<string>(), out var b) => b,
        _ => null,
    } : null;
}
