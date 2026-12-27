param([switch]$Test, [switch]$Hardware, [switch]$Stress, [switch]$RecycleTest, [switch]$Stage, [switch]$PlaybackTest)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
New-Item -ItemType Directory -Path build -Force | Out-Null

# The Windows shell, WPF header and tray share the supplied multi-size artwork.
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Runtime.Serialization.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object { "/reference:$fx\$_" }
$flags = @('/nologo','/optimize+','/unsafe','/platform:x64','/codepage:65001','/warn:4','/win32manifest:src\app.manifest','/win32icon:assets\JohnBeClippin.ico','/resource:assets\JohnBeClippin.ico,AppIcon.ico','/resource:src\Main.xaml,Main.xaml','/resource:LICENSE,LICENSE')
$output = if ($Stage) { 'build\JohnBeClippin.exe' } else { 'JohnBeClippin.exe' }
& $csc @flags @refs /target:winexe "/out:$output" src\*.cs
if ($LASTEXITCODE) { throw 'JohnBeClippin compilation failed' }
Get-Item -LiteralPath $output | Select-Object FullName,Length
$probes = @()
if ($Test) { & (Join-Path $PSScriptRoot 'tests\TestUpdateInstall.ps1') }
if ($Test) { $probes += @('IdentityProbe','CoreProbe','MicGateProbe','TrackMixProbe','Mp3Probe','AudioFileProbe','SoundProbe','FirstRunProbe','DiscordProbe','TalkSwitchProbe','UiProbe','SpliceProbe','EditorCutsProbe','SliderProbe','ZoomProbe','ResizeProbe','ReleaseProbe','StartupUpdateProbe') }
if ($Stress) { $probes += @('BufferStress','ReplayFuzz','GainStress','TrackGainStress','EditorRaceStress','DragBenchmark','SaveStress','EditorStress','LibraryStress') }
if ($RecycleTest) { $probes += 'RecycleProbe' }
if ($PlaybackTest -or $Hardware) { $probes += @('DesktopProbe','AudioPlaybackProbe') }
if ($Test -or $Hardware) { $probes += 'DevicesProbe' }
if ($Hardware) { $probes += @('WasapiProbe','DiscoveryProbe') }
foreach ($probe in $probes) {
    $entry = if ($probe -in @('WasapiProbe','DiscoveryProbe')) { "JohnBeClippin.$probe" } else { $probe }
    & $csc @flags @refs /target:exe "/out:build\$probe.exe" "/main:$entry" src\*.cs "tests\$probe.cs"
    if ($LASTEXITCODE) { throw "Could not compile $probe" }
    if ($probe -eq 'IdentityProbe') {
        & ".\build\$probe.exe" $output
    } elseif ($probe -eq 'DevicesProbe' -and -not $Hardware) {
        & ".\build\$probe.exe" --grouping-only
    } else {
        & ".\build\$probe.exe"
    }
    if ($LASTEXITCODE) { throw "$probe failed" }
}
