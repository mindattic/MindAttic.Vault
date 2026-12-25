---
layer: plan
status: living
ticket: M.VALT-T338
---
# MindAttic.Vault: Electron port, callers and inventory

The WPF app `MindAttic.Vault.Desktop.Wpf.exe` becomes `MindAttic.Vault.Desktop.Electron.exe` with its backend
`MindAttic.Vault.Desktop.UiHost.exe` (docs/SPEC.md E11, epic M.VALT-T276, MAT-T732,
`mindattic-agent-standard/docs/ELECTRON-STANDARD.md`).

Searched on 2026-12-25: every git repo in the workspace `D:\Projects\MindAttic` (tracked and untracked files that
git doesn't ignore; `MindAttic.Vault` itself read separately), `R:\Apps` and Start-menu shortcuts, the per-user
protocol key, environment variable, Run key and Windows scheduled tasks, Auto.GamePlay's TourGroup and
MindAttic.Scheduler. Left out: the stray checkouts `.orch-main-check` and `_orch_T3322_check`, the copy
`MindAttic.Components.SIDEBAR`, ticket dumps and logs.

Line numbers: this repo at commit `e56fa08`; other repos as checked out on 2026-12-25. On that day this checkout also
held uncommitted work that moves `DesktopLog.cs`, `DesktopServices.cs` and `Services/*.cs` (audit log, state, single
instance, protocol registration, dialogs interface and others) from `MindAttic.Vault.Desktop.Wpf` into
`MindAttic.Vault.Desktop.Core`, and adds an `ApplicationIcon` to the WPF project. It changes no XAML, and the names
below (log application, state and audit files, registry key) are the same in the moved files.

Verdicts: **kept** (the UiHost or the kit keeps it), **repointed** (a task changes the caller), **shimmed**
(`MindAttic.Components.Electron.Shim` built under the old exe name relays argv to the Electron exe, M.VALT-T341).

## The contract

| Name | Defined at | Verdict |
|---|---|---|
| Exe `MindAttic.Vault.Desktop.Wpf.exe` (`VaultDesktopContract.ExeName`) | `MindAttic.Vault/Launch/VaultSettings.cs:107`; used by `FindExe` (:130-146) and `TryStart` (:208-222) | **shimmed**: compiled into the NuGet package every consumer ships (shim, then a new package: M.VALT-T341) |
| Deployed paths `DefaultExePath`, `LegacyExePath` (`%LOCALAPPDATA%\MindAttic\Vault.Desktop`) | `VaultSettings.cs:121,124` | **shimmed**: old binaries look there; a stale legacy copy is still found when the Release copy is missing |
| `MINDATTIC_VAULT_DESKTOP_EXE` | `VaultSettings.cs:108`; set by `run.ps1:44-50` | **repointed** in this repo (M.VALT-T335); the shim covers a user variable left on the old name |
| `--app <id> [--setting <name>]` | `VaultSettings.cs:45,62-63` | **kept**: `createApp({ launch: { app: "--app", setting: "--setting" } })`, validated by `VaultOpenRequest` in the UiHost (M.VALT-T324) |
| `mindattic-vault://open?app=&setting=` | `VaultSettings.cs:18,48,73-101`; key `HKCU\Software\Classes\mindattic-vault` (`Services/ProtocolRegistration.cs:51`) | **kept**: `createApp({ protocol: "mindattic-vault" })`, same parsing in the UiHost |
| `--register-protocol` | `Program.cs:15,20,38-49`; called by `run.ps1:52`; `App.xaml.cs:59` also registers on start | **kept**, moves to the UiHost; it must register the Electron exe, not the UiHost |
| `--write-device-keys <file> <appId> VAR=provider ...` | `MindAttic.Vault/Provisioning/DeviceKeyFile.cs:102-108`; `Program.cs:21`. Exit 0, 2 (key missing) or 1 | **kept**, moves to the UiHost. No caller found in the workspace |
| Named pipe `MindAttic.Vault.Desktop.<user hash>`, current user only | `VaultSettings.cs:115`; client `:193-204`, server `:251-305`, listening from `App.xaml.cs:77` | **kept**: the UiHost listens on it, every consumer's `VaultSettings.Open` writes to it |
| Mutex `Local\MindAttic.Vault.Desktop.<user hash>` | `VaultSettings.cs:118`; `Services/SingleInstance.cs:26` | **kept** while both apps are installed (below), then replaced by the kit's single-instance lock. No other program uses it |
| MindAttic.Log application `MindAttic.Vault.Desktop` | `DesktopLog.cs:18` | **kept**: the UiHost logs under it |
| State `%APPDATA%` bucket `Vault.Desktop`, `state.json` | `Services/DesktopState.cs:33-34` | **kept**: the UiHost reads the same file (M.VALT-T325) |
| Audit `%LOCALAPPDATA%\MindAttic\Vault\audit.db` | `Services/AuditLog.cs:52,78` | **kept** |
| App-bus source names, AutomationIds | none | |

Paths without a folder are under `MindAttic.Vault.Desktop.Wpf/`.

Three points for the port:

- While both apps are installed they share the pipe name. The UiHost should listen only while it holds the mutex above,
  so a request can't reach the app that isn't showing.
- The kit registers the protocol on every start by default. Pass `registerProtocol: false` until the default switch
  (M.VALT-T335), or the first run of the Electron app takes the link away from WPF.
- The shim starts the Electron exe and returns at once, so `--register-protocol` and `--write-device-keys` through the
  old name would neither run headless nor report their exit code. Their callers must name the UiHost.

## Callers that name the exe

| Caller | Where | Verdict |
|---|---|---|
| Start-menu shortcut `R:\Apps\MindAttic Apps\MindAttic.Vault.lnk` | targets `R:\Apps\MindAttic.Vault\MindAttic.Vault.Desktop.Wpf.exe`, generated from `run.ps1`'s `Exe` | **repointed** with `run.ps1` (M.VALT-T330, M.VALT-T335) |
| `mindattic-vault` protocol command and `MINDATTIC_VAULT_DESKTOP_EXE` on this PC | both name the Release copy above | **repointed** by `run.ps1`'s PostBuild (M.VALT-T335) |
| This repo's `run.ps1` | `run.ps1:41-42,46,52` | **repointed** (M.VALT-T330, M.VALT-T335) |
| Auto.GamePlay TourGroup entry `MindAttic.Vault` | `Auto.GamePlay/tours/mindattic.tourgroup.json:828-848` | **repointed**: AUTO-T152 |
| MindAttic.Showcase catalogue | `MindAttic.Showcase/catalog.json:54` | **repointed**: M.VALT-T342 (that repo has no ticket database) |
| Orchestrator installer | `MindAttic.Orchestrator/release.ps1:120-165`, `setup-node.ps1:232` | **repointed**: M.ORCH-T5692. Both still use the `%LOCALAPPDATA%` copy that `run.ps1` no longer installs (M.VALT-T270) |
| Orchestrator test sample path | `MindAttic.Orchestrator/tests/MindAttic.SideBar.Tests/DesktopPinPolicyTests.cs:19` | **kept**: any path under the workspace would do |
| This repo's ecosystem test of the installed copy | `MindAttic.Vault.Ecosystem.Tests/DeepLinkTests.cs:60-61` | **kept**: follows `VaultDesktopContract` |
| MindAttic.Scheduler jobs, Windows scheduled tasks, Run key | none | |

## Apps that open Vault through the package

All **shimmed**: they call `VaultSettings.Open` or `Link`, which keeps the pipe and the protocol above, and fall back
to starting the exe named in their copy of the package. Each picks up the new `ExeName` with its next package bump;
no code change.

| Repo | Where |
|---|---|
| Automata | `Automata.App/WindowsShellActions.cs:14`, `Automata.Core/Automation/Storage/AutomataVaultSettings.cs:69`, `src/Automata.UiHost/HostAdapters.cs:14` |
| Formicarium | `dashboard/Formicarium.Dashboard/Components/Pages/Camera.razor:51,55` |
| IdeaCms | `src/IdeaCms.Blazor/Components/Pages/Admin/SettingsPanel.razor:27` |
| JobHunt | `JobHunt.App/WpfShellActions.cs:43`, `JobHunt.UiHost/ElectronShellActions.cs:26` |
| MediaButler | `MediaButler/Settings/SettingsCog.cs:21` |
| MindAttic.Browser | `src/MindAttic.Browser/MainWindow.xaml.cs:418` |
| MindAttic.Launcher | `MindAttic.Launcher/Menus/ProjectSetupMenu.cs:18`, `Menus/SettingsMenu.cs:16` |
| MindAttic.Media.Capture | `src/MindAttic.Media.Capture.Tray/TrayApp.cs:193` |
| MindAttic.Media.Viewer | `src/MindAttic.Media.Viewer.Core/ViewerSettings.cs:76` |
| MindAttic.Orchestrator | `src/MindAttic.SideBar.Core/Settings/OrchestratorVaultSettings.cs:4512`, `Ui/Dashboard/PreferencesModel.cs:90` |
| MindAttic.Tickets | `src/MindAttic.Tickets.Desktop/ViewModels/MainViewModel.Settings.cs:20` |
| OpenCredentials | `v2/Blazor/Components/Pages/Settings.razor:126,129` |
| ProcessLogger | `ProcessLogger.Frontend/MainWindow.xaml.cs:82`, `src/ProcessLogger.UiHost/Program.cs:29` |
| Prose | `src/Prose.Core/Ui/SettingsUiService.cs:44,47` |
| TaxRateCollector | `TaxRateCollector.Infrastructure/Services/SettingsService.cs:299,305`; link in `TaxRateCollector.Blazor/Components/Layout/MainLayout.razor:37` |
| ThinkTank | `ThinkTank.Core/Services/ThinkTankSettings.cs:399,405`; link in `ThinkTank.Shared/Components/Layout/NavMenu.razor:12` |
| Tutor | `Tutor.Core/Services/SettingsCog.cs:18,26`; link in `Tutor.Shared/Components/Layout/TopMenu.razor:41` |
| Unstuck | `src/Unstuck.UiHost/Desktop.cs:27` |

A setting name holds colons (`MindAttic:Settings:...`). Chromium refuses to start when a switch follows a bare value
that looks like a URL; `ToArgs` puts `--setting` last, so keep that order.

## Windows and views

| XAML (under `MindAttic.Vault.Desktop.Wpf/`) | Lines | Becomes |
|---|---|---|
| `MainWindow.xaml` | 64 | the kit shell: profile picker, two notices, tab strip, status bar |
| `Views/GetStartedView.xaml` | 68 | page "Get Started" |
| `Views/KeysView.xaml` | 104 | page "Keys" |
| `Views/KeysCreditsView.xaml` | 88 | page "Keys and credits" |
| `Views/CredentialsView.xaml` | 121 | page "Credentials" |
| `Views/AppSettingsView.xaml` | 96 | one page per settings manifest, titled by the app's display name |
| `Views/ViewTemplates.xaml` | 24 | view-model to view mapping; not needed |
| `App.xaml` | 15 | kit theme; not needed |

Dialogs are message boxes only (`Services/UiServices.cs:41-49`): a Yes/No confirmation defaulting to No, a warning and
an information box.

`createApp({ window: { width: 1100, height: 760, minWidth: 640, minHeight: 420 } })` (`MainWindow.xaml:7`), title
`MindAttic Vault` (`ViewModels/MainViewModel.cs:82`). The window's position, size and maximized state are remembered
and clamped to a monitor.

## Names a tour, test or doc uses

No element has an AutomationId, and the only `x:Name`s (`Tabs`, `Form`, `Secret`, `NewSecret`, `SaveValue`) are used by
the views' own code: no tour, test or doc names them.

The TourGroup entry clicks tabs by their text, so these must stay the tabs' accessible names:

| Stop | Title at | Kept as |
|---|---|---|
| `Keys` | `ViewModels/KeysViewModel.cs:36` | tab accessible name `Keys` |
| `Keys and credits` | `ViewModels/KeysCreditsViewModel.cs:33` | tab accessible name `Keys and credits` |
| `Get Started` | `ViewModels/GetStartedViewModel.cs:59` | tab accessible name `Get Started` |

The entry has `record: false`. Under `--tour` the Electron app must show demo state, never stored keys.
