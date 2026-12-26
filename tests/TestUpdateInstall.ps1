# Build two inert test executables under build, separate from all real installations.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$build = (Resolve-Path -LiteralPath (Join-Path $project 'build')).Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(
    (Join-Path $project 'src\GitHubUpdate.cs')
    (Join-Path $project 'src\UpdateInstaller.cs')
    (Join-Path $PSScriptRoot 'UpdateFixture.cs')
)
$name = 'Update fixture ' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $build $name)).FullName
try {
    $next = (New-Item -ItemType Directory -Path (Join-Path $root 'next')).FullName
    $oldExe = Join-Path $root 'JohnBeClippin.exe'
    $newExe = Join-Path $next 'JohnBeClippin.exe'
    $flags = @('/nologo','/target:winexe','/platform:x64','/reference:System.Runtime.Serialization.dll')
    & $csc @flags "/out:$oldExe" @sources
    if ($LASTEXITCODE) { throw 'Old update fixture failed to compile' }
    & $csc @flags /define:NEXT "/out:$newExe" @sources
    if ($LASTEXITCODE) { throw 'New update fixture failed to compile' }

    $process = Start-Process -FilePath $oldExe -ArgumentList '--fixture' -WorkingDirectory $root -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(25000)) { throw 'Timed out waiting for the old update fixture' }
    $failure = Join-Path $root 'failure.txt'
    $ready = Join-Path $root 'new-ready'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $ready) -and !(Test-Path -LiteralPath $failure) -and $watch.ElapsedMilliseconds -lt 5000) {
        Start-Sleep -Milliseconds 50
    }
    if (Test-Path -LiteralPath $failure) { throw (Get-Content -LiteralPath $failure -Raw) }
    if ($process.ExitCode -ne 0 -or (Get-Content -LiteralPath $ready -Raw) -ne '2.0.0.0') { throw 'Update handoff failed' }
    Write-Output 'Update fixture passed version rejection, failed-launch rollback, verified backup and process handoff.'
} finally {
    $actual = (Resolve-Path -LiteralPath $root).Path
    if ((Split-Path -Parent $actual) -ne $build -or (Split-Path -Leaf $actual) -ne $name) {
        throw 'Unexpected update fixture path'
    }
    # The new process may be finishing its last few instructions.
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        try {
            foreach ($file in @('next\JohnBeClippin.exe','JohnBeClippin.exe','JohnBeClippin.exe.v1.0.0.bak','old-ready','new-ready','failure.txt')) {
                [IO.File]::Delete((Join-Path $actual $file))
            }
            break
        }
        catch { if ($attempt -eq 19) { throw }; Start-Sleep -Milliseconds 100 }
    }
    if (Test-Path -LiteralPath (Join-Path $actual 'next')) { [IO.Directory]::Delete((Join-Path $actual 'next')) }
    [IO.Directory]::Delete($actual)
}
