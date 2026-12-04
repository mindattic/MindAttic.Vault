---
codex: 1
project: MindAttic.Vault
code: M.VALT
layer: bible
status: living
updated: 2026-12-01
---

# MindAttic.Vault — Project Bible
> Single source of truth for what MindAttic.Vault IS, is NOT, and the rules that keep it coherent.
> README.md says how to build/run and consume the package; this says how to think about the system.

## 1. The one sentence {#M.VALT-§1}
MindAttic.Vault is a credentials-and-settings library for .NET that gives every MindAttic host
**one `IConfiguration`-backed pipeline** for API keys, broker tokens, and per-app preferences —
with the `%APPDATA%\MindAttic` file store as the single local source of truth for every MindAttic
host, which now runs local-only (Azure was decommissioned 2026-11-26, MAT-T297); a host outside
MindAttic can still wire its own `IConfiguration` source upstream (Key Vault, App Configuration,
...) with no code change to Vault.

## 2. The product promise {#M.VALT-§2}
- **One schema, every source.** Secrets are defined once under `MindAttic:Vault` and resolve
  identically from the local APPDATA store and environment variables; Vault itself runs
  local-only now that Azure is decommissioned (MAT-T297, [docs/RELEASE.md](RELEASE.md)), though any
  `IConfiguration` source a host wires upstream still resolves with no code change.
- **Cloud-native by default, zero Azure SDK in the core.** Vault reads through `IConfiguration`;
  callers wire `AddAzureKeyVault(...)` (or AWS/GCP equivalents) upstream and Vault picks the
  values up — no vendor lock-in in the package itself.
- **`%APPDATA%` keyrings are first-class.** `providers.json` keyrings are surfaced as an
  `IConfigurationSource`, so a dev machine's files and a production host's settings share one
  schema.
- **Read-only in production, writable on the laptop.** Configuration-backed stores throw on
  writes; settings UIs land in the file-backed fallback only.
- **One keyring, many apps.** Each app can hold its own key for a provider and fall back to the
  shared default, without ever changing what another app resolves.
- **Runs anywhere.** Root resolution works on Windows, Linux, macOS, iOS and Android and never
  aborts host startup.
- **Settings stay roaming, secrets stay cloud-native.** Per-app preferences roam via `%APPDATA%`;
  secrets follow the .NET cloud-native convention and live in `IConfiguration`.

## 3. What it is NOT {#M.VALT-§3}
- **NOT a secrets manager / vault server.** It does not store, encrypt, or serve secrets over a
  network. It is a *resolution and projection* layer over sources the host already owns.
- **NOT an Azure SDK wrapper.** The core package has zero Azure-only dependencies. Key Vault is
  reached by registering `AddAzureKeyVault(...)` upstream of Vault, not by Vault calling Azure.
