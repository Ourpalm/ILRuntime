$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$assembly = Join-Path $root 'TestCases/bin/Release/netstandard2.1/TestCases.dll'

function Build-BenchmarkProject($project, $configuration, $framework) {
    dotnet build $project -c $configuration -f $framework -p:Optimize=true
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $project $configuration" }
}

function Measure-Hotfix($configuration, $mode) {
    $cli = Join-Path $PSScriptRoot "bin/$configuration/net8.0/ILRuntimeTestCLI.dll"
    $options = @()
    if ($mode -eq 'LegacyNoJIT') { $options += '--no-jit' }
    $lines = dotnet $cli --benchmark $assembly @options
    if ($LASTEXITCODE -ne 0) { throw "$mode benchmark failed" }
    $results = [ordered]@{}
    foreach ($line in $lines) {
        if ($line -match "^BENCH $mode (\w+) ([0-9.]+) ns/op$") {
            $results.Add($Matches[1], [double]::Parse($Matches[2], [cultureinfo]::InvariantCulture))
        }
    }
    if (!$results.Count) { throw "No results for $mode" }
    return $results
}

Build-BenchmarkProject (Join-Path $root 'TestCases/TestCases.csproj') Release netstandard2.1
Build-BenchmarkProject $PSScriptRoot Release net8.0
Build-BenchmarkProject $PSScriptRoot Release_Neo net8.0
# Keep host JIT tier changes out of the timed batches.
$previousTiering = $env:DOTNET_TieredCompilation
try {
    $env:DOTNET_TieredCompilation = '0'
    $noJit = Measure-Hotfix Release LegacyNoJIT
    $legacy = Measure-Hotfix Release LegacyRegister
    $neo = Measure-Hotfix Release_Neo Neo
}
finally {
    $env:DOTNET_TieredCompilation = $previousTiering
}
if (Compare-Object @($legacy.Keys) @($noJit.Keys)) { throw 'Legacy benchmark sets differ' }
if (Compare-Object @($legacy.Keys) @($neo.Keys)) { throw 'Benchmark sets differ' }
foreach ($name in $legacy.Keys) {
    [pscustomobject]@{
        Benchmark = $name
        LegacyNoJitNs = $noJit[$name]
        LegacyJitNs = $legacy[$name]
        NeoNs = $neo[$name]
        NeoVsNoJit = [math]::Round($noJit[$name] / $neo[$name], 2)
        NeoVsJit = [math]::Round($legacy[$name] / $neo[$name], 2)
    }
}
