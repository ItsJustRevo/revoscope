# Builds the service, the window and the shareable setup file with the compiler built into Windows.
param([switch]$Unlock,   # with the lock screen part. Needs Microsoft's C++ build tools
      [switch]$Sign)     # sign our files. Only works in GitHub's build (src\Sign.ps1)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path "$PSScriptRoot\downloads\lhm")) { throw 'Run Get-Dependencies.ps1 first.' }
$ver = '1.48.8'
$root = $PSScriptRoot; $lhm = "$root\downloads\lhm"; $out = "$root\build"; $obj = "$root\obj"; $dist = "$root\dist"
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
foreach ($d in $out, $obj, $dist) { if (Test-Path $d) { Remove-Item $d -Recurse -Force }; New-Item -ItemType Directory $d | Out-Null }
Add-Type -AssemblyName System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem

# only ship a PawnIO installer whose signature checks out
$sig = Get-AuthenticodeSignature "$root\downloads\PawnIO_setup.exe"
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'CN=namazso') { throw 'PawnIO_setup.exe signature is not valid' }

$pm = Get-AuthenticodeSignature "$root\downloads\PresentMon.exe"
if ($pm.Status -ne 'Valid' -or $pm.SignerCertificate.Subject -notmatch 'CN=Intel Corporation') { throw 'PresentMon.exe signature is not valid' }

$ico = "$root\src\app.ico"
function Invoke-Sign { & pwsh -NoProfile -File "$root\src\Sign.ps1" @args; if ($LASTEXITCODE) { throw 'Signing failed' } }

