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

### E6. Retire Azure profile — M.VALT-T129 — MS-26
Vault.Desktop and the solution carry no Azure code.

#### F6.1 Local-only Desktop profile — M.VALT-T131 — MS-26
- Task: **Remove Vault.Desktop Azure profile** — M.VALT-T126.
  Acceptance: given Vault.Desktop starts, then only the Local profile exists and nothing references Azure; Local
  behaviour is unchanged.

#### F6.2 Delete Azure projects — M.VALT-T132 — MS-26
- Task: **Delete Vault.Desktop.Azure projects** — M.VALT-T135.
  Acceptance: `MindAttic.Vault.slnx` builds with no Azure project or package reference.

### E7. Local-only documentation — M.VALT-T130 — MS-26
#### F7.1 README current — M.VALT-T133 — MS-26
- Task: **README pointer to docs wiki** — M.VALT-T156 (README becomes the generated pointer; content lives in
  `docs/overview.md`).
- Task: **Overview describes the local-only system** — M.VALT-T13 (after M.VALT-T135).
#### F7.2 BIBLE current — M.VALT-T134 — MS-26
- Task: **Rewrite BIBLE for local-only Vault** — M.VALT-T136.

### E8. Main builds and passes — M.VALT-T161 — MS-26
#### F8.1 Desktop regressions fixed — M.VALT-T162 — MS-26
- Task: **Credentials save leaves nothing beside the file** — M.VALT-T138.
- Task: **Equal-width tabs re-apply on growth** — M.VALT-T142.
#### F8.2 Ecosystem suite reads real files — M.VALT-T163 — MS-26
- Task: **Ecosystem tests accept a UTF-8 BOM** — M.VALT-T143.

### E9. Public package — M.VALT-T195 — MS-93
#### F9.1 nuget.org release — M.VALT-T196 — MS-93
- **S9.1.1 Publish Vault to nuget.org** — M.VALT-T197 — MS-93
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
- **Uses:** `Microsoft.Extensions.Configuration`/`DependencyInjection`/`Options` 9.0.0; MindAttic.Components
  (Vault.Desktop UI).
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

## 8. Change log
| Date | Change to scope | Ticket |
|---|---|---|
| 2026-11-30 | Specification written from README, BIBLE, RFC 0003, lamp-migration.md, the code and the ticket history; built work recorded as closed epics E1–E5 (M.VALT-T164..T194); 21 per-test failure tickets merged into three fixes under the new epic E8; nuget.org publish (README's one stated limitation, and a prerequisite of Legion's nuget.org release) is the second and final milestone, MS-93 (E9, M.VALT-T195..T199). The docs define no other finished-product work. | MAT-T367 |
