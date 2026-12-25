---
layer: spec
status: living
---
# MindAttic.Vault — Product specification

> The complete product, written down before it is built (owner, 2026-11-30, MAT-T360). Every epic, feature and
> story the finished product will have is listed here, built or not. The ticket tree mirrors this file one to one:
> every ID below is a ticket. Nothing gets built unless it is here, and anything taken out of here is closed wont-do
> in the tree. `docs/RELEASE.md` says which part of this the current milestone delivers.

## 1. Product definition
**Place in the ecosystem:** Vault is the platform owner of **credentials and settings** (`docs/ECOSYSTEM.md` §2.1):
every key and setting in every repo resolves through it, and its LLM Health Dashboard is where every key is checked and
fixed.

MindAttic.Vault is the one home for keys and settings across every MindAttic app. The `MindAttic.Vault` library gives
each app one `IConfiguration`-backed pipeline for API keys, broker credentials, tokens and per-app settings, with
`%APPDATA%\MindAttic` as the single local source of truth. `MindAttic.Vault.Desktop.Wpf` is the one native app where
the owner edits all of it; every app's cog opens it at that app's own tab. The finished product is that library and
that app, local only: no app keeps its own settings screen, no key is copied per app, and nothing talks to a cloud
secret store.

## 2. Scope boundary
### 2.1 In the product
- File-backed credential stores for every bucket, safe under concurrent writers and unreadable files.
- Composable resolution: configuration in front of files, read-only configuration stores, per-app keys, key pools.
- An `IConfiguration` projection of every bucket and app settings file, with reload on change.
- Cross-platform roots, per-app JSON settings stores, global settings and one-line DI registration.
- The LAMP model: settings manifests, a shared provider catalog with named keys, assignments, health and failover,
  and opening Vault.Desktop from any app.
- Vault.Desktop: tabs for keys, credential groups, global and every app; first-run checklist; state memory; audit
  log; folder-permission check; `run.ps1` deploy and `mindattic-vault://` install.
- An ecosystem suite that proves the whole thing on the machine's real AppData.
- The package on nuget.org (MS-93).

### 2.2 Never in the product
- **Azure (or any cloud) profile, Key Vault or App Configuration backends in Vault.Desktop** (M.VALT-T40..T42,
  M.VALT-T63, M.VALT-T122..T125). Azure was decommissioned 2026-11-26 (MAT-T297); the profile is being removed
  (M.VALT-T129). Hosts that want a cloud store can still register its `IConfigurationSource` upstream of Vault, but
  Vault ships nothing for it.
- **`MindAttic.Vault.Dashboard`**, the RFC 0001 LLM health web app (M.VALT-T2..T6). Vault.Desktop's key health covers
  the need; the folder's retirement is the owner's call.
