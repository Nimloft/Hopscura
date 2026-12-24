# Makes the virtual machine that Hopscura for Linux is tested in. Asks for administrator rights itself.
# Run it once to turn on Hyper-V, restart Windows, then run it again to make the machine and open it.
param([string]$Folder=(Join-Path $env:USERPROFILE 'VMs\Hopscura-Linux'),[string]$Name='Hopscura Linux',[switch]$Elevated)
$ErrorActionPreference='Stop'
$iso=Join-Path $Folder 'iso\ubuntu-26.04.1-desktop-amd64.iso'
$sha='601e30fbf5d97759367c632e2c33630665039b7e2158fd068403da3ccf1bda1f'
$admin=([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (!$admin) {
    Start-Process -FilePath "$([Environment]::SystemDirectory)\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Folder `"$Folder`" -Name `"$Name`" -Elevated"
    'Opened in an administrator window.'
    return
}
try {
    if ((Get-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All).State -ne 'Enabled') {
        Write-Host 'Turning on Hyper-V...'
        $null=Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All -All -NoRestart
        Write-Host 'Hyper-V is on after a restart. Save your work, restart Windows, then run this again.' -ForegroundColor Green
        return
    }
    if (!(Get-VM -Name $Name -ErrorAction SilentlyContinue)) {
        if (!(Test-Path -LiteralPath $iso)) { throw "Ubuntu is not at $iso." }
        Write-Host 'Checking the Ubuntu file...'
        if ((Get-FileHash -LiteralPath $iso -Algorithm SHA256).Hash -ne $sha) { throw 'The Ubuntu file is damaged or was changed. Download it again.' }
        $disk=Join-Path $Folder 'disk.vhdx'
        if (Test-Path -LiteralPath $disk) { throw "There is a disk already: $disk. Move it away first." }
        $null=New-VM -Name $Name -Generation 2 -MemoryStartupBytes 6GB -Path $Folder -NewVHDPath $disk -NewVHDSizeBytes 60GB -SwitchName 'Default Switch'
        try {
            Set-VM -Name $Name -ProcessorCount 4 -StaticMemory -AutomaticCheckpointsEnabled $false -AutomaticStartAction Nothing -AutomaticStopAction ShutDown
            Set-VMFirmware -VMName $Name -EnableSecureBoot On -SecureBootTemplate MicrosoftUEFICertificateAuthority
            $dvd=Add-VMDvdDrive -VMName $Name -Path $iso -Passthru
            Set-VMFirmware -VMName $Name -FirstBootDevice $dvd
        } catch { Remove-VM -Name $Name -Force; Remove-Item -LiteralPath $disk -ErrorAction SilentlyContinue; throw }
        Write-Host "Made '$Name': 4 processors, 6 GB of memory, a disk of up to 60 GB." -ForegroundColor Green
    }
    if ((Get-VM -Name $Name).State -ne 'Running') { Start-VM -Name $Name }
    Start-Process -FilePath "$([Environment]::SystemDirectory)\vmconnect.exe" -ArgumentList 'localhost',"`"$Name`""
    Write-Host 'Opened it. Install Ubuntu inside that window.'
} catch { Write-Host $_.Exception.Message -ForegroundColor Red }
finally { if ($Elevated) { $null=Read-Host 'Press Enter to close' } }
