# MindAttic.Vault — Overview

MindAttic.Vault is the one home for keys and settings across every MindAttic app. It has two parts:

- **The `MindAttic.Vault` library** (`net9.0;net10.0`, package version 10.0.0, packed to `C:\LocalNuGet`). It gives
  every app one `IConfiguration`-backed pipeline for API keys, broker credentials, tokens and per-app settings, with
  `%APPDATA%\MindAttic` as the single local source of truth.
- **`MindAttic.Vault.Desktop.Wpf`** (version 1.0.0), the one native app where those keys and settings are edited. Every
  app's cog opens it at that app's own tab through `mindattic-vault://` (RFC 0003, "LAMP").

It is for the MindAttic apps and their owner: apps read their keys and settings through the library, and the owner
edits them in one place instead of a settings screen per app.

## Why

- Stop hand-rolling `Load()`, `Save()` and environment-overlay plumbing in every service; one library replaces it.
- Ship the same code to a developer laptop, Azure App Service, Azure Container Apps or AKS with no changes between
  environments.
- Define secrets once under `MindAttic:Vault` and have local files, environment variables, App Service settings and
  Key Vault all resolve into the same shape.
- Keep production read-only: configuration-backed stores throw on writes, so a deployed app never mutates its
  secrets.
- Keep existing `%APPDATA%` keyrings working; they surface as a first-class `IConfigurationSource`, so migrating is
  zero-risk.
- Take no Azure SDK dependency in the core package; wire Key Vault, AWS or GCP providers upstream and Vault reads
  them through `IConfiguration`.

## Features

### Credential resolution

- `LlmCredentialResolver` and `BrokerCredentialResolver` chain `IConfiguration` in front of a writable file store;
  reads walk config, then file, then null, and writes go to the file store only.
- `ConfigurationCredentialStore` is a read-only view over any configuration section; every write method throws
  `NotSupportedException`.
- `CompositeCredentialStore` chains any number of stores: first non-null read wins, writes target the first writable
  store.
- `AppScopedCredentialStore` gives each app its own key per provider (namespaced as `appId-provider`), falling back
  to the shared key when the app has none.
- `IRotatingKeyStore` lets a provider hold a pool of keys in priority order, each with an optional label, while the
  first key stays mirrored to the plain `apiKey` field for single-key callers.

### File stores

