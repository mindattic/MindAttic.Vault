namespace MindAttic.Vault.Databases;

/// <summary>
/// One named database in the <see cref="DatabaseRegistry"/>: where it is and how this node signs in to it.
/// <see cref="ToString"/> never shows <see cref="Password"/>.
/// </summary>
/// <param name="Host">Tailnet IPv4, hostname or <c>localhost</c>. Required.</param>
/// <param name="Database">Database (initial catalog) name. Required.</param>
public sealed record DatabaseEntry(string Host, string Database)
{
    /// <summary>TCP port; null leaves the server's default (1433).</summary>
    public int? Port { get; init; }

    /// <summary>SQL login; null or blank signs in with Windows (Integrated Security).</summary>
    public string? User { get; init; }

    /// <summary>SQL login password. Never logged or printed.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// A sealed password beside the entry (<c>{ "Login", "Protected" }</c>, the Orchestrator's <c>mesh db grant</c> format),
    /// used only when <see cref="Password"/> is empty. Environment variables such as <c>%APPDATA%</c> are expanded.
    /// </summary>
    public string? PasswordFile { get; init; }

    /// <summary>Forces Integrated Security on or off; null means "on when there is no <see cref="User"/>".</summary>
    public bool? IntegratedSecurity { get; init; }

    /// <summary>Path to the server's certificate to pin; when set, <see cref="TrustServerCertificate"/> is ignored.</summary>
    public string? ServerCertificate { get; init; }

    /// <summary>Trust the server certificate without validating it; null means false.</summary>
    public bool? TrustServerCertificate { get; init; }

    /// <summary>Connect Timeout in seconds; null uses <see cref="DatabaseRegistry.DefaultConnectTimeoutSeconds"/>.</summary>
    public int? ConnectTimeout { get; init; }

    /// <summary>The entry without its password.</summary>
    public override string ToString() =>
        $"DatabaseEntry {{ Host = {Host}, Port = {Port}, Database = {Database}, User = {User}, "
        + $"Password = {(string.IsNullOrEmpty(Password) ? "" : "***")}, PasswordFile = {PasswordFile}, IntegratedSecurity = {IntegratedSecurity}, "
        + $"ServerCertificate = {ServerCertificate}, TrustServerCertificate = {TrustServerCertificate}, ConnectTimeout = {ConnectTimeout} }}";
}
