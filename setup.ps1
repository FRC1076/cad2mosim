<#
.SYNOPSIS
    Set up a Windows computer to bring cad2ascope robots into MoSim Builder.

.DESCRIPTION
    Installs, for your Windows account only (no administrator needed):
      - git (Git for Windows, through winget, "user" scope)
      - uv (Astral's official installer)
      - the Unity CLI (Unity's official installer)
      - Unity Editor 2023.2.22f1, the version MoSimBuilder uses
    Then it clones MoSimBuilder and cad2mosim and copies cad2mosim's Unity scripts into MoSimBuilder.

    Safe to run again: anything already there is skipped, and the summary at the end says what was done and
    what was skipped. It never deletes anything and never updates a folder that is already there.

    If a step needs an administrator, the script stops and tells you to ask a mentor. It never asks Windows
    for administrator rights itself.

.PARAMETER Root
    Folder that holds the MoSimBuilder and cad2mosim folders. Default: the folder this script's cad2mosim
    checkout is in, or $HOME\GitHub when you run the script on its own.

.PARAMETER EditorDir
    Where Unity Editors go when Unity's own install folder isn't one you can write to.
    Default: $env:LOCALAPPDATA\Unity\Editors

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\setup.ps1
#>
# SPDX-License-Identifier: GPL-3.0-or-later
# Write-Host is on purpose: a student watches this run in a console, and the colors mark done/skipped/stopped.
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSAvoidUsingWriteHost', '',
    Justification = 'Interactive console script; colored status lines for students.')]
[CmdletBinding()]
param(
    [string]$Root,
    [string]$EditorDir = (Join-Path $env:LOCALAPPDATA 'Unity\Editors')
)

# Native programs (git, unity, winget) report through exit codes, which this script checks itself.
# 'Stop' would also turn their ordinary stderr chatter into errors in Windows PowerShell 5.1.
$ErrorActionPreference = 'Continue'

$UnityVersion = '2023.2.22f1'
$MosimUrl = 'https://github.com/masonmm3/MoSimBuilder.git'
$MosimBranch = 'Stable'
$MosimLocalBranch = 'cad2mosim-local'
$Cad2mosimUrl = 'https://github.com/FRC1076/cad2mosim.git'

$script:Done = New-Object System.Collections.Generic.List[string]
$script:Skipped = New-Object System.Collections.Generic.List[string]

function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }
function Add-Done([string]$Text) { $script:Done.Add($Text); Write-Host "   done: $Text" -ForegroundColor Green }
function Add-Skipped([string]$Text) { $script:Skipped.Add($Text); Write-Host "   skipped: $Text" -ForegroundColor DarkGray }

function Write-Summary {
    Write-Host ''
    Write-Host '== Summary' -ForegroundColor Cyan
    foreach ($d in $script:Done) { Write-Host "   done:    $d" -ForegroundColor Green }
    foreach ($s in $script:Skipped) { Write-Host "   skipped: $s" -ForegroundColor DarkGray }
}

function Exit-Setup([string]$Text) {
    Write-Host ''
    Write-Host "STOPPED: $Text" -ForegroundColor Red
    Write-Summary
    Write-Host ''
    Write-Host 'Nothing was undone. Fix the problem above and run this script again: it picks up where it stopped.'
    exit 1
}

function Exit-AskMentor([string]$Text) {
    Exit-Setup "$Text`n   This step needs an administrator. Ask a mentor to do it, then run this script again."
}

