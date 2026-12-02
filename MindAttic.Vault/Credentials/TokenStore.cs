using System.Text.Json;
using MindAttic.Vault.Paths;

namespace MindAttic.Vault.Credentials;

/// <summary>
/// Single-secret store for tokens that do not need a full provider/key/secret
/// triplet: GitHub tokens, USPS tokens, simple bearer keys, etc.
///
/// <para>On disk this is a plain <c>tokens.json</c> at
/// <c>%APPDATA%\MindAttic\&lt;bucket&gt;\</c>:</para>
/// <code>
/// {
///   "github": "ghp_...",
///   "usps":   "USPS-..."
/// }
/// </code>
///
/// <para>For richer payloads (e.g. OAuth refresh tokens, expiry, scopes) callers
/// should drop down to <see cref="CredentialStore.SaveRaw"/> and store under
/// <c>providers.json</c> instead.</para>
///
/// <para><b>Thread safety:</b> safe for concurrent reads and writes within a
/// single process — all operations are serialised through an internal lock.
/// Writers in other processes (or other instances on the same directory) are serialised
/// by an exclusive <c>tokens.json.lock</c> file held across each Set/Remove read-modify-write and
/// deleted on release, so it's transient rather than a permanent fixture; readers
/// never see a half-written file thanks to the atomic temp-file-then-rename swap in
/// <see cref="WriteAll"/>.</para>
///
/// <para><b>Case sensitivity:</b> token names are matched case-insensitively
/// (<c>"github"</c> and <c>"GitHub"</c> resolve to the same entry).</para>
/// </summary>
public sealed class TokenStore
{
    /// <summary>Filename of the on-disk tokens file.</summary>
    public const string TokensJsonFile = "tokens.json";

    /// <summary>Filename of the cross-process write lock beside <c>tokens.json</c>.</summary>
    public const string LockFile = "tokens.json.lock";

    // Single-process serialisation gate. Guards both reads and writes so a Set's
    // File.Replace cannot interleave with a concurrent LoadAll on the same instance.
    // SemaphoreSlim (not a monitor) so the async overloads can await acquisition
    // with a CancellationToken — sync and async paths share the same gate.
    private readonly SemaphoreSlim writeLock = new(1, 1);

    /// <summary>The bucket directory on disk. Created on first write.</summary>
    public string Directory { get; }

    /// <summary>Absolute path to <c>tokens.json</c> inside <see cref="Directory"/>.</summary>
    public string TokensFilePath => Path.Combine(Directory, TokensJsonFile);

    /// <summary>Construct a token store rooted at <paramref name="directory"/>.</summary>
    /// <param name="directory">
    /// Absolute or relative directory path. Required. The directory does not need
    /// to exist; it will be created on first write.
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="directory"/> is null or whitespace.
    /// </exception>
    public TokenStore(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Directory is required.", nameof(directory));
        Directory = directory;
    }

    /// <summary>Convenience factory rooted at <c>%APPDATA%\MindAttic\&lt;bucket&gt;\</c>.</summary>
    /// <param name="bucket">
    /// Bucket folder name (e.g. <c>"GitHub"</c>, <c>"USPS"</c>). Required.
    /// </param>
    /// <returns>A token store rooted at the resolved roaming bucket directory.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="bucket"/> is null/whitespace.</exception>
    public static TokenStore ForBucket(string bucket) => new(VaultPaths.RoamingBucket(bucket));

    /// <summary>Resolves a single token by name.</summary>
    /// <param name="name">
    /// Logical token name. Case-insensitive. Empty/whitespace names return <c>null</c>.
    /// </param>
    /// <returns>The trimmed token value, or <c>null</c> if missing/empty/unreadable.</returns>
    public string? Get(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var all = LoadAll();
        return all.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
    }