- **A web-exposed settings surface** of any kind (M.VALT-T20..T34; RFC 0003: "no web-exposed settings surface is ever
  built").
- **Encrypted key export/import or DPAPI** (M.VALT-T91, T100, T101). Keys are plain text under `%APPDATA%\MindAttic`
  by RFC 0003 decision; copying that folder seeds a new machine.
- **User Secrets** as a source (M.VALT-LAW-3).
- **Open-ended sweeps** filed as tickets: "run every suite", "/simplify the repo", repeat bughunts, push-every-repo
  chores (M.VALT-T11, T12, T104). Real bugs are filed one at a time.
- **Per-test-case failure tickets.** One failing cause is one fix ticket (M.VALT-T139..T160 were merged this way).

## 3. Users and roles
- **A MindAttic app** (Automata, Tutor, Prose, Legion, Launcher, Psst and the rest): reads its keys and settings
  through the library and opens Vault.Desktop from its cog.
- **The owner**: edits every key, credential group and app setting in Vault.Desktop, on one machine.
- **MindAttic.Deploy**: reads the FTP deploy record.
- **A .NET developer outside the workspace** (MS-93): installs the package from nuget.org.

## 4. Requirements
Status is **built** (closed ticket, with evidence) or **MS-n**: the milestone in §7 that delivers it. Every unbuilt
story is approved and prioritised in build order; the planner splits a story into tasks when the queue reaches it.

### E1. Credential stores and resolution — M.VALT-T164 — built
Every app reads and writes keys through one set of file stores and composable resolvers.

#### F1.1 File-backed credential stores — M.VALT-T165 — built
- **S1.1.1 LLM and broker key files** — M.VALT-T166 — built
  As an app, I want to read and write LLM and broker credentials in the bucket `providers.json` files, so that every
  app on the machine shares one keyring.
  Acceptance:
  - Given a saved key, when another app calls `GetKey`, then it gets the same value; sibling fields are kept on write.
  Evidence: `LlmCredentialStore`, `BrokerCredentialStore` and their tests.
- **S1.1.2 FTP deploy record** — M.VALT-T167 — built
  As MindAttic.Deploy, I want one flat FTP(S) record in `Ftp\ftp.json`, so that `MINDATTIC_FTP_JSON` needs no reshaping.
  Acceptance:
  - Given a saved record, when `TryGetJson()` is called, then it returns the flat blob Deploy expects; no `.bak` of the
    old password remains.
  Evidence: `FtpCredentialStore`, `FtpCredentialStoreTests`.
- **S1.1.3 Single-secret token buckets** — M.VALT-T168 — built
  As an app, I want to get, set and remove single tokens (GitHub, USPS) in a bucket `tokens.json`, so that tokens need
  no provider triplet.
  Acceptance:
  - Given a token set in one instance, when another reads it, then it is found, case-insensitively.
  Evidence: `TokenStore`, `TokenStoreTests`.
- **S1.1.4 Unreadable files kept aside** — M.VALT-T169 — built
  As the owner, I want a credential or settings file that no longer parses copied aside as `.corrupt-<timestamp>`
  before a write replaces it, so that nothing is silently lost.
  Acceptance:
  - Given an unparseable `providers.json`, when a key is saved, then the old bytes survive in a `.corrupt-*` file.
  Evidence: 13bde9c, 4592ccc, 525cda9, 557ecd1.
- **S1.1.5 Cross-process write lock** — M.VALT-T102 — built
  As two apps saving at once, I want token and credential writes serialised across processes, so that neither write
  is lost.
  Acceptance:
  - Given two stores hammering one directory, when both finish, then every write is present.
  Evidence: 0c3840d, a4814ea.
- **S1.1.6 Transient read retry** — M.VALT-T97 — built
  As an app reading during another process's replace, I want a sharing violation retried, so that I never read an
  empty keyring by accident.
  Acceptance:
  - Given a file briefly locked, when it is read, then the read retries and returns the real content.
  Evidence: 9f62a38.

#### F1.2 Resolvers and composition — M.VALT-T170 — built
- **S1.2.1 Config then file resolution** — M.VALT-T171 — built
  As a hosted app, I want `LlmCredentialResolver`/`BrokerCredentialResolver` to return the first non-blank value from
  `IConfiguration`, then the file store, so that the same code runs anywhere.
  Acceptance:
  - Given a key in configuration and a different one on disk, when `GetKey` runs, then configuration wins; writes go
    to the file store.
  Evidence: `CompositeCredentialStore`, `CloudNativeIntegrationTests`.
- **S1.2.2 Read-only configuration store** — M.VALT-T172 — built
  As a production host, I want every write through `ConfigurationCredentialStore` to throw, so that a deployed app
  never mutates its secrets.
  Acceptance:
  - Given a configuration store, when `SetKey` is called, then `NotSupportedException` is thrown.
- **S1.2.3 Per-app own keys** — M.VALT-T173 — built
  As an app, I want my own key for a provider (`{appId}-{provider}`) with a fallback to the shared key, so that testing
  a key in one app never changes another.
  Acceptance:
  - Given no app key, when the app reads, then it gets the shared key; when it writes, only its prefixed entry changes.
- **S1.2.4 Key pools** — M.VALT-T174 — built
  As an app, I want a provider to hold an ordered pool of labelled keys, with the first mirrored to `apiKey`, so that
  single-key callers keep working.
  Acceptance:
  - Given a one-key provider, when it is saved, then no `apiKeys` array is written.

### E2. Configuration and settings — M.VALT-T175 — built
One `IConfiguration` view of every bucket and settings file, plus settings stores and paths that work on every
platform.

#### F2.1 IConfiguration projection — M.VALT-T176 — built
- **S2.1.1 Vault files as a configuration source** — M.VALT-T177 — built
  As a host, I want `AddMindAtticVaultFiles()` to project every bucket file into `IConfiguration` under
  `MindAttic:Vault`, so that files and environment variables share one schema.
  Acceptance:
  - Given `LLM\providers.json` with `claude.apiKey`, when configuration is built, then
    `MindAttic:Vault:LLM:claude:apiKey` holds it.
- **S2.1.2 Merged Vault configuration** — M.VALT-T55 — built
  As an app, I want every app `settings.json`, `Global\settings.json` and the key files exposed as one merged
  `IConfiguration`, so that settings and keys bind like any other options.
- **S2.1.3 Local settings reload** — M.VALT-T178 — built
  As a per-machine app, I want settings saved in Vault.Desktop to reload my configuration tree, so that a change
  applies without a restart.
  Evidence: 7fc1517.

#### F2.2 Paths, settings stores and DI — M.VALT-T179 — built
- **S2.2.1 Roots that never throw** — M.VALT-T180 — built
  As a host on any OS, I want `VaultPaths` to always resolve a rooted roaming and local root through an ordered chain,
  so that startup never aborts (M.VALT-LAW-7).
- **S2.2.2 Settings store contract** — M.VALT-T36 — built
  As an app, I want `ISettingsStore<T>` with `JsonSettingsStore<T>` behind it, so that per-app settings load, save and
  update atomically.
- **S2.2.3 Strict settings load** — M.VALT-T181 — built
  As an app that loads, edits and saves the whole object, I want `LoadStrict`/`TryLoad` to refuse an unreadable file,
  so that I never save defaults over real settings.
  Evidence: 13bde9c.
- **S2.2.4 One-line DI registration** — M.VALT-T182 — built
  As a host, I want `AddMindAtticVault()`, `AddMindAtticVault(configuration)` and `AddVaultAppSettings<T>()`, so that
  every store and resolver is registered in one call.
- **S2.2.5 Global settings** — M.VALT-T77 — built
  As the owner, I want the Global tab to hold exactly what every app should reach (theme, workspace root, alert
  recipient), so that a blank app value follows Global and a set one overrides it.
- **S2.2.6 Default to Desktop 1** — M.VALT-T90 — built
  As the owner, I want a global "Default to Desktop 1" setting, so that MindAttic windows stay off the virtual desktop
  I am gaming on.

### E3. Shared keys and settings model — M.VALT-T183 — built
LAMP core (RFC 0003): apps declare their settings, share named keys and open Vault.Desktop at their own tab.

#### F3.1 Settings manifests — M.VALT-T184 — built
- **S3.1.1 Manifest attributes** — M.VALT-T44 — built
  As an app developer, I want `[SettingsApp]`, `[Setting]`, `[UsesCredential]` and typed hints written to a manifest,
  so that Vault.Desktop builds my tab with no Desktop code change.
- **S3.1.2 Per-machine apps** — M.VALT-T60 — built
  As a per-machine app, I want `[SettingsApp(Local = true)]` to keep my settings in `%LOCALAPPDATA%`, so that big or
  machine-specific settings don't roam.
- **S3.1.3 Tabs named after repos** — M.VALT-T78 — built
  As the owner, I want every app tab named exactly after its repo, so that I find an app by the name I know.

#### F3.2 Shared named keys — M.VALT-T185 — built
- **S3.2.1 Provider catalog** — M.VALT-T43 — built
  As the owner, I want one catalog of provider ids, names, categories, key-page URLs and aliases, so that
  anthropic/claude, google/gemini and xai/grok are one provider each.
- **S3.2.2 Named keys and assignments** — M.VALT-T45 — built
  As the owner, I want named, disable-able keys per provider and an ordered per-app assignment, so that each app uses
  the keys I choose.
- **S3.2.3 Key health and failover** — M.VALT-T46 — built
  As an app, I want a key that returns 401/403 marked failed and one that returns 429 cooled down, so that
  `KeySelector` fails over to the next key.
- **S3.2.4 Named keys through configuration** — M.VALT-T47 — built
  As a hosted app, I want `ConfigurationCredentialStore` to read named key lists and app assignments, so that the
  model works through `IConfiguration` too.
- **S3.2.5 Import old key copies** — M.VALT-T48 — built
  As the owner, I want existing per-app key copies imported into the shared model once, so that migration loses no key.

#### F3.3 Open from any app — M.VALT-T186 — built
- **S3.3.1 Open at my tab** — M.VALT-T58 — built
  As an app (WPF, Blazor or console), I want `VaultSettings.Open(appId, setting)`, so that my cog opens Vault.Desktop at
  my tab and setting.
- **S3.3.2 Protocol handler** — M.VALT-T56 — built
  As a local web app, I want `mindattic-vault://` registered per user, so that a link opens Vault.Desktop.
- **S3.3.3 Single instance** — M.VALT-T39 — built
  As the owner, I want a second launch to activate the running Vault.Desktop at the requested tab, so that I never get
  two windows.

### E4. Vault.Desktop app — M.VALT-T187 — built
The one native app where keys, credential groups and every app's settings are edited.

#### F4.1 Shell and tabs — M.VALT-T188 — built
- **S4.1.1 Native app** — M.VALT-T37 — built
  As the owner, I want Vault.Desktop as a native WPF app on MindAttic.Components, so that it looks like the rest.
- **S4.1.2 Tab host** — M.VALT-T38 — built
  As the owner, I want one tab per area (Keys, Credentials, Global, then each app), so that everything is one click
  away.
- **S4.1.3 Equal-width tabs** — M.VALT-T105 — built
  As the owner, I want every tab as wide as the longest name, re-equalised when one grows, so that the strip stays
  tidy. (A regression is open: M.VALT-T142.)
- **S4.1.4 Alphabetical app tabs** — M.VALT-T79 — built
  As the owner, I want app tabs A-Z after Keys, Credentials and Global, so that I find them by name.

#### F4.2 Editing keys, credentials and settings — M.VALT-T189 — built
- **S4.2.1 Keys tab** — M.VALT-T50 — built
  As the owner, I want one section per provider with named keys in failover order, masked values, health, last used,
  used by, Test, add and remove, so that I manage every key in one place.
- **S4.2.2 Credential groups** — M.VALT-T62 — built
  As the owner, I want the structured groups (Notifications, Subtitles, AudioStore, Brokers, FTP, Tokens, Hosting)
  edited as forms, so that I never hand-edit JSON. (A regression is open: M.VALT-T138.)
- **S4.2.3 Get Started checklist** — M.VALT-T51 — built
  As a first-time user, I want a checklist while any required credential has no working key, with key-page links and
  Test, so that I know what to fill in.
- **S4.2.4 Per-app settings tab** — M.VALT-T190 — built
  As the owner, I want each app's tab built from its manifest, typed and grouped, saving only the fields I changed, so
  that editing one setting never rewrites the others.
  Evidence: `AppSettingsViewModel`, a754533.

#### F4.3 Safety and memory — M.VALT-T191 — built
- **S4.3.1 Remembers its state** — M.VALT-T52 — built
  As the owner, I want the last tab, window bounds (clamped to a real monitor), theme and collapsed groups remembered.
- **S4.3.2 Audit log** — M.VALT-T53 — built
  As the owner, I want an append-only log of every save (time, user, app, field names; secrets only as "changed").
- **S4.3.3 Folder permission check** — M.VALT-T54 — built
  As the owner, I want a warning and a one-click fix when the Vault folders are readable by other users or Everyone.

#### F4.4 Install and deploy — M.VALT-T192 — built
- **S4.4.1 Run menu deploy** — M.VALT-T107 — built
  As the owner, I want `run.ps1` to deploy Debug and Release to `R:\MindAttic\Apps\MindAttic.Vault`, install the
  Release exe and register the protocol handler, so that the cog always has an app to open.
  Evidence: 907fb2d.

### E5. Ecosystem verification — M.VALT-T193 — built
#### F5.1 Ecosystem integration suite — M.VALT-T194 — built
- **S5.1.1 Ecosystem suite** — M.VALT-T99 — built
  As the owner, I want a read-only suite over every app's real manifest, settings, keys and links, so that the whole
  workspace is proven on this machine. Evidence: 84a927f.
- **S5.1.2 LAMP final verification** — M.VALT-T57 — built
  As the owner, I want every app to open its Vault.Desktop tab from its cog and keep no settings screen of its own.
  Evidence: `docs/lamp-migration.md`.

### E10. Vault owns every credential — M.VALT-T200 — MS-26 (priority 1000, runs first)
Vault is the one place every LLM and API key lives, is checked and is fixed: the LLM Health Dashboard shows every
provider at a glance, and nothing in the workspace reads a key from anywhere else. Provider data:
`docs/research/llm-provider-catalog.md` (Artificial Analysis top 10, then tier 2).

#### F10.1 Every major provider cataloged — M.VALT-T201 — MS-26
- **S10.1.1 Catalog the top 10 and tier 2** — M.VALT-T205 — MS-26
  As the owner, I want every major LLM provider in the catalog with its check call, balance call, error codes and fix
  URLs, so that adding a key is all it takes to monitor it.
  Acceptance: Given a provider from the research file, when Vault loads the catalog, then it has a base URL, auth
  style, key-check request, keys URL and billing URL.
- **S10.1.2 Verify catalog cells live** — M.VALT-T206 — MS-26
  Acceptance: Given a stored key, when its entry is verified, then each unverified cell is confirmed or corrected and
  dated.

#### F10.2 Check and diagnose every key — M.VALT-T202 — MS-26
- **S10.2.1 Generic probe with overrides** — M.VALT-T207 — MS-26
  As the owner, I want one probe that checks any provider's key without spending tokens.
  Acceptance: Given any cataloged provider, when its key is checked, then one catalog-driven request runs (Anthropic,
  Cohere and DeepSeek use their own request; Perplexity is marked "can't be checked for free").
- **S10.2.2 Plain-words diagnosis** — M.VALT-T208 — MS-26
  Acceptance: Given a failed check, when it is classified, then it reads as one of: key invalid or revoked, account
  not found, out of credits, spend cap reached, rate limited, wrong region or platform, blocked; with the fix URL.
- **S10.2.3 Balances where providers expose them** — M.VALT-T209 — MS-26
  Acceptance: Given DeepSeek, Kimi, OpenRouter (or xAI with a stored management key), when checked, then the balance
  shows, and a balance at or below zero reads "out of credits".

#### F10.3 LLM Health Dashboard — M.VALT-T203 — MS-26 (S10.3.1 requires S10.2.2; S10.3.3 requires S10.3.1-2)
- **S10.3.1 Keys and credits screen** — M.VALT-T210 — MS-26
  As the owner, I want one screen with every provider's status, balance, problem, Fix button and ready-to-run curl
  command, so that I never chase keys app by app.
  Acceptance: Given the dashboard, when I press Check all, then every row shows its verdict, and Fix opens the right
  keys or billing page.
- **S10.3.2 Flag keys outside Vault** — M.VALT-T211 — MS-26
  Acceptance: Given an LLM key in an environment variable, when the dashboard checks, then it is listed as a problem
  with its removal command.
- **S10.3.3 Dashboard docs** — M.VALT-T212 — MS-26 — built
  Acceptance: Given the Keys and credits tab, when the docs are read, then they name the eight verdicts (key
  invalid/revoked, account not found, out of credits, spend cap reached, rate limited, wrong region or platform,
  blocked, OK) with their fix pages, the balance display, the masked-curl copy and copy-with-key actions, Check
  all/Recheck, and the stray-key flagging. Evidence: `docs/overview.md#keys-and-credits-tab`.

#### F10.4 Vault is the only key source — M.VALT-T204 — MS-26
- **S10.4.1 Resolver reads Vault only** — M.VALT-T213 — MS-26
  Acceptance: Given an environment variable and a Vault key for the same provider, when an app resolves the key, then
  the Vault key is used and the variable is ignored.
- **S10.4.2 Remove off-Vault machine keys** — M.VALT-T214 — MS-26 (requires S10.4.1, Legion M.LEGN-T130 and
  Prose PRS-T1405: every consumer reads Vault before the variables go)
- **S10.4.3 Device keys provisioned from Vault** — M.VALT-T217 — MS-26
  As the owner, I want Vault to write a device's key file at provisioning time, so that no device config in any repo
  (Hardware.Claudia) carries a key. Acceptance: Given a device profile, when it is provisioned, then its key file is
  written from the Vault store and nothing with a key is committed.
- Related work in other repos: Legion reads credentials only from Vault and checks health through Vault's probe
  (M.LEGN-T129..T131, which also fixes Legion's Kimi endpoint to api.moonshot.ai); Prose's own LLM clients move onto
  Legion (PRS-T1405); Hardware.Claudia gets its device keys from Vault (HC-T45).

### E6. Vault runs local-only — M.VALT-T129 — MS-26
Vault.Desktop has one Local profile, no Azure projects remain, and the docs describe the local system.

#### F6.1 Local-only Desktop profile — M.VALT-T131 — MS-26
- Task: **Remove Vault.Desktop Azure profile** — M.VALT-T126.
  Acceptance: given Vault.Desktop starts, then only the Local profile exists and nothing references Azure; Local
  behaviour is unchanged.

#### F6.2 Delete Azure projects — M.VALT-T132 — MS-26
- Task: **Delete Vault.Desktop.Azure projects** — M.VALT-T135.
  Acceptance: `MindAttic.Vault.slnx` builds with no Azure project or package reference.

#### F6.3 Overview describes local-only Vault — M.VALT-T133 — MS-26
- Task: **README pointer to docs wiki** — M.VALT-T156 (README becomes the generated pointer; content lives in
  `docs/overview.md`).
- Task: **Overview describes the local-only system** — M.VALT-T13 (after M.VALT-T135).
#### F6.4 BIBLE describes local-only Vault — M.VALT-T134 — MS-26
- Task: **Rewrite BIBLE for local-only Vault** — M.VALT-T136.

(E7 "Local-only documentation", M.VALT-T130, was a documentation bucket: dissolved by MAT-T462, its two features moved
here.)

### E8. Vault Desktop 1.0 released — M.VALT-T161 — MS-26 (the milestone's closing epic)
#### F8.1 Desktop defects closed — M.VALT-T162 — MS-26
- Task: **Credentials save leaves nothing beside the file** — M.VALT-T138.
- Task: **Equal-width tabs re-apply on growth** — M.VALT-T142.
#### F8.2 Ecosystem checks read real files — M.VALT-T163 — MS-26
- Task: **Ecosystem tests accept a UTF-8 BOM** — M.VALT-T143.
#### F8.3 Polish and release Desktop 1.0 — M.VALT-T215 — MS-26
- **S8.3.1 Desktop 1.0 released with sign-off** — M.VALT-T216 — MS-26 (requires E10, E6, F8.1, F8.2)
  As the owner, I want Vault.Desktop 1.0 deployed to R: with current docs and the LLM Health Dashboard working, so
  that I sign off the local-only release.
  Acceptance: Given every MS-26 feature closed, when Release is deployed to `R:\MindAttic\Apps\MindAttic.Vault`, then
  it starts, the dashboard checks every key, and the owner signs off.

### E9. Public package — M.VALT-T195 — MS-93
#### F9.1 nuget.org release — M.VALT-T196 — MS-93
- **S9.1.1 Publish Vault to nuget.org** — M.VALT-T197 — MS-93 (requires S8.3.1, the end of MS-26; Legion's
  nuget.org release M.LEGN-T68 requires this)
  As a .NET developer outside the workspace (and as MindAttic.Legion's nuget.org release), I want to install
  MindAttic.Vault from nuget.org at its current major, so that I need not pack it from source.
  Acceptance:
  - Given a clean build of main, when the package is published, then nuget.org lists the current major and a fresh
    project restores it.
  Owner-only step: the nuget.org API key in the Vault (`Tokens\tokens.json`, `nuget-org`).
#### F9.2 Polish and release — M.VALT-T198 — MS-93
- **S9.2.1 Package page and docs current** — M.VALT-T199 — MS-93 (requires M.VALT-T197)
  As a developer finding MindAttic.Vault on nuget.org, I want the package description, license, project URL and the
  install section of `docs/overview.md` to match the published version, so that I can adopt it without reading the
  source.
  Acceptance:
  - Given the published package, when its nuget.org page and `docs/overview.md` are read, then both name the same
    version and install command; the owner signs off the release.

## 5. Non-functional requirements
- **Platforms:** the library targets `net9.0` and `net10.0` and resolves roots on Windows, Linux, macOS, iOS and
  Android; Vault.Desktop is Windows-only (WPF).
- **Data:** plain JSON under `%APPDATA%\MindAttic` (roaming) and `%LOCALAPPDATA%\MindAttic` (per machine); folder name
  equals config section (M.VALT-LAW-2); atomic writes; credential files keep no `.bak`.
- **Security:** keys are plain text protected by Windows folder permissions (S4.3.3); no web surface; no secret is
  ever logged (the audit log records field names only).
- **Robustness:** reads never crash a host (malformed files fall back, roots never throw); concurrent writers across
  processes are serialised.
- **Versioning:** whole-number majors; a public-surface change bumps the major (HOUSE-LAW-1).

## 6. Interfaces and dependencies
- **Platform concerns it uses (ECOSYSTEM §2.1):** UI controls: MindAttic.Components (Vault.Desktop); shipping:
  `run.ps1` over Agency's deploy-lib (R:\MindAttic\Apps); the plan: MindAttic.Tickets. Libraries:
  `Microsoft.Extensions.Configuration`/`DependencyInjection`/`Options` 9.0.0.
- **Concern it owns:** credentials and settings. No other repo reads a key from env vars, app config or device files
  (E10, M.VALT-T200); Legion's credential and health code calls Vault (M.LEGN-T129).
- **Used by:** every MindAttic app that reads keys or settings (Automata, IdiotProof, JobHunt, MediaButler,
  Authentication, Deploy, IdeaCms, Launcher, Legion, Psst, OpenCredentials, Prose, TaxRateCollector, ThinkTank, Tutor
  and the manifest-declaring apps). Contract: the `MindAttic:Vault` schema, the bucket files, the manifest attributes
  and `VaultSettings.Open`/`mindattic-vault://`.
- **Outside services:** none at runtime; Vault.Desktop's key Test calls each provider's own API with the key under
  test.

## 7. Release sequence
1. **MS-26, Vault Desktop 1.0, local only** (active, `docs/RELEASE.md`): E6 (900), E7 (800), E8 (700).
2. **MS-93, MindAttic.Vault on nuget.org** (planned): E9 (600). Checks: build and pack clean; nuget.org lists the
   package; the owner restores it in a fresh project and resolves a key.
MS-93 is the finished product. The queue runs E6 to E9 top to bottom.

## 8. Electron app
The owner's direction is that every WPF app is rewritten in Electron (MAT-T732, 2026-12-19). This section is the
Vault.Desktop part of it: E11, `MindAttic.Vault.Desktop.Electron`, an Electron + React settings and keys app over a
headless .NET `MindAttic.Vault.Desktop.UiHost`. It is not on a milestone in §7 yet.

- **Shape:** the Electron app uses the shared `@mindattic/electron-*` kit and the UiHost uses
  `MindAttic.Components.Electron.Host`, over an authenticated loopback connection. Services and view models stay in C#
  (`MindAttic.Vault.Desktop.Core`), shared with the WPF app. The port follows Agency's `docs/ELECTRON-STANDARD.md`.
- **Secrets:** no stored secret is ever sent to the renderer, a state patch or a log. Secret fields are write-only
  (set, replace, clear) and show only whether a value is set and where it comes from. Copy-with-key puts the value on
  the clipboard from the UiHost.
- **LAMP:** the Electron app keeps Vault.Desktop's role and RFC 0003 rules: never network-exposed, the one place every
  setting and key is edited, tabs generated from settings manifests, remembered state, and `mindattic-vault://` and
  `--app`/`--setting` open requests.
- **WPF:** `MindAttic.Vault.Desktop.Wpf` keeps building, deploying and running beside the Electron app until the owner
  signs off the parity check, and is then deleted (F11.9).

### E11. Vault Electron app — M.VALT-T276
Features are listed in build order.

#### F11.1 Headless Vault model and UiHost — M.VALT-T277
- **S11.1.1 Vault model runs without WPF** — M.VALT-T278: every service and view model lives in Vault.Desktop.Core
  with no WPF reference, and the WPF app keeps working on top of it.
- **S11.1.2 UiHost serves the Vault model** — M.VALT-T289: the UiHost hosts Desktop.Core headless, loopback only, and
  never puts a secret on the wire.
- **S11.1.3 Vault Electron app on paper** — M.VALT-T292: this section names the features and stories before code lands.

#### F11.2 Electron app scaffold — M.VALT-T294
- **S11.2.1 The Electron app starts and connects** — M.VALT-T295: it opens the kit shell with the tab list and starts
  or reuses the UiHost.

#### F11.3 Profiles and getting started — M.VALT-T298
- **S11.3.1 Profile picker and notices** — M.VALT-T299: the top bar, profile notice, folder-access warning with Fix
  and status bar, at parity.
- **S11.3.2 Get started tab** — M.VALT-T301: at parity.
- **S11.3.3 Profile setup tab** — M.VALT-T303: at parity.

#### F11.4 Keys and credentials — M.VALT-T305
- **S11.4.1 Keys tab** — M.VALT-T306: the shared per-provider key lists, at parity.
- **S11.4.2 Credentials tab** — M.VALT-T308: shared credentials and their per-app assignment, at parity.
- **S11.4.3 Keys and credits tab** — M.VALT-T311: every provider's status, balance, fix and curl, at parity.
- **S11.4.4 Dashboard health verdict** — M.VALT-T313: the Vault.Dashboard LLM health verdict shows on the Keys and
  credits page.
- **S11.4.5 Dashboard browser build** — M.VALT-T315: a read-only, loopback-only browser build of the health page,
  served by Vault.Dashboard's host, with no settings or key editing. It goes against §2.2 (the Dashboard and any
  web-exposed settings surface are never in the product), so it is built only if the owner approves it against that
  rule.

#### F11.5 Generated app settings tabs — M.VALT-T317
- **S11.5.1 App settings tab** — M.VALT-T319: a tab per app, generated from its manifest, at parity.

#### F11.6 Desktop integration — M.VALT-T322
- **S11.6.1 Open requests and single instance** — M.VALT-T323: a second start or a `mindattic-vault://` link opens the
  running app at the requested tab and setting.
- **S11.6.2 Remembered state** — M.VALT-T325: the last profile, tab and window come back on start.

#### F11.7 Build and release beside WPF — M.VALT-T327
- **S11.7.1 Electron ships beside WPF** — M.VALT-T328: the Release build and deploy put the Electron app and the
  UiHost beside `MindAttic.Vault.Desktop.exe`.

#### F11.8 Parity check and default switch — M.VALT-T331
- **S11.8.1 Parity recorded** — M.VALT-T332: a check of every tab, notice, request and shortcut is recorded.
- **S11.8.2 Electron is the default** — M.VALT-T334: after the parity record, app cogs and `mindattic-vault://` open
  the Electron app.

#### F11.9 Callers and contract, then retiring WPF
- **Callers and contract** — M.VALT-T337 (no stories): every caller of the WPF app is listed in
  `docs/ELECTRON-PORT.md` as kept, repointed or shimmed, and the Electron app's `contract.ts`, with its generated C#,
  declares every method and state path the WPF UI needs.
- **Retire the WPF app** — M.VALT-T339 (no stories): after the parity sign-off, the WPF app, its tests and its
  `MindAttic.Components.Wpf` reference are deleted.

## 9. Change log
| Date | Change to scope | Ticket |
|---|---|---|
| 2026-11-30 | Specification written from README, BIBLE, RFC 0003, lamp-migration.md, the code and the ticket history; built work recorded as closed epics E1–E5 (M.VALT-T164..T194); 21 per-test failure tickets merged into three fixes under the new epic E8; nuget.org publish (README's one stated limitation, and a prerequisite of Legion's nuget.org release) is the second and final milestone, MS-93 (E9, M.VALT-T195..T199). The docs define no other finished-product work. | MAT-T367 |
| 2026-11-30 | MAT-T462 single-source pass: 7 renamed (E6 to an outcome, E8 to the closing "Vault Desktop 1.0 released" epic, F10.1, F10.3 and the E7/E8 features), 1 bucket dissolved (M.VALT-T130 into E6), 11 requires added (4 cross-repo: Legion, Prose), MS-26's missing polish-and-release feature added (M.VALT-T215/T216), device-provisioning story added for Hardware.Claudia (M.VALT-T217) | MAT-T463 |
| 2026-11-30 | E10 Vault owns every credential: LLM Health Dashboard, every major provider cataloged (Artificial Analysis top 10 + tier 2), Vault the only key source for Legion and every app (owner request) | M.VALT-T200 |
| 2026-12-24 | Electron app section added (§8, E11): the epic's features and stories with their ticket IDs | M.VALT-T293 |