- `LlmCredentialStore`, `BrokerCredentialStore` and `FtpCredentialStore` read and write the canonical bucket files
  under `%APPDATA%\MindAttic\<Bucket>\`.
- `TokenStore` holds single-secret buckets such as GitHub or USPS tokens.
- Writes are atomic (temp file plus `File.Replace`). Settings files keep a `.bak`; credential files
  (`providers.json`, `tokens.json`, `ftp.json`) keep none, so a replaced secret isn't left on disk. Malformed files
  are recovered from instead of crashing the host, and a `providers.json` or `tokens.json` that no longer parses is
  copied aside as `<file>.corrupt-<timestamp>` before a write replaces it.

### Settings and paths

- `JsonSettingsStore<T>` loads, saves and updates per-app JSON settings, roaming or local, with sync and async APIs.
- `VaultPaths` replaces scattered `Path.Combine(APPDATA, "MindAttic", ...)` path math and works cross-platform.
- `WorkspacePaths` gives the machine's workspace root (`Workspace`, `Repo(name)`), Temp folder (`Temp`) and Release
  folder (`Release`, `ReleaseApp(name)`, `<Temp>\Apps`, MAT-T550), chosen at setup. First match wins: the `MINDATTIC_WORKSPACE` /
  `MINDATTIC_TEMP` environment variable, then `Workspace` / `TempFolder` in
  `%LOCALAPPDATA%\MindAttic\Setup\setup.json`, then today's defaults (e.g. `D:\Projects\MindAttic`, `R:\`). It is the
  C# twin of `mindattic-agent-standard\shared\paths.ps1`; use it instead of hardcoding either path.
- `EnvironmentOverlay` and `KeyResolver` compose environment-variable overlays and custom resolution chains for code
  without a DI host.

### Dependency injection

- `services.AddMindAtticVault()` for console and desktop apps (file stores only).
- `services.AddMindAtticVault(builder.Configuration)` for web and worker hosts (cloud-native resolvers).
- `services.AddVaultAppSettings<T>("MyApp")` for a roaming settings store.

Every public type ships XML doc comments (`MindAttic.Vault.xml` is emitted at build time), so IntelliSense explains
behaviour, edge cases and exceptions inline.

## Scope

- **The complete product:** [`SPEC.md`](SPEC.md) lists every epic, feature and story of the finished Vault, built or
  not, and what is never in it. Every item there is a ticket.
- **The current finish line:** [`RELEASE.md`](RELEASE.md), milestone MS-26 "Vault Desktop 1.0, local only": the
  Azure profile and projects are removed (Azure was decommissioned 2026-11-26, MAT-T297), Vault's own suites pass,
  and these docs describe the local-only system. After it, MS-93 publishes the package on nuget.org; that is the
  finished product.
- **How to think about it:** [`BIBLE.md`](BIBLE.md) holds the laws, the architecture and the glossary.

Azure is gone: no `MindAttic.Vault.Desktop.Azure` project, no Azure profile in Vault.Desktop, nothing left to
connect to. `MindAttic.Vault.Dashboard` (the old RFC 0001 LLM health web app) is not part of the product and not
in `MindAttic.Vault.slnx`; its folder's retirement is the owner's call.

## How the library resolves a key

```text
services.AddMindAtticVault(builder.Configuration)
llm.GetKey("claude")  -->  LlmCredentialResolver
   1. IConfiguration   MindAttic:Vault:LLM:claude:apiKey   (environment variables, appsettings,
                                                            AddMindAtticVaultFiles())
   2. LlmCredentialStore   %APPDATA%\MindAttic\LLM\providers.json   (writable)
   3. null
```

The first non-blank value wins. Writes go to the file store only; a configuration-backed store throws on write.

## Quick start

Prerequisites: the .NET 9 or .NET 10 SDK and a reference to the `MindAttic.Vault` package (see
[Build, run and deploy](#build-run-and-deploy) to pack it yourself).

```csharp
// Program.cs
using MindAttic.Vault.Configuration;
using MindAttic.Vault.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddMindAtticVaultFiles()                 // %APPDATA%\MindAttic\... single local source of truth
    .AddEnvironmentVariables();

builder.Services.AddMindAtticVault(builder.Configuration);
builder.Services.AddSingleton<MyService>();
```

```csharp
// MyService.cs
using MindAttic.Vault.Credentials;

public class MyService(LlmCredentialResolver llm, BrokerCredentialResolver brokers)
{
    public string? Claude      => llm.GetKey("claude");
    public string? AlpacaPaper => brokers.GetKey("alpaca-paper");
}
```

Set a secret once and every MindAttic project on the machine sees it. Edit the bucket file directly, or use the
writable store API:

```csharp
LlmCredentialStore.Default.SetKey("claude", "sk-ant-...");           // LLM\providers.json
BrokerCredentialStore.Default.SetBrokerCreds("alpaca-paper",
    new BrokerCredentialStore.BrokerCreds("PK...", "S...", null));   // Brokers\providers.json
TokenStore.ForBucket("Tokens").Set("github", "ghp_...");             // Tokens\tokens.json
FtpCredentialStore.Default.Set(new FtpCredentialStore.FtpCreds(
    "ftp.example.com", 21, "user@example.com", "pw", true,
    "prod.example.net", null));                                      // Ftp\ftp.json
