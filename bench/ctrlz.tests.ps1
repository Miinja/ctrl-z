# Tests of the pure functions of ctrlz.ps1 (no Pester, nothing touched on the PC).
#   powershell -NoProfile -File bench\ctrlz.tests.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ctrlz.ps1') -NoRun

function Assert([bool]$cond, [string]$name) {
    if (-not $cond) { throw "FAIL: $name" }
    Write-Output "ok - $name"
}

Assert (Test-AutoMountOff 1) 'automount off when NoAutoMount is 1'
Assert (-not (Test-AutoMountOff 0)) 'automount on when NoAutoMount is 0'
Assert (-not (Test-AutoMountOff $null)) 'automount on when NoAutoMount is missing'

Assert ((Get-AdminCommand 'automount-off' '') -match 'mountvol.exe'' /N.*mountvol.exe'' /R') 'automount-off runs /N then /R'
Assert ((Get-AdminCommand 'bind' '2-3.1') -match 'usbipd.exe'' bind --busid 2-3.1;') 'bind names the dock'
foreach ($bad in @('2-3; calc', '', '--all', "2-3'")) {
    $refused = $false
    try { Get-AdminCommand 'bind' $bad | Out-Null } catch { $refused = $true }
    Assert $refused "administrator bind refuses bus id [$bad]"
}
$refused = $false
try { Get-AdminCommand 'format C:' '' | Out-Null } catch { $refused = $true }
Assert $refused 'unknown administrator task refused'

$state = '{"Devices":[{"BusId":"2-4","Description":"JMicron USB","PersistedGuid":null,"ClientIPAddress":null},{"BusId":"3-1","Description":"Realtek RTL9210","PersistedGuid":"aaaa-bbbb","ClientIPAddress":"172.20.0.2"}]}'
$devices = @(ConvertFrom-UsbipdState $state)
Assert ($devices.Count -eq 2) 'usbipd state gives two devices'
Assert ($devices[0].busid -eq '2-4' -and $devices[0].description -eq 'JMicron USB') 'first device busid and description'
Assert (-not $devices[0].shared -and -not $devices[0].attached) 'device without PersistedGuid is neither shared nor attached'
Assert ($devices[1].shared -and $devices[1].attached) 'device with PersistedGuid and ClientIPAddress is shared and attached'

Assert (Test-SettingsOutdated '3' '4') 'settings outdated when the repository has a newer version'
Assert (-not (Test-SettingsOutdated '4' '4')) 'settings up to date when versions match'
Assert (-not (Test-SettingsOutdated '4' '')) 'nothing to report when the repository version is missing'

# Output of a WSL launch on a PC whose virtualization is off (seen on a real PC, French Windows).
$hcs = "Activer " + [char]0xAB + " Plateforme d" + [char]0x2019 + "ordinateur virtuel " + [char]0xBB + " en ex" + [char]0xE9 + "cutant : wsl.exe --install --no-distribution`nCode d'erreur : Wsl/Service/CreateInstance/CreateVm/HCS/HCS_E_HYPERV_NOT_INSTALLED"
Assert (Test-VirtualizationError $hcs) 'virtualization error detected in a failed WSL launch (French)'
Assert (Test-VirtualizationError 'Error code: 0x80370102 Please enable the Virtual Machine Platform Windows feature') 'virtualization error detected by code and feature name (English)'
Assert (Test-VirtualizationError 'Activez la fonctionnalite Plateforme de machine virtuelle') 'virtualization error detected by the French feature name'
Assert (-not (Test-VirtualizationError "Distribution par defaut : Ubuntu`nVersion par defaut : 2")) 'no virtualization error in a normal wsl --status'
Assert (-not (Test-VirtualizationError '')) 'no virtualization error in an empty output'

# Get-BashRunner, run with Git for Windows' bash when present (WSL is not needed).
$bash = 'C:\Program Files\Git\bin\bash.exe'
if (Test-Path $bash) {
    $script = "read line || true`r`necho after-read`r`nexit 3`r`n"
    $out = & $bash -c (Get-BashRunner $script)
    Assert ($LASTEXITCODE -eq 3) 'bash runner keeps the exit code of the script'
    Assert (($out -join ' ') -eq 'after-read') 'bash runner: stdin reads cannot swallow the script, CRs removed'
} else {
    Write-Output 'skip - bash runner (Git bash not found)'
}
