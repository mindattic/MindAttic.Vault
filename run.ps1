#Requires -Version 5.1
<#
.SYNOPSIS
    MindAttic.Vault's run menu: 1) Redeploy  2) Run Debug  3) Run Release  (the MindAttic standard, MAT-T279).

.DESCRIPTION
    A thin wrapper over the shared deploy-lib.ps1 (Invoke-AppRun, MAT-T299). run.bat beside it (written by
    deploy-lib.ps1's Write-RunBat) opens the same menu on a double-click.
      1) Redeploy     builds Vault.Desktop.Wpf Release (self-contained single-file win-x64) flat into
                      <Release folder>\MindAttic.Vault (R:\Apps\MindAttic.Vault, MAT-T550); Debug isn't deployed
      2) Run Debug    the repo's Debug build in this console; extra arguments pass through
      3) Run Release  the deployed MindAttic.Vault.Desktop.Wpf.exe, started the way a double-click would start it
    Picks combine: 13 is Deploy & Run.

    Vault's own differences, in the override block below:
      - Plan names the Desktop.Wpf project; the repo's other exes aren't deployed.
      - PostBuild, after the Release build, registers the per-user mindattic-vault:// protocol handler (HKCU only)
        for the deployed exe in the Release folder (VaultDesktopContract.DefaultExePath, where VaultSettings.Open finds
        it; no second copy, MAT-T550), and points the user's MINDATTIC_VAULT_DESKTOP_EXE at it so apps on older Vault
        packages, which look in %LOCALAPPDATA%\MindAttic\Vault.Desktop, find it too.

    Callers from before the shared menu: -Launch means -Redeploy -RunRelease.

.EXAMPLE
    .\run.ps1                    the menu
    .\run.ps1 -Redeploy          build and deploy Release, register the protocol for it
    .\run.ps1 -Redeploy -RunRelease -DryRun
#>
param(
    [switch]$Redeploy,
    [switch]$RunDebug,
    [switch]$RunRelease,
    [switch]$DryRun,
    [switch]$Launch,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$AppArgs = @()
)
$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot
$Override = @{
    Exe       = 'MindAttic.Vault.Desktop.Wpf.exe'
    Plan      = @{ Kind = 'dotnet'; Projects = @("$repoRoot\MindAttic.Vault.Desktop.Wpf\MindAttic.Vault.Desktop.Wpf.csproj") }
    PostBuild = {
        param($Config, $Out)
        if ($Config -ne 'Release') { return }
        $exe = Join-Path $Out 'MindAttic.Vault.Desktop.Wpf.exe'
        $current = [Environment]::GetEnvironmentVariable('MINDATTIC_VAULT_DESKTOP_EXE', 'User')
        if (-not $current -or -not (Test-Path -LiteralPath $current) -or $current -like "$env:LOCALAPPDATA\MindAttic\Vault.Desktop\*") {
            [Environment]::SetEnvironmentVariable('MINDATTIC_VAULT_DESKTOP_EXE', $exe, 'User')
            Write-Host "  MINDATTIC_VAULT_DESKTOP_EXE = $exe (for apps on Vault packages that look in %LOCALAPPDATA%)" -ForegroundColor DarkGray
        }
        $p = Start-Process -FilePath $exe -ArgumentList '--register-protocol' -Wait -PassThru -WindowStyle Hidden
        if ($p.ExitCode -ne 0) { Write-Warning "Protocol registration returned $($p.ExitCode)" } else { Write-Host '  Registered mindattic-vault:// for this user' -ForegroundColor DarkGray }
    }
}

function Find-DeployLib {
    if ($env:MINDATTIC_DEPLOY_LIB -and (Test-Path -LiteralPath $env:MINDATTIC_DEPLOY_LIB)) { return $env:MINDATTIC_DEPLOY_LIB }
    $roots = @()
    $d = $PSScriptRoot
    while ($d) { $roots += $d; $d = Split-Path -Parent $d }
    $roots += 'D:\Projects\MindAttic'
    foreach ($r in $roots) {
        foreach ($rel in 'MindAttic.Agency\shared\deploy-lib.ps1', 'mindattic-agent-standard\shared\deploy-lib.ps1') {
            $p = Join-Path $r $rel
            if (Test-Path -LiteralPath $p) { return $p }
        }
    }
    throw 'deploy-lib.ps1 not found: clone MindAttic.Agency beside this repo, or set MINDATTIC_DEPLOY_LIB to its path.'
}

. (Find-DeployLib)
Invoke-AppRun -Repo $PSScriptRoot -Redeploy:($Redeploy -or $Launch) -RunDebug:$RunDebug -RunRelease:($RunRelease -or $Launch) `
    -DryRun:$DryRun -AppArgs $AppArgs -Override $Override
