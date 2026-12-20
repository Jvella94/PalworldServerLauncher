#!/usr/bin/env pwsh

<#
.SYNOPSIS
    Binary-search loose Palworld `.pak` mod families to find a launch-breaking file.

.DESCRIPTION
    Stops the server first if no server is already running, launches it repeatedly, and treats a server
    as successfully launched when its REST `/metrics` endpoint responds with valid data. Pak-family files (`.pak`, `.utoc`,
    `.ucas`) are grouped by base name. All groups are removed first and the server is tested. Each group
    is then added back one at a time. Successful groups stay loaded; the first failing group is left
    in the quarantine folder.

    This script never deletes a pak file. It requires PowerShell 7 on Windows.

.PARAMETER ServerRoot
    The launcher data folder or server install folder. Defaults to this repository's
    `src\PalServerLauncher\bin\Debug\net10.0-windows\win-x64\PalworldServerLauncher` data folder.

.PARAMETER ServerExecutable
    Dedicated-server executable. Defaults to
    `<ServerRoot>\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe`.

.PARAMETER PakDirectory
    Loose pak directory. Defaults to `<ServerRoot>\Pal\Content\Paks\~mods`.

.PARAMETER LaunchArguments
    Arguments passed to the dedicated server. Defaults to the launcher-friendly headless arguments.

.PARAMETER WaitSeconds
    Maximum seconds to wait for the REST API to respond after launch.

.PARAMETER RestHost
    REST API host. Defaults to `127.0.0.1`.

.PARAMETER RestApiPort
    REST API port override. By default it is read from `PalWorldSettings.ini`.

.PARAMETER AdminPassword
    REST API admin password override. By default it is read from `PalWorldSettings.ini`.

.PARAMETER QuarantineDirectory
    Where confirmed or moved suspect files are stored. It must be outside the Paks tree.
    Defaults to `<ServerRoot>\.pak-diagnostic-<timestamp>`.

.PARAMETER LogDirectory
    Directory for timestamped run logs and `last-run.log`. Defaults to
    `<Pak parent>\.pak-diagnostic-logs`.

.EXAMPLE
    pwsh -File scripts/find-broken-pak.ps1

.EXAMPLE
    pwsh -File scripts/find-broken-pak.ps1 -ServerRoot "C:\Servers\PalworldServerLauncher\PalServer" -WaitSeconds 90
#>

[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string] $ServerRoot,

    [string] $ServerExecutable,
    [string] $PakDirectory,
    [string] $LaunchArguments = "-useperfthreads -NoAsyncLoadingThread -UseMultithreadForDS -stdout -FullStdOutLogOutput -UTF8Output",

    [ValidateRange(5, 3600)]
    [int] $WaitSeconds = 60,

    [ValidateNotNullOrEmpty()]
    [string] $RestHost = "127.0.0.1",

    [ValidateRange(1, 65535)]
    [Nullable[int]] $RestApiPort,

    [string] $AdminPassword,

    [string] $QuarantineDirectory,

    [string] $LogDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Resolve-FullPath([string] $Path) {
    return [IO.Path]::GetFullPath($Path)
}

function Combine-Path([string] $Base, [string] $Child) {
    return [IO.Path]::GetFullPath([IO.Path]::Combine([string]$Base, [string]$Child))
}