# Re-read PATH from the registry so programs installed a moment ago are found in this window.
function Sync-SessionPath {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

function Test-Command([string]$Name) { [bool](Get-Command $Name -ErrorAction SilentlyContinue) }

# Run the Unity CLI with --format json and return the parsed envelope (stdout only; stderr is for people).
function Invoke-UnityJson([string[]]$UnityArgs) {
    $out = & unity @UnityArgs --format json 2>$null
    $code = $LASTEXITCODE
    $json = $null
    if ($out) { try { $json = ($out -join "`n") | ConvertFrom-Json } catch { $json = $null } }
    return [pscustomobject]@{ ExitCode = $code; Json = $json }
}

function Test-Writable([string]$Dir) {
    try {
        New-Item -ItemType Directory -Force -Path $Dir -ErrorAction Stop | Out-Null
        $probe = Join-Path $Dir '.cad2mosim-write-test'
        Set-Content -Path $probe -Value 'test' -ErrorAction Stop
        Remove-Item -Path $probe -ErrorAction SilentlyContinue
        return $true
    } catch {
        return $false
    }
}

function Test-GitCheckout([string]$Dir) {
    if (-not (Test-Path (Join-Path $Dir '.git'))) { return $false }
    & git -C $Dir rev-parse --is-inside-work-tree 2>$null | Out-Null
    return ($LASTEXITCODE -eq 0)
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'Checking this computer'

if ($env:OS -ne 'Windows_NT') {
    Exit-Setup 'This script is for Windows. On a Mac, follow "Try it" in README.md.'
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if ($principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Exit-Setup ('This window is running "as Administrator". Everything here installs for your own account, so it ' +
        'must run in a normal window. Close this one, open PowerShell from the Start menu (not "Run as ' +
        'administrator"), and run the script again.')
}

$inCheckout = Test-Path (Join-Path $PSScriptRoot 'tools\install_into_mosim.py')
if (-not $Root) {
    if ($inCheckout) { $Root = Split-Path $PSScriptRoot -Parent } else { $Root = Join-Path $HOME 'GitHub' }
}
$Cad2mosimDir = if ($inCheckout) { $PSScriptRoot } else { Join-Path $Root 'cad2mosim' }
$MosimDir = Join-Path $Root 'MoSimBuilder'
Write-Host "   MoSimBuilder goes in: $MosimDir"
Write-Host "   cad2mosim is in:      $Cad2mosimDir"

$drive = Get-PSDrive -Name (Split-Path $EditorDir -Qualifier).TrimEnd(':') -ErrorAction SilentlyContinue
if ($drive -and $drive.Free -lt 20GB) {
    $warning = ('   warning: drive {0}: has {1:N1} GB free. The Unity Editor download alone is about 3.3 GB, and ' +
        'MoSimBuilder''s first import fills several more. Free up space if a step below runs out.') -f
        $drive.Name, ($drive.Free / 1GB)
    Write-Host $warning -ForegroundColor Yellow
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'git'

if (Test-Command git) {
    Add-Skipped "git is already installed ($((& git --version) -join ' '))"
} else {
    if (-not (Test-Command winget)) {
        Exit-AskMentor ('git isn''t installed, and winget (Microsoft''s "App Installer") isn''t on this computer ' +
            'to install it with.')
    }
    Write-Host '   Installing Git for Windows for your account only. winget may ask you to agree to its terms: type Y.'
    & winget install --id Git.Git --exact --source winget --scope user --silent
    Sync-SessionPath
    if (-not (Test-Command git)) {
        Exit-AskMentor ('winget couldn''t install git for your account (exit code ' + $LASTEXITCODE + '). ' +
            'Show a mentor the messages above.')
    }
    Add-Done "installed git ($((& git --version) -join ' '))"
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'uv'

if (-not (Test-Command uv)) { Sync-SessionPath }
if (Test-Command uv) {
    Add-Skipped "uv is already installed ($((& uv --version) -join ' '))"
} else {
    # Astral's documented Windows install line, run in its own PowerShell so it can't change this script.
    & powershell -NoProfile -ExecutionPolicy ByPass -Command 'irm https://astral.sh/uv/install.ps1 | iex'
    Sync-SessionPath
    if (-not (Test-Command uv)) {
        Exit-Setup 'The uv installer didn''t finish. Check your internet connection and the messages above.'
    }
    Add-Done "installed uv ($((& uv --version) -join ' '))"
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'Unity CLI'

if (-not (Test-Command unity)) { Sync-SessionPath }
if (Test-Command unity) {
    Add-Skipped "the Unity CLI is already installed ($((& unity --version) -join ' '))"
} else {
    # The line Unity's CLI guide gives for Windows (`unity skill show`). It installs to
    # %LOCALAPPDATA%\Unity\bin and adds that folder to your own PATH.
    & powershell -NoProfile -ExecutionPolicy ByPass -Command 'irm https://unity.com/install.ps1 | iex'
    Sync-SessionPath
    if (-not (Test-Command unity)) {
        Exit-Setup 'The Unity CLI installer didn''t finish. Check your internet connection and the messages above.'
    }
    Add-Done "installed the Unity CLI ($((& unity --version) -join ' '))"
}

# ---------------------------------------------------------------------------------------------------------
Write-Step "Unity Editor $UnityVersion"

$editor = Invoke-UnityJson @('editors', 'path', $UnityVersion)
if ($editor.ExitCode -eq 0 -and $editor.Json -and $editor.Json.data.path) {
    Add-Skipped "Unity $UnityVersion is already installed ($($editor.Json.data.path))"
} else {
    $installPath = Invoke-UnityJson @('install-path', '--get')
    $current = $null
    if ($installPath.Json) { $current = $installPath.Json.data.path }
    if (-not $current -or -not (Test-Writable $current)) {
        Write-Host "   Unity's install folder ($current) isn't one your account can write to."
        & unity install-path --set $EditorDir
        if ($LASTEXITCODE -ne 0) { Exit-Setup "Couldn't point Unity's install folder at $EditorDir." }
        Add-Done "set Unity's Editor install folder to $EditorDir"
    }
    Write-Host '   Downloading and installing the Editor (about 3.3 GB). This takes a while.'
    # --no-elevate: don't start Unity's elevated install helper. For a standard account the Editor's own
    # installer runs without administrator rights (Unity CLI reference, editors-install.md).
    & unity install $UnityVersion --no-elevate --yes
    $code = $LASTEXITCODE
    $editor = Invoke-UnityJson @('editors', 'path', $UnityVersion)
    if ($code -ne 0 -or $editor.ExitCode -ne 0) {
        Exit-AskMentor ("Unity $UnityVersion didn't install (exit code $code). If the messages above mention " +
            'administrator rights, a UAC prompt, or something an admin must finish, that is the reason.')
    }
    Add-Done "installed Unity $UnityVersion ($($editor.Json.data.path))"
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'Unity Editor Software Terms'

# The Editor asks for these the first time it opens. Accepting is your choice: this shows you the terms and
# asks. If they're already accepted, it says so and asks nothing.
& unity terms accept $UnityVersion
if ($LASTEXITCODE -eq 0) {
    Add-Done "checked the Unity Editor Software Terms for $UnityVersion"
} else {
    Add-Skipped 'the Unity Editor Software Terms are not accepted yet: the Editor will ask when it first opens'
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'cad2mosim'

if ($inCheckout) {
    Add-Skipped "cad2mosim is already here ($Cad2mosimDir), left as it is"
} elseif (Test-GitCheckout $Cad2mosimDir) {
    Add-Skipped "cad2mosim is already cloned ($Cad2mosimDir), left as it is"
} elseif (Test-Path $Cad2mosimDir) {
    Exit-Setup ("$Cad2mosimDir already exists but isn't a git checkout. Rename or move that folder, or run " +
        'the script with -Root pointing somewhere else.')
} else {
    New-Item -ItemType Directory -Force -Path $Root | Out-Null
    & git clone $Cad2mosimUrl $Cad2mosimDir
    if ($LASTEXITCODE -ne 0) { Exit-Setup "Couldn't clone $Cad2mosimUrl. Check your internet connection." }
    Add-Done "cloned cad2mosim into $Cad2mosimDir"
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'MoSimBuilder'

if (Test-GitCheckout $MosimDir) {
    Add-Skipped "MoSimBuilder is already cloned ($MosimDir), left as it is (not updated)"
} elseif (Test-Path $MosimDir) {
    Exit-Setup ("$MosimDir already exists but isn't a git checkout. Rename or move that folder, or run the " +
        'script with -Root pointing somewhere else.')
} else {
    New-Item -ItemType Directory -Force -Path $Root | Out-Null
    & git clone --branch $MosimBranch $MosimUrl $MosimDir
    if ($LASTEXITCODE -ne 0) { Exit-Setup "Couldn't clone $MosimUrl. Check your internet connection." }
    # Our scripts and robots go on a local branch, so the upstream branch stays as it came.
    & git -C $MosimDir switch -c $MosimLocalBranch
    Add-Done "cloned MoSimBuilder ($MosimBranch) into $MosimDir, on local branch $MosimLocalBranch"
}

$versionFile = Join-Path $MosimDir 'ProjectSettings\ProjectVersion.txt'
$projectVersion = $null
if (Test-Path $versionFile) {
    $line = Select-String -Path $versionFile -Pattern '^m_EditorVersion:\s*(\S+)' | Select-Object -First 1
    if ($line) { $projectVersion = $line.Matches[0].Groups[1].Value }
}
if ($projectVersion -ne $UnityVersion) {
    Exit-Setup ("MoSimBuilder now asks for Unity $projectVersion, but cad2mosim is set up for $UnityVersion. " +
        'Don''t open it in another version (that upgrades the project). Tell a mentor so cad2mosim can be updated.')
}

# ---------------------------------------------------------------------------------------------------------
Write-Step 'cad2mosim scripts in MoSimBuilder'

# Always copy: it is quick, and it brings MoSimBuilder up to date with this cad2mosim checkout.
& uv run (Join-Path $Cad2mosimDir 'tools\install_into_mosim.py') $MosimDir
if ($LASTEXITCODE -ne 0) { Exit-Setup 'Copying the cad2mosim scripts into MoSimBuilder failed. See the messages above.' }
Add-Done "copied cad2mosim's Unity scripts into $MosimDir\Assets\cad2mosim"

# ---------------------------------------------------------------------------------------------------------
Write-Summary

Write-Host ''
Write-Host '== Next steps' -ForegroundColor Cyan
Write-Host @"
   1. Sign in to Unity and turn on a free Personal license (only once per computer). In this window:
        unity auth login
        unity license activate --personal --accept-eula
      The second line accepts the Unity Personal license terms for you: read them first if you haven't.
   2. Open MoSimBuilder in the Editor. The first time, the import takes a long time:
        unity open "$MosimDir"
   3. In the Editor, use the menu cad2mosim > Build Robot From Folder... and pick your converted robot folder.
      README.md ("Try it") has the whole path, from a cad2ascope robot folder to pressing Play.

   If a new window says "unity" or "git" isn't recognized, close it and open a new PowerShell window.
"@
