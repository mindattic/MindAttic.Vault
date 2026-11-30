---
layer: release
status: living
---
# MindAttic.Vault — Release charter

> The one finish line this repo is working toward. Every open ticket in this repo sits under one of the epics
> below, and every epic is part of the milestone. Work that does not fit is out of scope until this milestone is
> reached (owner, 2026-11-27, MAT-T319).

## 1. What this is
The `MindAttic.Vault` library gives every MindAttic app one `IConfiguration`-backed home for keys and settings
under `%APPDATA%\MindAttic`. `MindAttic.Vault.Desktop.Wpf` is the one native app where those keys and settings
are edited (RFC 0003, "LAMP").

## 2. The milestone: MindAttic.Vault Desktop 1.0, local only {#milestone}
- **Milestone:** MS-26, "Vault Desktop 1.0, local only"
- **Published means:** the `MindAttic.Vault` package (9.x) in `C:\LocalNuGet` for consumers, and
  `MindAttic.Vault.Desktop.Wpf` deployed by `run.ps1` to `R:\MindAttic\Apps\MindAttic.Vault\{Debug,Release}` and
  installed to `%LOCALAPPDATA%\MindAttic\Vault.Desktop` with the `mindattic-vault://` handler.
- **The natural stopping point:** LAMP is finished (every app migrated, M.VALT-T57). Azure was decommissioned on
  2026-11-26 (MAT-T297), so the Azure profile and its project are removed. Once they are gone and the README and
  BIBLE describe the local-only system as it is, Vault is one library and one desktop app with nothing
  half-built. That is a sensible place to stop.

## 3. Done when (acceptance checks)
1. build: `MindAttic.Vault.slnx` builds clean on main, with no Azure project in it.
2. exists: `R:\MindAttic\Apps\MindAttic.Vault\Release\MindAttic.Vault.Desktop.Wpf.exe`.
3. signoff: the owner opens Vault.Desktop from an app's cog, edits a key and a setting on the Local profile and
   saves, and the app picks the change up. No Azure profile appears anywhere.

## 4. Epics, in priority order
| Priority | Epic (ticket) | What it delivers | Features |
|---|---|---|---|
| 1000 | M.VALT-T200 Vault owns every credential | The LLM Health Dashboard, every major provider cataloged, Vault the only key source | M.VALT-T201 Every major provider cataloged (1090), T202 Check and diagnose every key (1080), T203 LLM Health Dashboard (1070), T204 Vault is the only key source (1060) |
| 900 | M.VALT-T129 Vault runs local-only | One Local profile, no Azure projects, docs that describe the local system | M.VALT-T131 Local-only Desktop profile (990), M.VALT-T132 Delete Azure projects (980), M.VALT-T133 Overview describes local-only Vault (890), M.VALT-T134 BIBLE describes local-only Vault (880) |
| 700 | M.VALT-T161 Vault Desktop 1.0 released | The milestone's closing epic: defects closed, ecosystem checks on real files, polished, deployed, signed off | M.VALT-T162 Desktop defects closed (790), M.VALT-T163 Ecosystem checks read real files (780), M.VALT-T215 Polish and release Desktop 1.0 (690) |

The whole product, built and unbuilt, is in [`SPEC.md`](SPEC.md). After this milestone comes MS-93, "MindAttic.Vault
on nuget.org" (epic M.VALT-T195, priority 600), the finished product.

## 5. Out of scope (not before this milestone)
- **Publishing to nuget.org.** That is the next milestone, MS-93; the local feed serves consumers until then.

Permanent rejections (Azure profile and backends, `MindAttic.Vault.Dashboard`, a web settings surface, encrypted
export, User Secrets, open-ended sweeps) are on the spec's **Never in the product** list (`SPEC.md` §2.2).

## 6. Current verified state
- LAMP rollout finished and verified: M.VALT-T57 (2026-10-31, re-checked 2026-11-26 in `docs/lamp-migration.md`).
  All 24 manifests open their tab through `mindattic-vault://`.
- Ecosystem integration suite exists: `MindAttic.Vault.Ecosystem.Tests` (84a927f, M.VALT-T67).
- `run.ps1` runs on the shared deploy-lib menu and deploys Debug and Release (907fb2d, MAT-T299).
- Store hardening landed: cross-process locks and corrupt-file keeping for providers.json, tokens.json,
  key-assignments and settings (a4814ea, 0c3840d, 4592ccc, 525cda9).
- Package version 9.0.0 (d4fbcaf); Vault.Desktop.Wpf version 1.0.0.

## 7. Decision record
- 2026-11-27: charter drafted from the README, BIBLE, RFC 0003, lamp-migration.md and the open tickets. Legion
  vote: Approve, 8 of 9 (plurality quorum, 0.89). Dissent: one voter wanted the exhaustive bughunt (M.VALT-T104) kept; overruled because open-ended sweeps are out of scope and real bugs get their own tickets.
- Triage: 22 open (not counting the job ticket M.VALT-T128): done 6, duplicate 0, wont-do 14, kept 2 (M.VALT-T126, M.VALT-T13), 2 new tasks (M.VALT-T135, M.VALT-T136).
- 2026-11-30 — MAT-T360 consolidation: 33 open → done 0, superseded 14, wont-do 4, kept 15 (12 tree tickets plus the
  three regression fixes); spec: 44 built stories in five closed epics (M.VALT-T164..T194), MS-26 tasks 8, MS-93
  stories 2. New epic M.VALT-T161 (700) joins MS-26; the 21 auto-filed per-test failures became three fixes
  (M.VALT-T138, T142, T143). M.VALT-T128 (the reset's job ticket) is left to its owner.
- 2026-11-30 — MAT-T462 source-to-sea pass (MAT-T463): the documentation bucket M.VALT-T130 dissolved into
  M.VALT-T129 (now "Vault runs local-only"); M.VALT-T161 became the closing "Vault Desktop 1.0 released" epic with
  the missing polish-and-release feature M.VALT-T215; M.VALT-T200 (priority 1000) heads the milestone.