- **NOT a User Secrets source.** MindAttic projects do not use User Secrets (see
  [M.VALT-LAW-3](#M.VALT-LAW-3)); the writable APPDATA store is the single local home so a stale CLI
  value can never mask a freshly-rotated key.
- **NOT a runtime secret writer in production.** `ConfigurationCredentialStore` throws on writes;
  production deploys never mutate secrets at runtime.
- **NOT a UI.** It is a class library with no DOM. `MindAttic.Vault.Desktop.Wpf` is the one native
  app where keys and settings are edited (see [M.VALT-§4.1](#41-projects)); `MindAttic.Vault.Dashboard`
  is out of scope (see [M.VALT-§4.1](#41-projects)). Neither is part of the published package.

## 4. Architecture canon {#M.VALT-§4}

```
                       consumer host (Program.cs)
                                 |
            builder.Configuration.AddMindAtticVaultFiles()  ... AddAzureKeyVault()
                                 |
                         IConfiguration  (composed source chain)
                                 |
        services.AddMindAtticVault(IConfiguration)   <-- DependencyInjection
                                 |
        +------------------------+-------------------------+
        |                        |                         |
  LlmCredentialResolver   BrokerCredentialResolver   JsonSettingsStore<T>
   (Composite)               (Composite)              (per-app settings)
        |                        |
   [ConfigurationCredentialStore]  -> reads IConfiguration  (cloud-native, read-only)
   [LlmCredentialStore/BrokerCredentialStore] -> %APPDATA%\MindAttic\<Bucket>\providers.json (writable)
                                 ^
        MindAtticConfigurationSource projects those same bucket files INTO IConfiguration

  per-app BYOK:  Composite( AppScopedCredentialStore("<app>", shared), shared )
```

Read order for any `GetKey`: explicit DI registration → `IConfiguration` (Key Vault → env vars →
appsettings → `AddMindAtticVaultFiles`) → file fallback → null. First non-empty trimmed value
short-circuits.

### 4.1 Projects
- **`MindAttic.Vault`** — the published library (`net9.0;net10.0`, `<Version>10.0.0</Version>`,
  `PackageId=MindAttic.Vault`). The only thing in the NuGet artifact. The csproj `<Version>` is the
  authoritative version; prose never overrides it.
- **`MindAttic.Vault.Tests`** — NUnit suite (`net10.0`), `InternalsVisibleTo` target. Not packable.
- **`MindAttic.Vault.Desktop.Core`** — platform-agnostic app logic for Vault.Desktop (`net10.0`),
  `InternalsVisibleTo MindAttic.Vault.Desktop.Tests`. References `MindAttic.Vault`. Not packable;
  not part of the package.
- **`MindAttic.Vault.Desktop.Wpf`** — RFC 0003 ("LAMP"): the one native app (`net10.0-windows`,
  WPF, `<Version>1.0.0</Version>`) where every MindAttic app's settings and keys are edited. Never
  network-exposed (no Kestrel, no WebView, no HTTP server); deployed by `run.ps1` to
  `R:\Apps\MindAttic.Vault` (the Release folder, MAT-T550) and installed with the `mindattic-vault://`
  handler. References `MindAttic.Vault` and `MindAttic.Vault.Desktop.Core`. Not packable; not part
  of the package.
- **`MindAttic.Vault.Dashboard`** — the RFC 0001 Blazor LLM-health-monitor app. **Out of scope**:
  Azure was decommissioned (MAT-T297) and the Dashboard is on the "Never in the product" list
  (SPEC.md §2.2); Vault.Desktop's own key health covers the need and the folder's retirement is
  the owner's call. **NOT in `MindAttic.Vault.slnx`; NOT part of the package.**

### 4.2 Domain model (NOUNS)
- **Bucket** — a credential category whose folder name equals its config section
  (`MindAttic:Vault:<Bucket>`): `LLM`, `Brokers`, `Tokens`, `Subtitles`, `Notifications`,
  `AudioStore`, plus the file-only `Ftp`. Cataloged in [M.VALT-§9](#M.VALT-§9).
- **Provider** — a keyed entry inside a bucket (e.g. `claude`, `alpaca-paper`) holding a typed
  credential triplet/record. An app-scoped provider id is `{appId}-{provider}` (e.g.
  `automata-claude`).
- **Key pool** — an ordered list of keys for one provider (`CredentialPoolEntry`: key + optional
  label); the first entry is mirrored to the plain `apiKey` field.
- **Credential** — the resolved secret value (apiKey / secret / token) for a provider.
- **Source** — an `IConfigurationSource` or store the resolution chain walks (APPDATA file,
  env vars, appsettings, Key Vault, explicit DI).
- **Setting** — a per-app, non-secret preference object persisted as `settings.json` (roaming) or
  under `%LOCALAPPDATA%` (per-machine).

### 4.3 Key services (VERBS)
- **`MindAtticConfigurationSource` / `…Provider`** (`Configuration/`) — *project* APPDATA bucket
  files into `IConfiguration` under the standard schema; flatten objects/arrays/scalars; optional
  `ReloadOnChange`.
- **`ConfigurationBuilderExtensions.AddMindAtticVaultFiles()`** (`Configuration/`) — register the
  source on an `IConfigurationBuilder`.
- **`LlmCredentialStore` / `BrokerCredentialStore` / `CredentialStore` / `TokenStore`**
  (`Credentials/`) — *read/write* the file-backed APPDATA stores (3-tier precedence, atomic
  write with `.bak`, type inference).
- **`FtpCredentialStore`** (`Credentials/`) — *read/write* the single flat FTP(S) deploy record at
  `%APPDATA%\MindAttic\Ftp\ftp.json` (field names match MindAttic.Deploy's existing shape;
  `MINDATTIC_FTP_CREDENTIALS` overrides the directory). File-only; not projected into
  `IConfiguration`.
- **`ConfigurationCredentialStore`** (`Credentials/`) — *read* a fixed config section; throws on write.
- **`CompositeCredentialStore`** + **`LlmCredentialResolver` / `BrokerCredentialResolver`**
  (`Credentials/`) — *chain* stores (config → file); writes target the file fallback.
- **`AppScopedCredentialStore`** (`Credentials/`) — *namespace* every provider id under `{appId}-`
  so many apps share one keyring. Composed in front of the shared store it gives "this app's own
  key, else the shared default"; writes land only under the app's prefix (per-app BYOK).
- **`IRotatingKeyStore`** (`Credentials/`) — *get/set* a provider's key pool. Implemented by
  `CredentialStore` (and so the LLM/Broker stores), `CompositeCredentialStore` and
  `AppScopedCredentialStore`; a single-key provider never gains an `apiKeys` array on disk.
- **`KeyResolver`** (`Resolution/`) — *compose* an explicit resolution chain for non-DI code.
- **`ServiceCollectionExtensions.AddMindAtticVault(...)` / `AddVaultAppSettings<T>(...)`**
  (`DependencyInjection/`) — *register* the resolvers/stores in DI.
- **`VaultPaths` / `EnvironmentOverlay`** (`Paths/`) — *compute* the roaming/local roots and
  *overlay* env vars onto settings. Root resolution is an ordered chain that never throws
  ([M.VALT-LAW-7](#M.VALT-LAW-7)):
  1. `MINDATTIC_VAULT_ROAMING_ROOT` / `MINDATTIC_VAULT_LOCAL_ROOT`, used verbatim;
  2. the matching `Environment.SpecialFolder` (the normal answer on Windows, macOS, iOS, Android);
  3. the platform convention from the environment — `%APPDATA%`/`%LOCALAPPDATA%` on Windows,
     `~/Library/Application Support` on Apple, `$XDG_CONFIG_HOME`/`$XDG_DATA_HOME` (else
     `~/.config`, `~/.local/share`) on Linux and Android;
  4. `$HOME`/`%USERPROFILE%` → `.mindattic/{config,data}`;
  5. `{AppContext.BaseDirectory}/.mindattic/{config,data}`.

  `ResolveRoaming()` / `ResolveLocal()` return the path and the `VaultRootSource` that produced
  it; `Describe()` prints both for startup diagnostics. `VaultPaths.LoggingDbPath(appId)` is a
  second, narrower helper in the same spirit as `LocalApp`: it names where MindAttic.Log's
  standalone `MindAttic.Log.db` lives for a given app (`%APPDATA%\MindAttic\Logging\<appId>\`,
  deliberately roaming so a user clearing an app's local cache can't take its logs with it). Unlike
  a credential bucket, `Logging` is not projected into `IConfiguration` and has no `providers.json`
  — see [M.VALT-§9](#M.VALT-§9).
- **`WorkspacePaths`** (`Paths/`) — the machine's workspace root, Temp folder and Release folder (`<Temp>\Apps`), chosen at
  setup (M.ORCH-T2620, M.VALT-T263): `MINDATTIC_WORKSPACE` / `MINDATTIC_TEMP`, then `Workspace` / `TempFolder` in
  `%LOCALAPPDATA%\MindAttic\Setup\setup.json`, then the defaults `D:\Projects\MindAttic` and `R:\`. Returned without a
  trailing separator except a drive root. The C# twin of `mindattic-agent-standard\shared\paths.ps1`.
- **`JsonSettingsStore<T>`** (`Settings/`) — *load/save/update* per-app JSON settings.

## 5. The Laws {#M.VALT-§5}
This bible **inherits the org-wide House Rules** at
[`../../MindAttic.HouseRules.md`](../../MindAttic.HouseRules.md) by reference — they are not restated
here. The directly load-bearing ones for Vault: whole-number versioning
([HOUSE-LAW-1](../../MindAttic.HouseRules.md#HOUSE-LAW-1)), credentials-through-Vault
([HOUSE-LAW-3](../../MindAttic.HouseRules.md#HOUSE-LAW-3)), provider-agnostic LLMs via Legion
([HOUSE-LAW-4](../../MindAttic.HouseRules.md#HOUSE-LAW-4)), and verified-not-asserted done
([HOUSE-LAW-8](../../MindAttic.HouseRules.md#HOUSE-LAW-8)).

Project-specific laws below:

### {#M.VALT-LAW-1} M.VALT-LAW-1 — One schema, every source
Every source surfaces the identical shape under `MindAttic:Vault`. Section names are constants in
`VaultConfigurationKeys` — never hard-code the strings. The same wiring resolves keys on a laptop,
on App Service, and via Key Vault with no code change.

### {#M.VALT-LAW-2} M.VALT-LAW-2 — Folder name == config section
The single on-disk invariant: a bucket's folder under `%APPDATA%\MindAttic\` **equals** its config
section's final segment (`MindAttic:Vault:<Bucket>`). Each file is a faithful image of its config
subtree. Never split one credential across two stores.

### {#M.VALT-LAW-3} M.VALT-LAW-3 — APPDATA is the single local source of truth; no User Secrets
The writable `%APPDATA%\MindAttic\<Bucket>\` store is the one local home for every credential. Do
**not** add `AddUserSecrets(...)` or `<UserSecretsId>` to any MindAttic project — User Secrets
ranks above the writable store and could silently mask a freshly-rotated key. Production stays
env vars / App Service Application Settings / Key Vault. (Sharpens
[HOUSE-LAW-3](../../MindAttic.HouseRules.md#HOUSE-LAW-3).)

### {#M.VALT-LAW-4} M.VALT-LAW-4 — Read-only in production
`ConfigurationCredentialStore` throws `NotSupportedException` on writes. Composite resolvers route
writes to the file fallback only — appropriate for a dev laptop, never for a production deploy.

### {#M.VALT-LAW-5} M.VALT-LAW-5 — No Azure SDK in the core package
The published `MindAttic.Vault` has zero Azure-only dependencies. Key Vault / AWS / GCP are reached
by registering their `IConfigurationSource` upstream of `AddMindAtticVault(...)`. Azure packages
appear only in the separate Dashboard app, never in the library.

### {#M.VALT-LAW-6} M.VALT-LAW-6 — Atomic writes, never touch real %APPDATA% in tests
File stores write atomically (temp + swap, `.bak` retained) and tolerate malformed/empty input by
falling back to defaults. Tests redirect every path via env vars
(`MINDATTIC_VAULT_ROAMING_ROOT`, `MINDATTIC_LLM_CREDENTIALS`, `MINDATTIC_BROKER_CREDENTIALS`,
`MINDATTIC_FTP_CREDENTIALS`) or temp directories — no test ever reads or writes the developer's
real `%APPDATA%`.

### {#M.VALT-LAW-7} M.VALT-LAW-7 — Root resolution never throws
`VaultPaths` always returns a rooted, non-blank root via the chain in [M.VALT-§4](#M.VALT-§4). Vault sits
in the `IConfiguration` chain, so a throw there aborts host construction (e.g. on a Linux App
Service worker) before any application code runs. An explicit override env var always wins, and a
host that resolves through `Environment.SpecialFolder` never resolves anywhere else. Every
environment dependency is injectable so each platform branch is tested from any OS.

## 6. Verified state {#M.VALT-§6}
- **Versioning:** `MindAttic.Vault.csproj` `<Version>10.0.0</Version>`; `MindAttic.Vault.Desktop.Wpf.csproj`
  `<Version>1.0.0</Version>` — both whole-number compliant
  ([HOUSE-LAW-1](../../MindAttic.HouseRules.md#HOUSE-LAW-1)). The library is packed to the local
  family feed; nuget.org still lists only early 0.x versions (publishing there is the next
  milestone, MS-93).
- **Build:** `dotnet build MindAttic.Vault.slnx` builds clean on `main`. ✅
- Current test evidence, deploy path and the owner's sign-off checks are tracked in
  [docs/RELEASE.md §6](RELEASE.md#6-current-verified-state), which is refreshed as work lands;
  this section only pins the version numbers above.
- **Dashboard:** `MindAttic.Vault.Dashboard` is out of scope (see [M.VALT-§4.1](#41-projects)); not
  built by the solution, not covered by the test suite.

## 7. Active frontier {#M.VALT-§7}
`docs/RELEASE.md`: the current milestone and its epics. The whole product, built and unbuilt, is
in [docs/SPEC.md](SPEC.md).

## 8. Quality bar {#M.VALT-§8}
A change is **done** ([HOUSE-LAW-8](../../MindAttic.HouseRules.md#HOUSE-LAW-8)) only when:
1. `dotnet build MindAttic.Vault.slnx` is clean for **both** `net9.0` and `net10.0`.
2. `dotnet test MindAttic.Vault.slnx` is green (live-network tests may be skipped, never failing).
3. Any new public type ships XML doc comments (the package emits `MindAttic.Vault.xml`).
4. New credentials/buckets honor [M.VALT-LAW-2](#M.VALT-LAW-2) (folder == section) and have a store/
   source projection test that redirects `%APPDATA%` ([M.VALT-LAW-6](#M.VALT-LAW-6)).
5. A public-surface change bumps the major version in the csproj
   ([HOUSE-LAW-1](../../MindAttic.HouseRules.md#HOUSE-LAW-1)).
6. The user story carrying the change is `✅` only with its verifying test named in
   [USER_STORIES](USER_STORIES.md).

## 9. Glossary {#M.VALT-§9}
- **Bucket** — credential category; folder == `MindAttic:Vault:<Bucket>`. Canonical set:
  - `LLM` — `providers.json`: `{ id: { type, apiKey, apiKeys?, model, maxTokens } }`.
  - `Brokers` — `providers.json`: `{ id: { type, apiKey, secret, baseUrl } }`.
  - `Tokens` — `tokens.json`: flat `{ github: "...", "nuget-org": "..." }`.
  - `Subtitles` — `providers.json`: `{ OpenSubtitles: { user, password } }`.
  - `Notifications` — `providers.json`: `{ email: { smtpHost, smtpPort, username, password, from }, toEmail }`.
  - `AudioStore` — `providers.json`: `{ provider, container, connectionString }`.
  - `Ftp` — `ftp.json`: one flat FTP(S) record; file-only, read by `FtpCredentialStore`, not
    projected into `IConfiguration`.
  - `Databases` — `providers.json`: `{ Name: { host, port?, database, user?, password?, passwordFile?,
    serverCertificate?, trustServerCertificate?, connectTimeout? } }`, read by `DatabaseRegistry`, each entry
    projected as `ConnectionStrings:<Name>`. An entry without `password` may name a `passwordFile`
    (`{ Login, Protected }`: lowercase hex of DPAPI CurrentUser-sealed UTF-8, no entropy — the Orchestrator's
    `mesh db grant` format; `%APPDATA%`-style variables expand); it is used only when `Login` matches the
    entry's `user` (case-insensitive). A plain `password` wins. Off Windows or on any failure the password
    stays empty and `DatabaseRegistry.Warnings` records one line, never the secret.
  - `Logging` — **not a credential bucket**: a plain roaming-root folder
    (`%APPDATA%\MindAttic\Logging\<appId>\MindAttic.Log.db`), one subfolder per app, resolved only
    via `VaultPaths.LoggingDbPath(appId)`. No `providers.json`, no `IConfiguration` projection,
    nothing to encrypt — it exists so every app's standalone MindAttic.Log database lives under the
    shared Vault root instead of each app inventing its own location. See MindAttic.Log's own
    `docs/BIBLE.md` §4 for the sink that writes there.
- **Provider** — a keyed entry in a bucket (`claude`, `alpaca-paper`, …).
- **App-scoped id** — `{appId}-{provider}` (e.g. `tutor-claude`), written by `AppScopedCredentialStore`.
- **Key pool** — the ordered keys for one provider (`IRotatingKeyStore`); entry 0 mirrors `apiKey`.
- **Resolver** — a `CompositeCredentialStore` chaining config → file (e.g. `LlmCredentialResolver`).
- **Source** — an `IConfigurationSource`/store in the read chain.
- **Roaming vs local** — roaming settings live in `%APPDATA%`; per-machine caches/data in
  `%LOCALAPPDATA%`.
- **Trusted panel** — (Dashboard) the gating provider set (`claude`, `openai`, `gemini`,
  `deepseek`) whose votes decide the overall confidence verdict.
