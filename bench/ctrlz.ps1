# Ctrl-Z - workshop PC (Windows side)
#
# Everything specific to Windows for the /ctrlz skill: checks, preparation of the
# dedicated WSL distribution, USB docks (usbipd-win), Windows drives. Prints ONE JSON
# line on standard output; exit code 0 on success, 1 otherwise (field "error").
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File ctrlz.ps1 <command> [-BusId <id>] [-Lang fr|en]
#
#   check     Windows automount, WSL, virtualization, distribution, usbipd, version of the guard-rails
#   setup     creates the CtrlZ distribution if missing, runs setup-wsl.sh in it
#   devices   USB devices seen by usbipd
#   attach    hands a dock to CtrlZ (it must have been shared once by an administrator)
#   detach    gives it back to Windows
#   drives    Windows drives with a letter (possible destinations)
#
# Never changes Windows automount, never runs `usbipd bind` (admin: the command is
# returned for the user), never touches any other WSL distribution.

param(
    [Parameter(Position = 0)][string]$Command,
    [string]$BusId,
    [ValidateSet('', 'fr', 'en')][string]$Lang = '',
    [switch]$NoRun
)

$Distro = 'CtrlZ'
$RepoUrl = 'https://github.com/Miinja/ctrl-z.git'
$WorkDir = Join-Path $env:USERPROFILE 'Ctrl-Z'

# --- Pure functions (tested by ctrlz.tests.ps1) ------------------------------------

function Test-AutoMountOff([object]$value) {
    return ($null -ne $value) -and ([int]$value -eq 1)
}

# usbipd-win 4+ `usbipd state`: shared = has a PersistedGuid, attached = has a client.
function ConvertFrom-UsbipdState([string]$json) {
    $state = $json | ConvertFrom-Json
    foreach ($d in $state.Devices) {
        if (-not $d.BusId) { continue }  # shared earlier but not plugged in now
        [pscustomobject]@{
            busid       = [string]$d.BusId
            description = [string]$d.Description
            shared      = [bool]$d.PersistedGuid
            attached    = [bool]$d.ClientIPAddress
        }
    }
}

# Output of a failed WSL command that means the processor's virtualization, or the
# Windows feature "Virtual Machine Platform", is off (wsl --status still succeeds then).
function Test-VirtualizationError([string]$text) {
    return $text -match 'HCS_E_HYPERV_NOT_INSTALLED|0x80370102|enablevirtualization|Virtual Machine Platform|Plateforme de machine virtuelle|Plateforme d.ordinateur virtuel'
}

function Test-SettingsOutdated([string]$installed, [string]$repo) {
    if (-not $repo) { return $false }
    return $installed -ne $repo
}

# `bash -c` argument that runs $script: sent base64-encoded, so neither Windows quoting
# nor CRLF line endings can alter it; written to a file and run with stdin from
# /dev/null, so no child (apt, debconf, git) can swallow it; keeps its exit code.
function Get-BashRunner([string]$script) {
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($script -replace "`r", '')))
    return "f=`$(mktemp) && echo $b64 | base64 -d > `$f && bash `$f </dev/null; rc=`$?; rm -f `$f; exit `$rc"
}

if ($NoRun) { return }

# UTF-8 without BOM: Claude Code reads UTF-8 (accents in messages), and native output
# (usbipd, wsl with WSL_UTF8) is decoded as UTF-8 too.
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false

# --- Output --------------------------------------------------------------------------

if (-not $Lang) {
    $Lang = 'en'
    if ((Get-UICulture).TwoLetterISOLanguageName -eq 'fr') { $Lang = 'fr' }
    $langFile = Join-Path $WorkDir 'lang.txt'
    if (Test-Path $langFile) {
        $v = "$(Get-Content $langFile -TotalCount 1)"
        if (@('fr', 'en') -contains $v.Trim()) { $Lang = $v.Trim() }
    }
}
function T([string]$fr, [string]$en) { if ($Lang -eq 'fr') { return $fr } else { return $en } }

function Write-Json($obj) {
    [Console]::Out.WriteLine(($obj | ConvertTo-Json -Compress -Depth 5))
}
function Exit-Ok($obj) { Write-Json $obj; exit 0 }
function Exit-Error([string]$fr, [string]$en, [hashtable]$extra) {
    $o = @{ error = (T $fr $en) }
    if ($extra) { foreach ($k in $extra.Keys) { $o[$k] = $extra[$k] } }
    Write-Json $o
    exit 1
}
# Last lines of a native command's output, for the error message.
function Get-Tail($lines) { return ((@($lines) | Select-Object -Last 15) -join "`n") }

