# Run after Regression.ps1 with the same sources. Use a fresh output directory per revision.
param([Parameter(Mandatory)][string]$OutputDirectory, [ValidateRange(1, 1000)][int]$Samples = 5)
$ErrorActionPreference = 'Stop'
$out = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
Push-Location (Split-Path $PSScriptRoot)
try {
    dotnet build ILRuntimeCompiler.Tests -c Release_Neo '-clp:ErrorsOnly'
    if ($LASTEXITCODE) { throw 'Measurement driver build failed' }
    git rev-parse HEAD > "$out/revision.txt"
    git status --short >> "$out/revision.txt"
    dotnet --info > "$out/sdk.txt"
    dotnet msbuild ILRuntime/ILRuntime.csproj -p:Configuration=Release_Neo -getProperty:DefineConstants,Optimize > "$out/config.json"
    if ($LASTEXITCODE) { throw 'Configuration query failed' }
    Copy-Item TestCases/bin/Release/netstandard2.1 "$out/cases" -Recurse
    Copy-Item ILRuntimeTestBase/bin/Release_Neo/netstandard2.1 "$out/host" -Recurse
    Copy-Item HotfixAOT/Patched_Neo "$out/patch" -Recurse
    Copy-Item ILRuntimeCompiler/bin/Release_Neo/net8.0 "$out/compiler" -Recurse
    Copy-Item "$PSScriptRoot/bin/Release_Neo/net8.0" "$out/driver" -Recurse
    Copy-Item "$PSScriptRoot/bin/Regression/*.log" $out
    Copy-Item "$PSScriptRoot/bin/Regression/Release_Neo-False.ilc" "$out/cases/TestCases.ilc"
    Copy-Item "$PSScriptRoot/NeoMeasurements.cs","$PSScriptRoot/Program.cs",$PSCommandPath $out
    foreach ($sample in 1..$Samples) {
        foreach ($phase in 'cold','prewarm') {
            foreach ($format in 'dll','ilc') {
                $row = & "$out/driver/ILRuntimeCompiler.Tests.exe" --measure "$out/host" "$out/cases/TestCases.$format" $phase
                if ($LASTEXITCODE) { throw "$format $phase sample $sample failed" }
                $row | ConvertFrom-Json | Add-Member Sample $sample -PassThru |
                    ConvertTo-Json -Compress | Add-Content "$out/samples.jsonl"
            }
        }
    }
} finally {
    Pop-Location
}