```

The equivalent `%APPDATA%\MindAttic\LLM\providers.json`:

```json
{ "claude": { "type": "anthropic", "apiKey": "sk-ant-..." } }
```

`FtpCredentialStore.Default.TryGetJson()` returns the exact flat JSON blob that MindAttic.Deploy's
`MINDATTIC_FTP_JSON` environment variable expects, with no reshaping at the call site.

## Buckets on disk

The folder name under `%APPDATA%\MindAttic\` equals the config section `MindAttic:Vault:<Bucket>`.

| Bucket | File | Shape |
|---|---|---|
| `LLM` | `providers.json` | `{ id: { type, apiKey, apiKeys?, model, maxTokens } }` |
| `Brokers` | `providers.json` | `{ id: { type, apiKey, secret, baseUrl } }` |
| `Tokens` | `tokens.json` | `{ github: "<TOKEN>", ... }` (flat) |
| `Subtitles` | `providers.json` | `{ OpenSubtitles: { user, password } }` |
| `Notifications` | `providers.json` | `{ email: { smtpHost, smtpPort, username, password, from }, toEmail }` |
| `AudioStore` | `providers.json` | `{ provider, container, connectionString }` |
| `Ftp` | `ftp.json` | `{ host, port, user, password, secure, servername }` (file-only, not projected) |
| `Databases` | `providers.json` | `{ Name: { host, port?, database, user?, password?, passwordFile?, serverCertificate?, trustServerCertificate?, connectTimeout? } }`, read by `DatabaseRegistry` and projected as `ConnectionStrings:<Name>`. With no `password`, a `passwordFile` (`{ Login, Protected }`, DPAPI-sealed for this Windows user, as the Orchestrator's `mesh db grant` writes it; `%APPDATA%`-style variables expand) supplies it when its `Login` is the entry's `user`; a plain `password` wins. Off Windows or on any failure the password stays empty and `DatabaseRegistry.Warnings` gets one line, never the secret. |

Per-app settings live in `%APPDATA%\MindAttic\<app>\settings.json` (roaming) or `%LOCALAPPDATA%\MindAttic\<app>\`
(per-machine apps). Shared values every app reaches live on the Global tab.

## Keys and credits tab

Vault.Desktop's "Keys and credits" tab shows one row per catalog provider, built from `KeysCreditsViewModel` and
`ProviderCreditsViewModel` (`MindAttic.Vault.Desktop.Wpf/ViewModels/KeysCreditsViewModel.cs`) over
`KeyProbe`, `KeyDiagnosis`, `ProviderBalance` and `StrayKeyScanner` (`MindAttic.Vault/Credentials/`). It never shows a
key value; only `KeyProbe.Mask` output or a method call that bypasses binding reaches the UI or clipboard.

### Checking a key

`Recheck` on a row, or `Check all` across every row with a testable key (`ProviderCreditsViewModel.CanCheck`, run in
parallel by `KeysCreditsViewModel.CheckAllAsync`), sends `KeyProbe`'s one cheap, catalog-driven request for that
provider — most providers `GET {BaseUrl}/models` with a bearer token, with per-provider overrides (`claude` sends
`x-api-key` plus `anthropic-version`; `cohere` POSTs `/v1/check-api-key`; `deepseek`, `kimi` and `openrouter` call
their balance endpoint instead; `elevenlabs` sends `xi-api-key`; `perplexity` has no free call and is reported as
not tested). A successful `grok` check also reads the team's prepaid balance through the management key and team id
Vault holds under the `grok-management` and `grok-team` provider ids.

### The eight verdicts

`KeyDiagnosis.Classify` reads the response status and the provider's own error body (code, type, message, reason —
whatever JSON field carries it) and resolves to exactly one of:

| Verdict | Plain words | Fix page |
|---|---|---|
| Key invalid or revoked | "wrong or revoked" | the provider's keys page |
| Account not found | "account not found" | the provider's keys page |
| Out of credits | "out of credits" | billing page (keys page if none) |
| Spend cap reached | "spend cap reached" | billing page (keys page if none) |
| Rate limited | "rate limited" | billing page (keys page if none) |
| Wrong region or platform | "wrong region or platform" | the provider's keys page |
| Blocked or no permission | "blocked or no permission" | the provider's keys page |
| OK | "working" | none |

A 5xx, or a 4xx whose body blames neither the key nor the account, is reported as inconclusive instead of guessed —
the row's status shows the raw HTTP code and "the key wasn't blamed", with no Fix button. The row's `Fix` button
(`ProviderCreditsViewModel.FixCommand`) opens the diagnosis's `FixUrl` and only appears when the last check failed
with one.

### Balance

For the providers that expose remaining credit — DeepSeek (`/user/balance`), Kimi (`/v1/users/me/balance`),
OpenRouter (`/api/v1/key`), and Grok (xAI's prepaid-balance call via the management key) — `ProviderBalance` reads
the amount and currency and appends it to the row as "(balance 12.50 USD)"; the view pulls it back out with a regex
to show next to the provider's name. A balance at or below the provider's cutoff (zero, or negative for DeepSeek)
reports "out of credits" even though the call itself succeeded.

### Masked curl, copy with key

Every checkable row shows the exact request `KeyProbe` will send, rendered as a `curl` command
(`KeyProbe.CurlCommand`) with the key masked (`KeyProbe.Mask`: first four and last four characters around "...", or
"****" when the key is too short to reveal any). `Copy` puts that masked command on the clipboard; `Copy with key`
calls `ProviderCreditsViewModel.CurlWithKey()` — a plain method, never a bound property, so no binding, trace or log
can surface the real key — and copies the same command with the real key in it.

### Keys outside Vault

`StrayKeyScanner.Find()` scans user and machine environment variables for LLM key names — the known ones
(`OPENAI_API_KEY`, `DEEPSEEK_API_KEY`, ...) and app-specific variables built on their prefix
(`OPENAI_TUTOR_API_KEY`) — and lists each as a problem at the top of the tab with the exact PowerShell command that
removes it (machine scope needs an elevated prompt). Any stray key, or any row whose last check failed, turns the
tab's own status light `Bad` so the owner finds it from the app's cog without opening the tab first.

## Configuration

| Variable | Default | Meaning |
|---|---|---|
| `MINDATTIC_VAULT_ROAMING_ROOT` | `%APPDATA%\MindAttic` (platform equivalent elsewhere) | Overrides the roaming root |
| `MINDATTIC_VAULT_LOCAL_ROOT` | `%LOCALAPPDATA%\MindAttic` | Overrides the per-machine root |
| `MINDATTIC_LLM_CREDENTIALS` | `<roaming>\LLM` | Overrides the LLM bucket folder (tests) |
| `MINDATTIC_BROKER_CREDENTIALS` | `<roaming>\Brokers` | Overrides the Brokers bucket folder (tests) |
| `MINDATTIC_FTP_CREDENTIALS` | `<roaming>\Ftp` | Overrides the FTP bucket folder (tests) |

Environment variables in the standard form (`MindAttic__Vault__LLM__claude__apiKey=<YOUR_API_KEY>`) are read through
`IConfiguration` like any other source.

## Build, run and deploy

```powershell
cd D:\Projects\MindAttic\MindAttic.Vault
dotnet build MindAttic.Vault.slnx
dotnet pack MindAttic.Vault\MindAttic.Vault.csproj -c Release -o C:\LocalNuGet
.\run.ps1
```

`run.ps1` is the shared deploy-lib menu: Redeploy builds Vault.Desktop.Wpf Release flat into
`R:\Apps\MindAttic.Vault` (the Release folder, MAT-T550), its one copy, and
registers the `mindattic-vault://` handler for it there; `VaultSettings.Open` starts the same exe. Vault is local-only; `run.ps1` is the only deploy path.

The pre-commit hook (`.githooks/pre-commit`) checks the trusted LLM keys live and blocks a code commit while one is
dead. A commit that only touches `docs/`, Markdown or `.githooks/` skips the check (M.VALT-T218);
`SKIP_LLM_KEY_CHECK=1` remains the offline bypass.

The full API reference for the library is in the XML doc comments (`MindAttic.Vault.xml`) and in the README history
before it became a pointer (MAT-T355).
