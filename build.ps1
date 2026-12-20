param([switch]$Test, [switch]$Hardware, [switch]$Stress, [switch]$RecycleTest, [switch]$Stage)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
New-Item -ItemType Directory -Path build -Force | Out-Null

# The same vector mark as the header, in the sizes Explorer and the tray need.
Add-Type -AssemblyName System.Drawing
$ico = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $PSScriptRoot 'build\JohnBeClippin.ico')))
$sizes = @(16,20,24,32,40,48,64,128,256)
try {
    $ico.Write([uint16]0)
    $ico.Write([uint16]1)
    $ico.Write([uint16]$sizes.Count)
    $offset = 6 + $sizes.Count * 16
    $images = @()
    foreach ($s in $sizes) {
        $bitmap = [System.Drawing.Bitmap]::new($s,$s)
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform(($s / 40.0), ($s / 40.0))
        $shape = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $shape.AddArc(0,0,22,22,180,90)
        $shape.AddArc(18,0,22,22,270,90)
        $shape.AddArc(18,18,22,22,0,90)
        $shape.AddArc(0,18,22,22,90,90)
        $shape.CloseFigure()
        $fill = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.Rectangle]::new(0,0,40,40),[System.Drawing.Color]::FromArgb(201,187,255),[System.Drawing.Color]::FromArgb(149,112,255),50)
        $g.FillPath($fill,$shape)
        $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(28,19,52),3.6)
        $pen.StartCap = $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $g.DrawLine($pen,8,18,8,22)
        $g.DrawLine($pen,14,13,14,27)
        $g.DrawLine($pen,20,8,20,32)
        $g.DrawLine($pen,26,15,26,25)
        $g.DrawLine($pen,32,18,32,22)
        $memory = [System.IO.MemoryStream]::new()
        $bitmap.Save($memory,[System.Drawing.Imaging.ImageFormat]::Png)
        $images += ,$memory.ToArray()
        $ico.Write([byte]($s % 256))
        $ico.Write([byte]($s % 256))
        $ico.Write([uint16]0)
        $ico.Write([uint16]1)
        $ico.Write([uint16]32)
        $ico.Write([int]$memory.Length)
        $ico.Write([int]$offset)
        $offset += $memory.Length
        foreach ($obj in @($memory,$bitmap,$shape,$fill,$g,$pen)) { $obj.Dispose() }
    }
    foreach ($img in $images) { $ico.Write([byte[]]$img) }
} finally { $ico.Dispose() }

$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object { "/reference:$fx\$_" }
$flags = @('/nologo','/optimize+','/unsafe','/platform:x64','/codepage:65001','/warn:4','/win32manifest:src\app.manifest','/win32icon:build\JohnBeClippin.ico','/resource:src\Main.xaml,Main.xaml')
$output = if ($Stage) { 'build\JohnBeClippin.exe' } else { 'JohnBeClippin.exe' }
& $csc @flags @refs /target:winexe "/out:$output" src\*.cs
if ($LASTEXITCODE) { throw 'JohnBeClippin compilation failed' }
Get-Item -LiteralPath $output | Select-Object FullName,Length
$probes = @()
if ($Test) { $probes += @('CoreProbe','Mp3Probe','AudioFileProbe','SoundProbe','FirstRunProbe','DiscordProbe','UiProbe') }
if ($Stress) { $probes += @('BufferStress','SaveStress','EditorStress','LibraryStress') }
if ($RecycleTest) { $probes += 'RecycleProbe' }
if ($Hardware) { $probes += @('DesktopProbe','DevicesProbe','WasapiProbe','DiscoveryProbe') }
foreach ($probe in $probes) {
    $entry = if ($probe -in @('WasapiProbe','DiscoveryProbe')) { "JohnBeClippin.$probe" } else { $probe }
    & $csc @flags @refs /target:exe "/out:build\$probe.exe" "/main:$entry" src\*.cs "tests\$probe.cs"
    if ($LASTEXITCODE) { throw "Could not compile $probe" }
    & ".\build\$probe.exe"
    if ($LASTEXITCODE) { throw "$probe failed" }
}