# --- WSL and usbipd helpers ----------------------------------------------------------

$env:WSL_UTF8 = '1'  # wsl.exe prints UTF-16 otherwise

function Test-Wsl {
    if (-not (Get-Command wsl.exe -ErrorAction SilentlyContinue)) { return $false }
    & wsl.exe --status *> $null
    return $LASTEXITCODE -eq 0
}
function Test-Distro {
    $names = & wsl.exe --list --quiet 2>$null
    foreach ($n in @($names)) { if ((([string]$n) -replace "`0", '').Trim() -eq $Distro) { return $true } }
    return $false
}
# Hint only (cheap): a running hypervisor means virtualization works; `setup` reads the
# real WSL error (Test-VirtualizationError).
function Test-Hypervisor {
    try { return [bool](Get-CimInstance Win32_ComputerSystem -ErrorAction Stop).HypervisorPresent } catch { return $true }
}
function Exit-IfVirtualizationOff($out) {
    $text = Get-Tail $out
    if (Test-VirtualizationError $text) {
        Exit-Error 'Virtualisation desactivee : WSL 2 ne peut pas demarrer. Activer la virtualisation du processeur dans le BIOS/UEFI (Intel VT-x, ou AMD-V / SVM), puis la fonctionnalite Windows "Plateforme de machine virtuelle", redemarrer et recommencer.' `
                   'Virtualization is off: WSL 2 cannot start. Turn on the processor''s virtualization in the BIOS/UEFI (Intel VT-x, or AMD-V / SVM), then the Windows feature "Virtual Machine Platform", restart and try again.' `
                   @{ detail = $text; virtualization = $false }
    }
}
function Test-Usbipd { return [bool](Get-Command usbipd -ErrorAction SilentlyContinue) }

# Runs a bash script as root in CtrlZ (see Get-BashRunner).
function Invoke-InDistro([string]$script) {
    return & wsl.exe -d $Distro -u root --exec bash -c (Get-BashRunner $script) 2>&1
}

