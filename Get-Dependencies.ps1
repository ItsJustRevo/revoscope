# Downloads the three bundled projects from their official GitHub releases and checks each file against a known SHA-256.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$dir = "$PSScriptRoot\downloads"; New-Item -ItemType Directory -Force $dir | Out-Null
$files = @(
    @{ Name = 'LibreHardwareMonitor.zip'; Sha = '086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001'
       Url = 'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip' }
    @{ Name = 'PawnIO_setup.exe'; Sha = '1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032'
       Url = 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe' }
    @{ Name = 'PresentMon.exe'; Sha = '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'
       Url = 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe' }
)
foreach ($f in $files) {
    $path = "$dir\$($f.Name)"
    if (-not (Test-Path $path) -or (Get-FileHash $path).Hash -ne $f.Sha) { Invoke-WebRequest $f.Url -OutFile $path -UseBasicParsing }
    if ((Get-FileHash $path).Hash -ne $f.Sha) { Remove-Item $path; throw "$($f.Name) does not match its expected SHA-256. It was deleted." }
    "$($f.Name) OK"
}
Expand-Archive "$dir\LibreHardwareMonitor.zip" "$dir\lhm" -Force
