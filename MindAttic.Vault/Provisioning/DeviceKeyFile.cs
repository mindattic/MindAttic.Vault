using MindAttic.Vault.Credentials;

namespace MindAttic.Vault.Provisioning;

/// <summary>What <see cref="DeviceKeyFile.Write"/> did: the variables it wrote and the providers Vault had no usable key for.</summary>
public sealed record DeviceKeyFileResult(string Path, IReadOnlyList<string> Written, IReadOnlyList<string> MissingProviders);

/// <summary>
/// Writes a device's key file (a dotenv-style <c>VAR=value</c> file, e.g. a Pi's chatbot <c>.env</c>) at provisioning
/// time straight from the Vault store, so no device config checked into any repo carries a key. Each key comes from
/// <see cref="KeySelector"/> for the device's app id: its assigned keys first, skipping disabled, failed or cooling keys.
/// Only the key lines are rewritten; every other line and comment in an existing file is kept as is.
/// </summary>
public static class DeviceKeyFile
{
    /// <summary>
    /// Merges Vault's keys for <paramref name="appId"/> into the file at <paramref name="path"/> (created when missing)
    /// and writes it atomically, owner-only on Unix. <paramref name="keys"/> maps each variable to a Vault provider id,
    /// e.g. <c>ANTHROPIC_API_KEY</c> to <c>claude</c>. A provider with no usable key leaves its line untouched.
    /// </summary>
    public static DeviceKeyFileResult Write(string path, string appId, IReadOnlyDictionary<string, string> keys, KeySelector? selector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(keys);
        selector ??= KeySelector.ForCurrentUser();

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var (variable, provider) in keys)
        {
            var key = selector.GetActiveKey(provider, appId);
            if (key is null) missing.Add(provider);
            else values[variable] = key.Value;
        }

        var full = System.IO.Path.GetFullPath(path);
        var existing = File.Exists(full) ? File.ReadAllText(full) : "";
        var directory = System.IO.Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = OpenOwnerOnly(temp))
            using (var writer = new StreamWriter(stream))
                writer.Write(Merge(existing, values));
            if (File.Exists(full)) File.Replace(temp, full, null);
            else File.Move(temp, full);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        return new DeviceKeyFileResult(full, values.Keys.ToList(), missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>
    /// <paramref name="existing"/> with each variable in <paramref name="values"/> set: the first line naming it (a
    /// commented-out <c># VAR=</c> placeholder too) becomes <c>VAR=value</c>, later lines for it are dropped, and
    /// variables the text never names are appended. Every other line is kept. Lines end in <c>\n</c>.
    /// </summary>
    public static string Merge(string existing, IReadOnlyDictionary<string, string> values)
    {
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in (existing ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var name = VariableOf(line);
            if (name is not null && values.TryGetValue(name, out var value))
            {
                if (seen.Add(name)) lines.Add($"{name}={value}");
                continue;
            }
            lines.Add(line);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        lines.AddRange(values.Where(v => !seen.Contains(v.Key)).Select(v => $"{v.Key}={v.Value}"));
        return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    private static string? VariableOf(string line)
    {
        var text = line.TrimStart();
        if (text.StartsWith('#')) text = text.TrimStart('#', ' ', '\t');
        if (text.StartsWith("export ", StringComparison.Ordinal)) text = text[7..].TrimStart();
        var eq = text.IndexOf('=');
        if (eq <= 0) return null;
        var name = text[..eq].Trim();
        return name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? name : null;
    }

    private static FileStream OpenOwnerOnly(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }
}

/// <summary>
/// The <c>--write-device-keys</c> switch a device's provisioning script calls on the PC:
/// <c>--write-device-keys &lt;file&gt; &lt;appId&gt; VAR=provider [VAR=provider ...]</c>. Writes the file from Vault
/// (see <see cref="DeviceKeyFile.Write"/>) for the script to copy onto the device.
/// </summary>
public static class DeviceKeyFileCommand
{
    public const string Switch = "--write-device-keys";

    /// <summary>Exit codes: 0 every key written, 2 written but some provider had no usable key, 1 bad arguments or I/O failure.</summary>
    public const int Ok = 0, Failed = 1, KeysMissing = 2;

    /// <summary>
    /// When <paramref name="args"/> starts with <see cref="Switch"/>: writes the file and returns true with the exit code
    /// in <paramref name="exitCode"/> (the caller exits). Otherwise returns false and does nothing. Never prints a key.
    /// </summary>
    public static bool TryRun(string[] args, out int exitCode, TextWriter? output = null, KeySelector? selector = null)
    {
        exitCode = Ok;
        if (args is null || args.Length == 0 || !string.Equals(args[0], Switch, StringComparison.OrdinalIgnoreCase)) return false;
        output ??= Console.Out;

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        var valid = args.Length >= 4 && !string.IsNullOrWhiteSpace(args[1]) && !string.IsNullOrWhiteSpace(args[2]);
        foreach (var pair in args.Skip(3))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0 || eq == pair.Length - 1) { valid = false; break; }
            keys[pair[..eq].Trim()] = pair[(eq + 1)..].Trim();
        }
        if (!valid)
        {
            output.WriteLine($"Usage: {Switch} <file> <appId> VAR=provider [VAR=provider ...]");
            exitCode = Failed;
            return true;
        }

        try
        {
            var result = DeviceKeyFile.Write(args[1], args[2], keys, selector);
            output.WriteLine($"Wrote {string.Join(", ", result.Written)} to {result.Path}.");
            if (result.MissingProviders.Count > 0)
            {
                output.WriteLine($"No usable Vault key for {args[2]}: {string.Join(", ", result.MissingProviders)}.");
                exitCode = KeysMissing;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            output.WriteLine($"Couldn't write {args[1]}: {ex.Message}");
            exitCode = Failed;
        }
        return true;
    }
}
