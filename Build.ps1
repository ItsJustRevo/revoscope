# Builds the service, the window and the shareable setup file with the compiler built into Windows.
$ErrorActionPreference = 'Stop'
if (-not (Test-Path "$PSScriptRoot\downloads\lhm")) { throw 'Run Get-Dependencies.ps1 first.' }
$ver = '1.14.0'
$root = $PSScriptRoot; $lhm = "$root\downloads\lhm"; $out = "$root\build"; $obj = "$root\obj"; $dist = "$root\dist"
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
foreach ($d in $out, $obj, $dist) { if (Test-Path $d) { Remove-Item $d -Recurse -Force }; New-Item -ItemType Directory $d | Out-Null }
Add-Type -AssemblyName System.Drawing, System.IO.Compression, System.IO.Compression.FileSystem

# only ship a PawnIO installer whose signature checks out
$sig = Get-AuthenticodeSignature "$root\downloads\PawnIO_setup.exe"
if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'CN=namazso') { throw 'PawnIO_setup.exe signature is not valid' }

$pm = Get-AuthenticodeSignature "$root\downloads\PresentMon.exe"
if ($pm.Status -ne 'Valid' -or $pm.SignerCertificate.Subject -notmatch 'CN=Intel Corporation') { throw 'PresentMon.exe signature is not valid' }

# icon: a simple gauge
$sizes = 16, 32, 48, 256; $png = foreach ($s in $sizes) {
    $b = New-Object Drawing.Bitmap $s, $s; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $bg = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(27, 31, 38)); $g.FillEllipse($bg, 0, 0, $s - 1, $s - 1)
    $w = [single]($s * 0.11); $m = [single]($s * 0.2); $z = [single]($s * 0.6)
    $p1 = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(86, 196, 200)), $w; $p2 = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(242, 184, 75)), $w
    $g.DrawArc($p1, $m, $m, $z, $z, 140, 180); $g.DrawArc($p2, $m, $m, $z, $z, 325, 75)
    $n = New-Object Drawing.Pen ([Drawing.Color]::White), ([single]($s * 0.07)); $n.StartCap = 'Round'; $n.EndCap = 'Round'
    $g.DrawLine($n, [single]($s * 0.5), [single]($s * 0.52), [single]($s * 0.64), [single]($s * 0.36)); $g.Dispose()
    $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray()
}
$ico = "$obj\app.ico"; $bw = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count); $off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write([byte]($sizes[$i] % 256)); $bw.Write([byte]($sizes[$i] % 256)); $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$png[$i].Length); $bw.Write([uint32]$off); $off += $png[$i].Length
}
foreach ($x in $png) { $bw.Write([byte[]]$x) }; $bw.Close()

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
Copy-Item "$lhm\LibreHardwareMonitor.exe.config" "$out\PCSensorHub.Service.exe.config"
Invoke-Csc "/out:$out\PCSensorHub.Service.exe" "/r:$out\LibreHardwareMonitorLib.dll" /r:System.ServiceProcess.dll /r:System.Core.dll "$root\src\PCSensorHub.cs" "$root\src\FrameWatch.cs"
# window
Invoke-Csc "/win32manifest:$obj\user.manifest" "/out:$out\PC Sensor Hub.exe" /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Management.dll "/lib:$(Split-Path $csc)\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:WindowsFormsIntegration.dll /r:System.Xaml.dll "$root\src\Dashboard.cs" "$root\src\Specs.cs" "$root\src\CpuView.cs" "$root\src\Plots.cs" "$root\src\Games.cs" "$root\src\Pages.cs" "$root\src\LiveStyles.cs" "$root\src\Horizon.cs" "$root\src\Chip.cs" "$root\src\MoreStyles.cs" "$root\src\Recording.cs" "$root\src\Captures.cs" "$root\src\Shell.cs" "$root\src\Network.cs" "$root\src\Score.cs" "$root\src\NetPages.cs"
# Claude connector (optional extra)
$z = [IO.Compression.ZipFile]::Open("$out\pc-sensors.mcpb", 'Create')
foreach ($f in 'manifest.json', 'server/index.js') { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$root\connector\$($f -replace '/','\')", $f) }
$z.Dispose()
Copy-Item "$root\README.txt", "$root\LICENSE", "$root\THIRD-PARTY-NOTICES.txt", "$root\downloads\PawnIO_setup.exe", "$root\downloads\PresentMon.exe" $out
Copy-Item "$root\licenses" "$out\licenses" -Recurse
# setup: everything above in one file
[IO.Compression.ZipFile]::CreateFromDirectory($out, "$obj\payload.zip")
$setup = "$dist\PCSensorHub-Setup-$ver.exe"
Invoke-Csc "/win32manifest:$obj\admin.manifest" "/out:$setup" "/resource:$obj\payload.zip,payload.zip" /r:System.Core.dll /r:Microsoft.CSharp.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "$root\src\Setup.cs"
Copy-Item "$root\README.txt" $dist
"Built $setup ($([Math]::Round((Get-Item $setup).Length / 1MB, 1)) MB) SHA256 $((Get-FileHash $setup).Hash)"