function Test-PathUnder {
    param(
        [Parameter(Mandatory)]
        [string] $Path,
        [Parameter(Mandatory)]
        [string] $Parent
    )

    $pathFull = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $parentFull = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/')
    return $pathFull.StartsWith($parentFull + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Write-RunLog {
    param(
        [Parameter(Mandatory)]
        [string] $Message,
        [ConsoleColor] $Color = [ConsoleColor]::Gray
    )

    $line = "{0:yyyy-MM-dd HH:mm:ss.fff} {1}" -f (Get-Date), $Message
    Add-Content -LiteralPath $script:RunLogPath -Value $line -Encoding utf8
    if ($script:LastRunLogPath) {
        Copy-Item -LiteralPath $script:RunLogPath -Destination $script:LastRunLogPath -Force
    }
    Write-Host $Message -ForegroundColor $Color
}

function Move-PakGroup {
    param(
        [Parameter(Mandatory)]
        [object] $Group,
        [Parameter(Mandatory)]
        [string] $Destination
    )

    foreach ($file in $Group.Files) {
        $target = Join-Path $Destination $file.Name
        if (Test-Path -LiteralPath $target) {
            throw "Quarantine name collision: $target"
        }
        Move-Item -LiteralPath $file.FullName -Destination $target
        if ($script:RunLogPath) {
            Write-RunLog "REMOVED from pak directory: $($file.FullName) -> $target" Yellow
        }
    }
}

function Restore-PakGroup {
    param(
        [Parameter(Mandatory)]
        [object] $Group,
        [Parameter(Mandatory)]
        [string] $Source
    )

    foreach ($file in $Group.Files) {
        $sourceFile = Join-Path $Source $file.Name
        $targetFile = Join-Path $PakDirectory $file.Name
        if (Test-Path -LiteralPath $sourceFile) {
            Move-Item -LiteralPath $sourceFile -Destination $targetFile
            if ($script:RunLogPath) {
                Write-RunLog "RESTORED to pak directory: $sourceFile -> $targetFile" Cyan
            }
        }
    }
}

function Get-PakGroups {
    $allFiles = Get-ChildItem -LiteralPath $PakDirectory -File -ErrorAction Stop |
        Where-Object {
            $_.Extension.ToLowerInvariant() -in @('.pak', '.utoc', '.ucas')
        }

    $grouped = @{}
    foreach ($file in $allFiles) {
        $baseName = [IO.Path]::GetFileNameWithoutExtension($file.Name).ToLowerInvariant()
        if (-not $grouped.ContainsKey($baseName)) {
            $grouped[$baseName] = [System.Collections.Generic.List[object]]::new()
        }
        $grouped[$baseName].Add($file)
    }

    $groups = foreach ($entry in $grouped.GetEnumerator()) {
        [pscustomobject]@{
            BaseName = $entry.Key
            Files = @($entry.Value)
        }
    }

    return @($groups | Sort-Object BaseName)
}

function Get-IniOptionValue {
    param(
        [Parameter(Mandatory)]
        [string] $IniText,
        [Parameter(Mandatory)]
        [string] $Key
    )

    $lineMatch = [regex]::Match(
        $IniText,
        '(?im)^\s*OptionSettings\s*=.*$'
    )
    if (-not $lineMatch.Success) {
        return $null
    }

    $pattern = "(?i)(?:^|,)\s*" + [regex]::Escape($Key) + "\s*=\s*(?:" +
        '"(?<quoted>(?:\\\\.|[^""])*)"' +
        "|(?<plain>[^,\)]*))"
    $match = [regex]::Match($lineMatch.Value, $pattern)
    if (-not $match.Success) {
        return $null
    }

    $value = if ($match.Groups['quoted'].Success) {
        $match.Groups['quoted'].Value
    } else {
        $match.Groups['plain'].Value.Trim()
    }
    return $value.Replace('\\"', '"').Replace('\\\\', '\')
}

function Get-RestConfiguration {
    $settingsPath = Combine-Path (
        Combine-Path ([string]$ServerRoot) "Pal\Saved"
    ) "Config\WindowsServer\PalWorldSettings.ini"

    if (-not (Test-Path -LiteralPath $settingsPath -PathType Leaf)) {
        throw "PalWorldSettings.ini not found: $settingsPath"
    }

    $iniText = Get-Content -LiteralPath $settingsPath -Raw
    $enabledText = Get-IniOptionValue $iniText "RESTAPIEnabled"
    $portText = Get-IniOptionValue $iniText "RESTAPIPort"
    $passwordFromIni = Get-IniOptionValue $iniText "AdminPassword"

    $resolvedPassword = if (-not [string]::IsNullOrWhiteSpace($AdminPassword)) {
        $AdminPassword
    } else {
        $passwordFromIni
    }
    $resolvedPort = if ($null -ne $RestApiPort) {
        [int]$RestApiPort
    } elseif ($portText) {
        $parsedPort = 0
        if ([int]::TryParse($portText, [ref]$parsedPort)) {
            $parsedPort
        } else {
            8212
        }
    } else {
        8212
    }

    if (-not $enabledText -or -not $enabledText.Equals("True", [StringComparison]::OrdinalIgnoreCase)) {
        throw "REST API is disabled in $settingsPath. Enable RESTAPIEnabled=True before running this diagnostic."
    }
    if ([string]::IsNullOrWhiteSpace($resolvedPassword)) {
        throw "AdminPassword is missing or empty in $settingsPath."
    }

    return [pscustomobject]@{
        Port = $resolvedPort
        Password = $resolvedPassword
    }
}

function Stop-TestServer {
    param([Parameter(Mandatory)] [System.Diagnostics.Process] $Process)

    if (-not $Process.HasExited) {
        try {
            $Process.Kill($true)
        }
        catch [System.InvalidOperationException] {
            # It exited between the check and the kill.
        }
        catch [System.ComponentModel.Win32Exception] {
            # It exited or could not be killed.
        }
    }
    try {
        $Process.WaitForExit(10000) | Out-Null
    }
    catch {
    }
}

function Test-ServerLaunch {
    param([int] $Attempt)

    $rest = Get-RestConfiguration
    $basicToken = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("admin:$($rest.Password)"))
    $restUri = "http://$RestHost`:$($rest.Port)/v1/api/metrics"
    $deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $ServerExecutable
    $psi.WorkingDirectory = $ServerRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    foreach ($arg in $LaunchArguments -split ' (?=(?:[^"]|"[^"]*")*$)' |
        ForEach-Object { $_.Trim().Trim('"') } |
        Where-Object { $_ }) {
        $psi.ArgumentList.Add($arg)
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $psi

    try {
        if (-not $process.Start()) {
            throw "Failed to start $ServerExecutable"
        }

        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()

        while ([DateTime]::UtcNow -lt $deadline) {
            if ($process.HasExited) {
                $exitCode = $process.ExitCode
                $stdoutTask.Wait()
                $stderrTask.Wait()
                if ($stdoutTask.Result) { Write-Verbose $stdoutTask.Result }
                if ($stderrTask.Result) { Write-Verbose $stderrTask.Result }
                Write-RunLog "TEST attempt ${Attempt}: server exited with code $exitCode before REST became ready." Red
                return $false
            }

            try {
                $metrics = Invoke-RestMethod `
                    -Uri $restUri `
                    -Method Get `
                    -Headers @{ Authorization = "Basic $basicToken" } `
                    -TimeoutSec 5 `
                    -ErrorAction Stop

                if ($null -ne $metrics -and $null -ne $metrics.uptime) {
                    Write-RunLog "TEST attempt ${Attempt}: SUCCESS - REST API responded at $restUri." Green
                    Stop-TestServer $process
                    return $true
                }
            }
            catch {
                # The server is still booting or REST authentication/configuration is not ready.
            }

            Start-Sleep -Seconds 2
        }

        Write-RunLog "TEST attempt ${Attempt}: FAILURE - REST API did not respond within $WaitSeconds seconds." Red
        Stop-TestServer $process
        return $false
    }
    finally {
        $process.Dispose()
    }
}

if ($ServerRoot) {
    $ServerRoot = Resolve-FullPath $ServerRoot
}
else {
    $repositoryRoot = Resolve-FullPath (Combine-Path ([string]$PSScriptRoot) "..")
    $debugDataRoot = Combine-Path (
        Combine-Path ([string]$repositoryRoot) "src\PalServerLauncher\bin\Debug"
    ) "net10.0-windows\win-x64\PalworldServerLauncher"
    $ServerRoot = $debugDataRoot
}

$repositoryRoot = Resolve-FullPath (Combine-Path ([string]$PSScriptRoot) "..")
$debugDataRoot = Combine-Path (
    Combine-Path ([string]$repositoryRoot) "src\PalServerLauncher\bin\Debug"
) "net10.0-windows\win-x64\PalworldServerLauncher"
$debugServerRoot = Combine-Path ([string]$debugDataRoot) "PalServer"

if (-not (Test-Path -LiteralPath (Combine-Path ([string]$ServerRoot) "Pal") -PathType Container) -and
    -not (Test-Path -LiteralPath (Combine-Path ([string]$ServerRoot) "PalServer\Pal") -PathType Container) -and
    (Test-Path -LiteralPath (Combine-Path ([string]$debugServerRoot) "Pal") -PathType Container)) {
    $ServerRoot = $debugDataRoot
    Write-Host "The supplied server root was not found; using the project Debug build: $debugServerRoot" -ForegroundColor Cyan
}

$launcherConfigPath = Combine-Path ([string]$ServerRoot) "launcher.json"
if (-not (Test-Path -LiteralPath (Combine-Path ([string]$ServerRoot) "Pal") -PathType Container) -and
    (Test-Path -LiteralPath $launcherConfigPath -PathType Leaf)) {
    try {
        $launcherConfig = Get-Content -LiteralPath $launcherConfigPath -Raw | ConvertFrom-Json
        if (-not [string]::IsNullOrWhiteSpace($launcherConfig.ServerRoot)) {
            $configuredRoot = Resolve-FullPath $launcherConfig.ServerRoot
            if (Test-Path -LiteralPath (Combine-Path ([string]$configuredRoot) "Pal") -PathType Container) {
                $ServerRoot = $configuredRoot
            }
            elseif (Test-Path -LiteralPath (Combine-Path ([string]$configuredRoot) "PalServer\Pal") -PathType Container) {
                $ServerRoot = Combine-Path ([string]$configuredRoot) "PalServer"
            }
            elseif (Test-Path -LiteralPath (Combine-Path ([string]$configuredRoot) "PalworldDedicatedServer\Pal") -PathType Container) {
                $ServerRoot = Combine-Path ([string]$configuredRoot) "PalworldDedicatedServer"
            }
        }
    }
    catch {
        Write-Verbose "Could not read launcher.json: $($_.Exception.Message)"
    }
}

if (-not (Test-Path -LiteralPath (Combine-Path ([string]$ServerRoot) "Pal") -PathType Container)) {
    $serverCandidates = @(
        Combine-Path ([string]$ServerRoot) "PalServer",
        Combine-Path ([string]$ServerRoot) "PalworldDedicatedServer",
        Combine-Path ([string]$ServerRoot) "PalworldServerLauncher\PalServer",
        Combine-Path ([string]$ServerRoot) "PalworldServerLauncher\PalworldDedicatedServer"
    )

    foreach ($candidate in $serverCandidates) {
        if (Test-Path -LiteralPath (Combine-Path ([string]$candidate) "Pal") -PathType Container) {
            $ServerRoot = $candidate
            break
        }
    }
}
if (-not $ServerExecutable) {
    $ServerExecutable = Combine-Path ([string]$ServerRoot) "Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe"
}
if (-not $PakDirectory) {
    $PakDirectory = Combine-Path ([string]$ServerRoot) "Pal\Content\Paks\~mods"
}
$ServerExecutable = Resolve-FullPath $ServerExecutable
$PakDirectory = Resolve-FullPath $PakDirectory

if (-not $LogDirectory) {
    $LogDirectory = Combine-Path ([string]$ServerRoot) ".pak-diagnostic-logs"
}
$LogDirectory = Resolve-FullPath $LogDirectory
New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null
$runTimestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$script:RunLogPath = Combine-Path ([string]$LogDirectory) "find-broken-pak-$runTimestamp.log"
$script:LastRunLogPath = Combine-Path ([string]$LogDirectory) "last-run.log"
New-Item -ItemType File -Path $script:RunLogPath -Force | Out-Null
Copy-Item -LiteralPath $script:RunLogPath -Destination $script:LastRunLogPath -Force

if (-not (Test-Path -LiteralPath $ServerExecutable -PathType Leaf)) {
    $fallbackNames = [System.Collections.Generic.List[string]]::new()
    $fallbackNames.Add((Combine-Path ([string]$ServerRoot) "Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe"))
    $fallbackNames.Add((Combine-Path ([string]$ServerRoot) "PalServer\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe"))
    $fallbackNames.Add((Combine-Path ([string]$ServerRoot) "PalworldDedicatedServer\Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe"))
    $fallbackNames = @($fallbackNames | Select-Object -Unique)

    $foundExecutable = $fallbackNames |
        Select-Object -Unique |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1

    if ($foundExecutable) {
        $ServerExecutable = Resolve-FullPath $foundExecutable
    }
    else {
        throw @"
Server executable not found.
ServerRoot resolved to: $ServerRoot
Searched:
  $ServerExecutable
  $($fallbackNames -join "`n  ")
Pass -ServerExecutable with the full path to PalServer-Win64-Shipping-Cmd.exe.
"@
    }
}
if (-not (Test-Path -LiteralPath $PakDirectory -PathType Container)) {
    throw "Pak directory not found: $PakDirectory"
}

$running = Get-Process -Name 'PalServer-Win64-Shipping-Cmd' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($ServerRoot, [StringComparison]::OrdinalIgnoreCase) }
if ($running) {
    throw "The server is already running (PID(s): $($running.Id -join ', ')). Stop it before running this diagnostic."
}

if (-not $QuarantineDirectory) {
    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $QuarantineDirectory = Combine-Path ([string]$ServerRoot) ".pak-diagnostic-$timestamp"
}
$QuarantineDirectory = Resolve-FullPath $QuarantineDirectory
$paksRoot = Combine-Path ([string]$ServerRoot) "Pal\Content\Paks"
if ($QuarantineDirectory.Equals($paksRoot, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-PathUnder -Path $QuarantineDirectory -Parent $paksRoot)) {
    throw "QuarantineDirectory must be outside the Paks tree: $paksRoot"
}
$attempt = 0
$groups = Get-PakGroups
$leaveConfirmedQuarantined = $false
$confirmedCulpritDir = $null

if ($groups.Count -eq 0) {
    Write-RunLog "No loose `.pak`, `.utoc`, or `.ucas` files found in $PakDirectory." Yellow
    exit 0
}

Write-RunLog "RUN START - ServerRoot=$ServerRoot; ServerExecutable=$ServerExecutable; PakDirectory=$PakDirectory; WaitSeconds=$WaitSeconds" Gray
Write-RunLog "Candidate pak-family groups: $($groups.Count)" Gray
foreach ($group in $groups) {
    Write-RunLog ("CANDIDATE group=$($group.BaseName) files=" + (($group.Files | ForEach-Object { $_.Name }) -join ', ')) DarkGray
}

New-Item -ItemType Directory -Path $QuarantineDirectory -Force | Out-Null

try {
    $attempt++
    $cleanDir = Join-Path $QuarantineDirectory "all-removed"
    New-Item -ItemType Directory -Path $cleanDir -Force | Out-Null

    foreach ($group in $groups) {
        Move-PakGroup -Group $group -Destination $cleanDir
    }
    Write-RunLog "TEST setup: removed all $($groups.Count) pak-family groups for the clean launch test." Cyan

    $cleanLaunch = Test-ServerLaunch $attempt
    if (-not $cleanLaunch) {
        foreach ($group in $groups) {
            Restore-PakGroup -Group $group -Source $cleanDir
        }
        Remove-Item -LiteralPath $cleanDir -Recurse -Force -ErrorAction SilentlyContinue
        Write-RunLog "FINAL: Server did not start with every loose pak-family group removed; the issue is not identified as a loose pak." Red
        exit 2
    }

    Write-RunLog "TEST baseline: SUCCESS - server REST API responded with every loose pak-family group removed." Green
    $culprit = $null
    $culpritDir = Join-Path $QuarantineDirectory "confirmed"
    New-Item -ItemType Directory -Path $culpritDir -Force | Out-Null

    foreach ($group in $groups) {
        $attempt++
        Restore-PakGroup -Group $group -Source $cleanDir
        Write-RunLog "ADD: Testing pak-family group '$($group.BaseName)' with files: $(($group.Files | ForEach-Object { $_.Name }) -join ', ')." Cyan

        $result = Test-ServerLaunch $attempt
        if (-not $result) {
            $culprit = $group
            $leaveConfirmedQuarantined = $false
            Move-PakGroup -Group $group -Destination $culpritDir
            $leaveConfirmedQuarantined = $true
            $confirmedCulpritDir = $culpritDir
            Write-RunLog "FINAL: First failing group='$($group.BaseName)'; its files are quarantined outside Paks." Yellow
            Write-RunLog "FINAL: Culprit files: $(($group.Files | ForEach-Object { $_.Name }) -join ', ')." Yellow
            break
        }

        Write-RunLog "KEEP: Pak-family group '$($group.BaseName)' loads successfully." Green
    }

    if ($null -eq $culprit) {
        Write-RunLog "FINAL: Every loose pak-family group loaded successfully one at a time; no culprit found." Green
    }
}
finally {
    # Restore every pak-family file that is still under any diagnostic quarantine.
    foreach ($file in Get-ChildItem -LiteralPath $QuarantineDirectory -File -Recurse -ErrorAction SilentlyContinue) {
        if ($leaveConfirmedQuarantined -and $confirmedCulpritDir -and
            $file.FullName.StartsWith($confirmedCulpritDir, [StringComparison]::OrdinalIgnoreCase)) {
            continue
        }
        $relative = [IO.Path]::GetRelativePath($QuarantineDirectory, $file.FullName)
        $targetName = Split-Path -Leaf $relative
        $target = Join-Path $PakDirectory $targetName
        if (-not (Test-Path -LiteralPath $target)) {
            Move-Item -LiteralPath $file.FullName -Destination $target
        }
    }

    if (Test-Path -LiteralPath $QuarantineDirectory) {
        Get-ChildItem -LiteralPath $QuarantineDirectory -Directory -Recurse -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            ForEach-Object {
                if (-not (Get-ChildItem -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue)) {
                    Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue
                }
            }
    }
}