function New-Manifest($file, $level) {
    @"
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges><requestedExecutionLevel level="$level" uiAccess="false"/></requestedPrivileges></security></trustInfo>
  <application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings><dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware></windowsSettings></application>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1"><application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></application></compatibility>
</assembly>
"@ | Set-Content $file -Encoding UTF8
}
New-Manifest "$obj\user.manifest" asInvoker; New-Manifest "$obj\admin.manifest" requireAdministrator
function Invoke-Csc { & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/win32icon:$ico" @args; if ($LASTEXITCODE) { throw 'Compile failed' } }

# service
Get-ChildItem $lhm -Filter *.dll | Where-Object Name -notmatch 'OxyPlot|Aga\.Controls|TaskScheduler' | Copy-Item -Destination $out
Copy-Item "$lhm\LibreHardwareMonitor.exe.config" "$out\RevoScope.Service.exe.config"
Invoke-Csc "/out:$out\RevoScope.Service.exe" "/r:$out\LibreHardwareMonitorLib.dll" /r:System.ServiceProcess.dll /r:System.Core.dll "$root\src\PCSensorHub.cs" "$root\src\GpuFallback.cs" "$root\src\FrameWatch.cs" "$root\src\CoreWatch.cs" "$root\src\Trail.cs" "$root\src\Pins.cs" "$root\src\Placer.cs" "$root\src\Batteries.cs" "$root\src\Hid.cs" "$root\src\BatteryBrands.cs" "$root\src\BatteryMice.cs" "$root\src\BatteryGear.cs"
# phone link
Invoke-Csc "/out:$out\RevoScope.Link.exe" /r:System.Core.dll /r:System.Security.dll /r:System.ServiceProcess.dll /r:System.Web.Extensions.dll "$root\src\Link.cs" "$root\src\LinkUnlock.cs" "$root\src\Vault.cs"
# window
Invoke-Csc "/win32manifest:$obj\user.manifest" "/out:$out\RevoScope.exe" "/resource:$ico,app.ico" /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll "/lib:$(Split-Path $csc)\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:WindowsFormsIntegration.dll /r:System.Xaml.dll "$root\src\Dashboard.cs" "$root\src\Sound.cs" "$root\src\SoundPage.cs" "$root\src\Headsets.cs" "$root\src\Microphones.cs" "$root\src\Monitors.cs" "$root\src\MonitorPage.cs" "$root\src\Hid.cs" "$root\src\Mice.cs" "$root\src\MousePage.cs" "$root\src\Keyboards.cs" "$root\src\KeyboardPage.cs" "$root\src\MouseGuard.cs" "$root\src\Buttons.cs" "$root\src\Glance.cs" "$root\src\Trends.cs" "$root\src\ReportCard.cs" "$root\src\Specs.cs" "$root\src\StoragePage.cs" "$root\src\Checkup.cs" "$root\src\Stability.cs" "$root\src\Profiles.cs" "$root\src\CpuView.cs" "$root\src\Plots.cs" "$root\src\Games.cs" "$root\src\Pages.cs" "$root\src\LiveStyles.cs" "$root\src\Horizon.cs" "$root\src\Chip.cs" "$root\src\MoreStyles.cs" "$root\src\Recording.cs" "$root\src\Stutter.cs" "$root\src\Captures.cs" "$root\src\Shell.cs" "$root\src\Updates.cs" "$root\src\Tasks.cs" "$root\src\Connections.cs" "$root\src\Manage.cs" "$root\src\Repair.cs" "$root\src\Tweaks.cs" "$root\src\Crashes.cs" "$root\src\Undo.cs" "$root\src\Leftovers.cs" "$root\src\Drivers.cs" "$root\src\Stale.cs" "$root\src\Winget.cs" "$root\src\BeforeAfter.cs" "$root\src\CoreMap.cs" "$root\src\CoreMove.cs" "$root\src\Walls.cs" "$root\src\Sight.cs" "$root\src\Rtss.cs" "$root\src\Radeon.cs" "$root\src\Ghosts.cs" "$root\src\Pins.cs" "$root\src\Software.cs" "$root\src\Network.cs" "$root\src\Score.cs" "$root\src\NetPages.cs" "$root\src\PhonePage.cs" "$root\src\PhoneTests.cs" "$root\src\PhoneGear.cs" "$root\src\PhoneLists.cs" "$root\src\PhoneChanges.cs" "$root\src\UnlockPage.cs" "$root\src\Vault.cs"
if ($Unlock) {   # the lock screen part, native code
    $vs = 'D:\BuildTools\VS', (& { $w = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"; if (Test-Path $w) { & $w -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath } }) | Where-Object { $_ -and (Test-Path "$_\VC\Auxiliary\Build\vcvars64.bat") } | Select-Object -First 1
    if (-not $vs) { throw 'The C++ build tools are missing' }
    Set-Content "$obj\unlock.cmd" "@call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul`r`n@cd /d `"$obj`"`r`n@cl /nologo /W4 /WX /O2 /MT /GS /guard:cf /EHsc /DUNICODE /LD `"$root\src\Unlock\Unlock.cpp`" /Fe:RevoScope.Unlock.dll /link /DEF:`"$root\src\Unlock\Unlock.def`" /guard:cf /DYNAMICBASE /NXCOMPAT" -Encoding Default
    cmd /c "$obj\unlock.cmd"; if ($LASTEXITCODE) { throw 'Compile failed' }; Copy-Item "$obj\RevoScope.Unlock.dll" $out
}
# Claude connector (optional extra)
$z = [IO.Compression.ZipFile]::Open("$out\pc-sensors.mcpb", 'Create')
foreach ($f in 'manifest.json', 'server/index.js') { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$root\connector\$($f -replace '/','\')", $f) }
$z.Dispose()
Copy-Item "$root\README.txt", "$root\LICENSE", "$root\COPYRIGHT.txt", "$root\THIRD-PARTY-NOTICES.txt", "$root\downloads\PawnIO_setup.exe", "$root\downloads\PresentMon.exe" $out
Copy-Item "$root\licenses" "$out\licenses" -Recurse
# our own programs are signed before they are packed; other projects' files stay as they came
if ($Sign) {
    $own = "$out\RevoScope.Service.exe", "$out\RevoScope.Link.exe", "$out\RevoScope.exe"
    if ($Unlock) { $own += "$out\RevoScope.Unlock.dll" }
    Invoke-Sign @own
}
# setup: everything above in one file
[IO.Compression.ZipFile]::CreateFromDirectory($out, "$obj\payload.zip")
$setup = "$dist\RevoScope-Setup-$ver.exe"
Invoke-Csc "/win32manifest:$obj\admin.manifest" "/out:$setup" "/resource:$obj\payload.zip,payload.zip" /r:System.Core.dll /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "$root\src\Setup.cs"
if ($Sign) { Invoke-Sign $setup }
Copy-Item "$root\README.txt" $dist
"Built $setup ($([Math]::Round((Get-Item $setup).Length / 1MB, 1)) MB) SHA256 $((Get-FileHash $setup).Hash)"
