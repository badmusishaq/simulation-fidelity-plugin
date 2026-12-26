param(
    [Parameter(Mandatory)] [string] $Unity,
    [Parameter(Mandatory)] [string] $Project,
    [Parameter(Mandatory)] [string] $Output,
    [string[]] $Pipelines = @('builtin'),
    [hashtable] $References = @{},
    [switch] $CollectReference,
    [switch] $Benchmark
)

$ErrorActionPreference = 'Stop'
$Unity = (Resolve-Path -LiteralPath $Unity).Path
$Project = (Resolve-Path -LiteralPath $Project).Path
$Output = (New-Item -ItemType Directory -Force -Path $Output).FullName
$fixture = Join-Path $Project 'Assets/XfamDiscoveryFixture'
if (-not (Test-Path -LiteralPath $fixture)) {
    New-Item -ItemType Directory -Path $fixture | Out-Null
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Editor') -Destination $fixture -Recurse -Force
Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $fixture -Force
}

function Invoke-CheckedProcess(
    [string] $Program,
    [string[]] $Arguments,
    [int] $TimeoutSeconds,
    [string] $Log,
    [System.Diagnostics.ProcessWindowStyle] $WindowStyle = 'Hidden'
) {
    $quoted = $Arguments | ForEach-Object { '"' + $_ + '"' }
    $process = Start-Process -FilePath $Program -ArgumentList $quoted -WindowStyle $WindowStyle -PassThru
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -InputObject $process
        throw "Timed out after $TimeoutSeconds seconds. See $Log."
    }
    if ($process.ExitCode -ne 0) { throw "Exit code $($process.ExitCode). See $Log." }
}

foreach ($pipeline in $Pipelines) {
    $name = [IO.Path]::GetFileNameWithoutExtension($pipeline)
    $run = (New-Item -ItemType Directory -Force (Join-Path $Output ($name + '-' + [Guid]::NewGuid().ToString('N')))).FullName
    $editor = @('-batchmode', '-nographics', '-quit', '-projectPath', $Project, '-buildTarget', 'Win64', '-xfamOutput', $run)
    $buildLog = Join-Path $run 'build.log'
    $options = @()
    if ($CollectReference) { $options += '-xfamCollectReference' }
    elseif ($References[$name]) { $options += @('-xfamReference', (Resolve-Path -LiteralPath $References[$name]).Path) }
    else { throw "Supply a reviewed reference for $name or use -CollectReference first." }
    if ($Benchmark) { $options += '-xfamBenchmark' }
    Invoke-CheckedProcess $Unity ($editor + @('-executeMethod', 'DiscoveryCaptureMatrix.Build', '-xfamPipeline', $pipeline, '-logFile', $buildLog) + $options) 900 $buildLog

    $playerLog = Join-Path $run 'player.log'
    $player = Join-Path $run 'DiscoveryCapture.exe'
    # ScreenCapture reads the presented backbuffer. Keep the game window visible during sampling.
    Invoke-CheckedProcess $player @('-logFile', $playerLog, '-screen-fullscreen', '0', '-screen-width', '960', '-screen-height', '540') 120 $playerLog -WindowStyle Normal

    $prefix = 'XFAM device gameplay report: '
    $entry = Select-String -LiteralPath $playerLog -SimpleMatch $prefix | Select-Object -Last 1
    if ($null -eq $entry) { throw "The player did not log a completed gameplay report. See $playerLog." }
    $report = $entry.Line.Substring($entry.Line.IndexOf($prefix) + $prefix.Length).Trim()
    $packet = Join-Path $run 'player-report.json'
    Copy-Item -LiteralPath $report -Destination $packet
    if ($CollectReference) {
        Write-Output "Review $name reference before scoring: $packet"
        continue
    }
    $importLog = Join-Path $run 'import.log'
    Invoke-CheckedProcess $Unity ($editor + @('-executeMethod', 'DiscoveryCaptureMatrix.Import', '-xfamReport', $packet, '-logFile', $importLog)) 300 $importLog
    Write-Output "Passed $pipeline. Evidence: $run"
}
