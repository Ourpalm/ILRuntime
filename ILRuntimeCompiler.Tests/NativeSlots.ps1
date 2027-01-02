# Build once, then run each producer's exact ILC in both .NET process architectures.
param(
    [string]$X86 = "${env:ProgramFiles(x86)}/dotnet/dotnet.exe",
    [string]$X64 = "$env:ProgramW6432/dotnet/dotnet.exe"
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
. "$PSScriptRoot/TestBinders.ps1"
try {
    $work = Join-Path $PSScriptRoot 'bin/NativeSlots'
    New-Item -ItemType Directory -Path $work -Force | Out-Null
    $hosts = [ordered]@{ x64 = $X64; x86 = $X86 }
    $compiler = 'ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.dll'
    $client = 'ILRuntimeTestCLI/bin/Release_Neo/net8.0/ILRuntimeTestCLI.dll'
    $cases = 'TestCases/bin/Release/netstandard2.1'
    foreach ($project in 'ILRuntimeCompiler','TestCases','ILRuntimeTestCLI') {
        $options = @()
        if ($project -eq 'ILRuntimeTestCLI') { $options = @('-f', 'net8.0') }
        dotnet build $project -c Release_Neo @options '-clp:ErrorsOnly'
        if ($LASTEXITCODE) { throw "Build failed for $project" }
    }
    foreach ($arch in $hosts.Keys) {
        $runner = $hosts[$arch]
        $info = & $runner --info
        if ($LASTEXITCODE -or !($info -match "^\s*[^:]+:\s+$arch\s*$")) {
            throw "Expected a $arch host at $runner"
        }
        & $runner $compiler "$cases/TestCases.dll" -r $cases --binder $testBinders -o "$work/$arch.ilc"
        if ($LASTEXITCODE) { throw "Compilation failed for $arch" }
    }
    $baseline = $null
    foreach ($arch in $hosts.Keys) {
        $runner = $hosts[$arch]
        foreach ($file in "$cases/TestCases.dll","$work/x64.ilc","$work/x86.ilc") {
            $log = "$work/$arch-$([IO.Path]::GetFileName($file)).log"
            & $runner $client $file - true *> $log
            $summary = Get-Content $log -Tail 1
            if ($LASTEXITCODE -or $summary -notmatch '^Ran ([1-9]\d*) tests, 0 ') {
                throw "Failed run. See $log"
            }
            $count = [int]$Matches[1]
            $outcomes = @(Select-String '^OUTCOME ' $log | ForEach-Object { $_.Line } | Sort-Object)
            if ($outcomes.Count -ne $count) { throw "Incomplete outcomes in $log" }
            foreach ($name in 'NeoUnsafeNativeSlots','NeoUnsafeNativeWidth','NeoUnsafeNativeClrLayout') {
                if ($outcomes -cnotcontains "OUTCOME Pass False TestCases.NeoUnsafeTest.$name") {
                    throw "Missing or failed $name in $log"
                }
            }
            if ($null -eq $baseline) { $baseline = $outcomes }
            if (Compare-Object $baseline $outcomes -CaseSensitive) { throw "Different outcomes in $log" }
            Write-Host "$arch $file $summary"
        }
    }
} finally {
    Pop-Location
}