function Get-UsbDevices {
    if (-not (Test-Usbipd)) {
        Exit-Error 'usbipd-win absent : installer usbipd-win 4 ou plus (winget install usbipd).' `
                   'usbipd-win missing: install usbipd-win 4 or later (winget install usbipd).' $null
    }
    $json = (& usbipd state) -join "`n"
    if ($LASTEXITCODE -ne 0) {
        Exit-Error "usbipd state a echoue : $json" "usbipd state failed: $json" $null
    }
    return @(ConvertFrom-UsbipdState $json)
}

function Get-Device([string]$id) {
    if (-not $id) { Exit-Error 'Indiquer -BusId (voir la commande devices).' 'Give -BusId (see the devices command).' $null }
    $d = Get-UsbDevices | Where-Object { $_.busid -eq $id } | Select-Object -First 1
    if (-not $d) { Exit-Error "Aucun appareil USB $id branche." "No USB device $id plugged in." $null }
    return $d
}

function Read-FirstLine([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return '' }
    return "$(Get-Content -LiteralPath $path -TotalCount 1)".Trim()
}

# --- Commands ------------------------------------------------------------------------

try {
    switch ($Command) {
        'check' {
            $mount = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\mountmgr' -Name NoAutoMount -ErrorAction SilentlyContinue
            $noAuto = $null
            if ($mount) { $noAuto = $mount.NoAutoMount }
            $wsl = Test-Wsl
            $distro = $wsl -and (Test-Distro)
            $installed = Read-FirstLine (Join-Path $WorkDir 'settings-version')
            $repo = ''
            if ($distro) { $repo = Read-FirstLine "\\wsl.localhost\$Distro\opt\ctrl-z\repo\bench\workspace\settings-version" }
            Exit-Ok ([ordered]@{
                automount_off         = Test-AutoMountOff $noAuto
                wsl                   = $wsl
                virtualization        = Test-Hypervisor
                distro                = $distro
                usbipd                = Test-Usbipd
                settings_version      = $installed
                repo_settings_version = $repo
                settings_outdated     = Test-SettingsOutdated $installed $repo
            })
        }
        'setup' {
            if (-not (Test-Wsl)) {
                Exit-Error 'WSL absent : lancer "wsl --install" en administrateur, redemarrer, puis recommencer.' `
                           'WSL missing: run "wsl --install" as administrator, restart, then try again.' `
                           @{ admin_command = 'wsl --install --no-distribution' }
            }
            if (-not (Test-Distro)) {
                $out = & wsl.exe --install Debian --name $Distro --no-launch 2>&1
                if ($LASTEXITCODE -ne 0 -or -not (Test-Distro)) {
                    Exit-IfVirtualizationOff $out
                    Exit-Error "Creation de la distribution $Distro impossible. WSL 2.4 ou plus est necessaire (option --name) : lancer cette commande en administrateur, puis recommencer." `
                               "Could not create the $Distro distribution. WSL 2.4 or later is needed (--name option): run this command as administrator, then try again." `
                               @{ detail = (Get-Tail $out); admin_command = 'wsl --update' }
                }
            }
            # setup-wsl.sh next to this script (repository checkout); otherwise (copy in
            # the work folder) the one of the repository, cloned first if needed.
            $local = Join-Path $PSScriptRoot 'setup-wsl.sh'
            if (Test-Path -LiteralPath $local) {
                $script = [IO.File]::ReadAllText($local)
            } else {
                $script = "set -e`n[ -d /opt/ctrl-z/repo/.git ] || { apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y git && git clone $RepoUrl /opt/ctrl-z/repo; }`ngit -C /opt/ctrl-z/repo pull --ff-only`nbash /opt/ctrl-z/repo/bench/setup-wsl.sh`n"
            }
            $out = Invoke-InDistro $script
            if ($LASTEXITCODE -ne 0) {
                Exit-IfVirtualizationOff $out
                Exit-Error "La preparation de $Distro a echoue." "Preparing $Distro failed." @{ detail = (Get-Tail $out) }
            }
            Exit-Ok @{ ok = $true }
        }
        'devices' {
            Exit-Ok @{ devices = @(Get-UsbDevices) }
        }
        'attach' {
            $d = Get-Device $BusId
            if (-not $d.shared) {
                Exit-Error "Dock $BusId jamais autorise : lancer cette commande une fois dans un PowerShell administrateur, puis recommencer." `
                           "Dock $BusId never allowed: run this command once in an administrator PowerShell, then try again." `
                           @{ admin_command = "usbipd bind --busid $BusId" }
            }
            if (-not $d.attached) {
                & wsl.exe -d $Distro -u root --exec true *> $null  # usbipd needs the WSL VM running
                $out = & usbipd attach --wsl $Distro --busid $BusId 2>&1
                if ($LASTEXITCODE -ne 0) {
                    Exit-Error "Transfert du dock $BusId a $Distro impossible." "Could not hand dock $BusId to $Distro." @{ detail = (Get-Tail $out) }
                }
            }
            Exit-Ok @{ ok = $true }
        }
        'detach' {
            $d = Get-Device $BusId
            if ($d.attached) {
                $out = & usbipd detach --busid $BusId 2>&1
                if ($LASTEXITCODE -ne 0) {
                    Exit-Error "Retour du dock $BusId a Windows impossible." "Could not give dock $BusId back to Windows." @{ detail = (Get-Tail $out) }
                }
            }
            Exit-Ok @{ ok = $true }
        }
        'drives' {
            $drives = @(Get-Volume | Where-Object { $_.DriveLetter -and ($_.DriveType -eq 'Fixed' -or $_.DriveType -eq 'Removable') } |
                Sort-Object DriveLetter | ForEach-Object {
                    $l = [string]$_.DriveLetter
                    $disk = $null  # stays null if the volume has no partition (e.g. some virtual drives)
                    $p = Get-Partition -DriveLetter $_.DriveLetter -ErrorAction SilentlyContinue | Select-Object -First 1
                    if ($p) { $disk = [int]$p.DiskNumber }
                    [ordered]@{
                        letter   = $l
                        label    = [string]$_.FileSystemLabel
                        fs       = [string]$_.FileSystem
                        size     = [long]$_.Size
                        free     = [long]$_.SizeRemaining
                        wsl_path = '/mnt/' + $l.ToLower()
                        disk_number = $disk
                    }
                })
            Exit-Ok @{ drives = $drives }
        }
        default {
            Exit-Error 'Commande inconnue. Commandes : check, setup, devices, attach, detach, drives.' `
                       'Unknown command. Commands: check, setup, devices, attach, detach, drives.' $null
        }
    }
} catch {
    Exit-Error "Erreur : $($_.Exception.Message)" "Error: $($_.Exception.Message)" $null
}
