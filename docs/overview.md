# MindAttic.Vault — Overview

MindAttic.Vault is the one home for keys and settings across every MindAttic app. It has two parts:

- **The `MindAttic.Vault` library** (`net9.0;net10.0`, package version 9.0.0, packed to `C:\LocalNuGet`). It gives
  every app one `IConfiguration`-backed pipeline for API keys, broker credentials, tokens and per-app settings, with
  `%APPDATA%\MindAttic` as the single local source of truth.
- **`MindAttic.Vault.Desktop.Wpf`** (version 1.0.0), the one native app where those keys and settings are edited. Every
  app's cog opens it at that app's own tab through `mindattic-vault://` (RFC 0003, "LAMP").

It is for the MindAttic apps and their owner: apps read their keys and settings through the library, and the owner
edits them in one place instead of a settings screen per app.

## Scope

- **The complete product:** [`SPEC.md`](SPEC.md) lists every epic, feature and story of the finished Vault, built or
  not, and what is never in it. Every item there is a ticket.
- **The current finish line:** [`RELEASE.md`](RELEASE.md), milestone MS-26 "Vault Desktop 1.0, local only": the
  Azure profile and projects are removed (Azure was decommissioned 2026-11-26, MAT-T297), Vault's own suites pass,
  and these docs describe the local-only system. After it, MS-93 publishes the package on nuget.org; that is the
  finished product.
- **How to think about it:** [`BIBLE.md`](BIBLE.md) holds the laws, the architecture and the glossary.

Until the Azure removal lands, the repo still carries `MindAttic.Vault.Desktop.Azure`, its tests and an Azure
profile in Vault.Desktop; none of it has anything to connect to. `MindAttic.Vault.Dashboard` (the old LLM health
monitor) is not part of the product.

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

Per-app settings live in `%APPDATA%\MindAttic\<app>\settings.json` (roaming) or `%LOCALAPPDATA%\MindAttic\<app>\`
(per-machine apps). Shared values every app reaches live on the Global tab.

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

`run.ps1` is the shared deploy-lib menu: Redeploy builds Vault.Desktop.Wpf Debug and Release to
`R:\MindAttic\Apps\MindAttic.Vault`, and the Release build installs to `%LOCALAPPDATA%\MindAttic\Vault.Desktop` and
registers the `mindattic-vault://` handler. Vault is not deployed to Azure or Hetzner.

The pre-commit hook (`.githooks/pre-commit`) checks the trusted LLM keys live and blocks a code commit while one is
dead. A commit that only touches `docs/`, Markdown or `.githooks/` skips the check (M.VALT-T218);
`SKIP_LLM_KEY_CHECK=1` remains the offline bypass.

The full API reference for the library is in the XML doc comments (`MindAttic.Vault.xml`) and in the README history
before it became a pointer (MAT-T355).