    /// <summary>Async variant of <see cref="Get"/> honoring cancellation.</summary>
    /// <param name="name">Logical token name. Case-insensitive.</param>
    /// <param name="cancellationToken">Cooperative cancellation. Optional.</param>
    public async Task<string?> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var all = await LoadAllAsync(cancellationToken).ConfigureAwait(false);
        return all.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
    }

    /// <summary>Loads every token in the file as a case-insensitive map.</summary>
    /// <returns>
    /// A case-insensitive map of token name → value. Returns an empty map for
    /// missing or malformed files (matching the rest of the Vault's IO posture).
    /// </returns>
    public Dictionary<string, string> LoadAll()
    {
        // Hold writeLock so an in-process Set's File.Replace cannot interleave with
        // this read (cross-process consistency comes from the atomic swap in WriteAll).
        writeLock.Wait();
        try { return LoadAllLocked(); }
        finally { writeLock.Release(); }
    }

    /// <summary>Async variant of <see cref="LoadAll"/> honoring cancellation.</summary>
    /// <param name="cancellationToken">Cooperative cancellation. Optional.</param>
    public async Task<Dictionary<string, string>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await LoadAllLockedAsync(cancellationToken).ConfigureAwait(false); }
        finally { writeLock.Release(); }
    }

    private const int ReadAttempts = 5;
    private const int ReadRetryDelayMs = 25;

    private static bool IsTransientRead(IOException ex) =>
        ex is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException);

    // Another process's File.Replace swap can hold the file for a few ms (sharing violation);
    // retry briefly before the caller treats the read as failed.
    internal static string ReadAllTextRetrying(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (IOException ex) when (attempt < ReadAttempts && IsTransientRead(ex))
            {
                Thread.Sleep(ReadRetryDelayMs * attempt);
            }
        }
    }

    private static async Task<string> ReadAllTextRetryingAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false); }
            catch (IOException ex) when (attempt < ReadAttempts && IsTransientRead(ex))
            {
                await Task.Delay(ReadRetryDelayMs * attempt, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Caller owns writeLock. forWrite: the caller rewrites the whole file from this map, so an existing
    // file that can't be read (locked by another process's swap, access denied) throws instead of reading
    // as empty, which would otherwise drop every other token on the write.
    private Dictionary<string, string> LoadAllLocked(bool forWrite = false)
    {
        if (!File.Exists(TokensFilePath))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var raw = ReadAllTextRetrying(TokensFilePath);
            return ParseTokensSafe(raw);
        }
        catch (Exception ex) when (forWrite && ex is UnauthorizedAccessException or (IOException and not (FileNotFoundException or DirectoryNotFoundException))) { throw; }
        catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    private async Task<Dictionary<string, string>> LoadAllLockedAsync(CancellationToken cancellationToken, bool forWrite = false)
    {
        if (!File.Exists(TokensFilePath))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var raw = await ReadAllTextRetryingAsync(TokensFilePath, cancellationToken).ConfigureAwait(false);
            return ParseTokensSafe(raw);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (forWrite && ex is UnauthorizedAccessException or (IOException and not (FileNotFoundException or DirectoryNotFoundException))) { throw; }
        catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
    }

    // True when raw deserializes the way ParseTokensSafe reads it (a flat string map).
    private static bool IsTokensJson(string raw)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(raw) is not null; }
        catch (JsonException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    private static Dictionary<string, string> ParseTokensSafe(string raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return result;
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
            if (parsed is null) return result;
            // Normalise to a case-insensitive map by copying entry-by-entry (last
            // write wins) rather than via the copy-constructor. A tokens.json written
            // by another tool/version with two keys that differ only in case
            // ("github" + "GitHub") deserialises into a default (ordinal) dictionary
            // with BOTH entries; the OrdinalIgnoreCase copy-constructor would then throw
            // ArgumentException (duplicate key), which the catch below swallows —
            // silently wiping EVERY token. Indexer assignment collapses the collision
            // instead of throwing.
            foreach (var kv in parsed)
                result[kv.Key] = kv.Value;
            return result;
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Upserts a single token. Whitespace is trimmed; null is treated as empty.</summary>
    /// <param name="name">Logical token name. Required.</param>
    /// <param name="token">The token value (trimmed on write).</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null/whitespace.</exception>
    public void Set(string name, string token)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Token name is required.", nameof(name));

        writeLock.Wait();
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            using var fileLock = AcquireFileLock();
            var all = LoadAllLocked(forWrite: true);
            all[name] = token?.Trim() ?? "";
            WriteAll(all);
        }
        finally { writeLock.Release(); }
    }

    /// <summary>Async variant of <see cref="Set"/> honoring cancellation.</summary>
    /// <param name="name">Logical token name. Required.</param>
    /// <param name="token">The token value (trimmed on write).</param>
    /// <param name="cancellationToken">Cooperative cancellation. Optional.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null/whitespace.</exception>
    /// <exception cref="OperationCanceledException">Thrown when cancellation is requested.</exception>
    public async Task SetAsync(string name, string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Token name is required.", nameof(name));

        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var all = await LoadAllLockedAsync(cancellationToken, forWrite: true).ConfigureAwait(false);
            all[name] = token?.Trim() ?? "";
            await WriteAllAsync(all, cancellationToken).ConfigureAwait(false);
        }
        finally { writeLock.Release(); }
    }

    /// <summary>Removes a token by name.</summary>
    /// <param name="name">Logical token name. Empty/whitespace names are no-ops.</param>
    /// <returns>
    /// <c>true</c> if a token was removed; <c>false</c> if no entry existed
    /// (or the name was empty).
    /// </returns>
    public bool Remove(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        writeLock.Wait();
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            using var fileLock = AcquireFileLock();
            var all = LoadAllLocked(forWrite: true);
            if (!all.Remove(name)) return false;
            WriteAll(all);
            return true;
        }
        finally { writeLock.Release(); }
    }

    // Exclusive lock file shared by every process and instance writing this directory. A file lock (not a
    // named Mutex) because Mutex is thread-affine and the async overloads can resume on another thread.
    // Deleted on release (see FileLock) so it's transient rather than a permanent fixture left beside
    // tokens.json after every save.
    private IDisposable AcquireFileLock()
    {
        var path = Path.Combine(Directory, LockFile);
        while (true)
        {
            if (TryOpenLock(path, out var stream)) return new FileLock(stream!, path);
            Thread.Sleep(5);
        }
    }

    private async Task<IDisposable> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(Directory, LockFile);
        while (true)
        {
            if (TryOpenLock(path, out var stream)) return new FileLock(stream!, path);
            await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool TryOpenLock(string path, out FileStream? stream)
    {
        try
        {
            stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException) { stream = null; return false; }
    }

    // Releases the exclusive handle, then deletes the lock file so it doesn't linger
    // beside tokens.json. Best-effort: another process may already be mid-open on the
    // same path (it will just recreate the file), so a failed delete is swallowed.
    private sealed class FileLock : IDisposable
    {
        private readonly FileStream stream;
        private readonly string path;
        public FileLock(FileStream stream, string path) { this.stream = stream; this.path = path; }
        public void Dispose()
        {
            stream.Dispose();
            try { File.Delete(path); } catch { /* best-effort */ }
        }
    }

    /// <summary>
    /// Writes the entire token map to <c>tokens.json</c> using a temp-file-then-rename
    /// dance so a concurrent reader can never observe a half-written file.
    /// </summary>
    private void WriteAll(IDictionary<string, string> tokens)
    {
        var (tempPath, json) = PrepareWrite(tokens);
        try
        {
            File.WriteAllText(tempPath, json);
            CommitAtomicSwap(tempPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best-effort */ }
            throw;
        }
    }

    private async Task WriteAllAsync(IDictionary<string, string> tokens, CancellationToken cancellationToken)
    {
        var (tempPath, json) = PrepareWrite(tokens);
        try
        {
            await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            // File.Replace / File.Move have no async variant; the rename itself is
            // sub-millisecond so cancellation isn't honored here.
            CommitAtomicSwap(tempPath);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best-effort */ }
            throw;
        }
    }

    private (string tempPath, string json) PrepareWrite(IDictionary<string, string> tokens)
    {
        // Sort by key for a deterministic, diff-friendly on-disk file. Use the
        // same case-insensitive comparer as the public LoadAll contract — keys
        // are already case-deduped via LoadAll, so any further duplicates here
        // would be a bug we'd rather surface (last-write-wins) than silently
        // emit two competing properties via case-sensitive insertion.
        var ordered = tokens
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var json = JsonSerializer.Serialize(ordered, new JsonSerializerOptions
        {
            WriteIndented = true
        });

        // Unique temp name per write so two concurrent writers (separate instances
        // or processes — neither guarded by this instance's writeLock) can't clobber
        // a shared "tokens.json.tmp" and race the swap.
        return (TokensFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp", json);
    }

    // Atomic swap: a reader process must never see a half-written tokens.json
    // (which would parse-fail and silently report all tokens as missing).
    private void CommitAtomicSwap(string tempPath)
    {
        // A tokens.json that no longer parses read as empty, so this swap would replace every token still
        // in it: keep a copy aside first (tokens.json.corrupt-<timestamp>). Throws if the copy fails.
        CorruptFileGuard.PreserveIfUnparseable(TokensFilePath, IsTokensJson);

        if (File.Exists(TokensFilePath))
            // No backup copy: it would keep a replaced or removed token on disk.
            File.Replace(tempPath, TokensFilePath, null);
        else
            File.Move(tempPath, TokensFilePath);
    }
}
