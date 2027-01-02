$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
. "$PSScriptRoot/TestBinders.ps1"
$previousCompiler = $env:ILRUNTIME_TEST_COMPILER
$previousKey = $env:ILRUNTIME_TEST_METADATA_KEY
$previousPsk = $env:ILRUNTIME_TEST_OPCODE_PSK
function Invoke-RegressionCommand([string]$program) {
    & $program @args
    if ($LASTEXITCODE) { throw "$program failed with $LASTEXITCODE" }
}
function Invoke-TestCases($client, $assembly, $patch, $label) {
    $log = "$work/$client-$label.log"
    dotnet "ILRuntimeTestCLI/bin/$client/net8.0/ILRuntimeTestCLI.dll" $assembly $patch true *> $log
    if ($LASTEXITCODE -or (Select-String '^=== (Test |UNHANDLED)' $log)) { throw "Regression failed. See $log" }
    $summary = Get-Content $log -Tail 1
    if ($summary -notmatch '^Ran ([1-9]\d*) tests, 0 ') { throw "Incomplete run. See $log" }
    Write-Host "$client $label $summary"
    if ($patch -eq '-') {
        $count = [int]$Matches[1]
        $outcomes = @(Select-String '^OUTCOME ' $log | ForEach-Object { $_.Line } | Sort-Object)
        if ($outcomes.Count -ne $count) { throw "Missing test outcomes in $log" }
        return $outcomes
    }
}
try {
    $work = Join-Path $PSScriptRoot 'bin/Regression'
    $folder = Join-Path $work 'Runtime/Intepreter/OpCodes'
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $source = Join-Path $folder 'OpCodeREnum.Generated.cs'
    $key = "$work/metadata.key"
    $psk = "$work/opcode.key"
    foreach ($file in $key, $psk) {
        [IO.File]::WriteAllBytes($file, [Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    }
    $neo = 'ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe'
    Invoke-RegressionCommand dotnet build ILRuntimeCompiler -c Release_Neo '-clp:ErrorsOnly'
    Invoke-RegressionCommand $neo --generate-opcodes $work $psk
    $env:ILRUNTIME_TEST_OPCODE_PSK = $psk
    Invoke-RegressionCommand dotnet build ILRuntimeCompiler -c Release '-clp:ErrorsOnly'
    $env:ILRUNTIME_TEST_COMPILER = (Resolve-Path $neo).Path
    $cases = 'TestCases/bin/Release/netstandard2.1'
    foreach ($config in 'Release','Release_Neo') {
        Invoke-RegressionCommand dotnet build TestCases -c $config '-clp:ErrorsOnly'
        $compiler = $neo
        $clients = @('Release_Neo','Release_Neo_AOT')
        $patch = 'HotfixAOT/Patched_Neo/HotfixAOT.patch'
        if ($config -eq 'Release') {
            $compiler = 'ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe'
            $clients = @('Release')
            $patch = 'HotfixAOT/Patched/HotfixAOT.patch'
        }
        $expected = $null
        foreach ($hardened in $true, $false) {
            $build = @()
            $options = @()
            $env:ILRUNTIME_TEST_METADATA_KEY = $null
            if ($config -eq 'Release') { $options += '--register' }
            else { $options += @('--binder', $testBinders) }
            if ($hardened) {
                $build = @('-p:ILRuntimeHardened=true', "-p:ILRuntimeOpcodeSource=$source")
                $options += @('--metadata-key', $key, '--opcode-psk', $psk)
                $env:ILRUNTIME_TEST_METADATA_KEY = $key
            }
            $ilc = "$work/$config-$hardened.ilc"
            Invoke-RegressionCommand $compiler "$cases/TestCases.dll" -r $cases @options -o $ilc
            foreach ($client in $clients) {
                Invoke-RegressionCommand dotnet build ILRuntimeTestCLI -c $client -f net8.0 @build '-clp:ErrorsOnly'
                $actual = Invoke-TestCases $client $ilc '-' "ILC-$hardened"
                if ($null -eq $expected) { $expected = $actual }
                if (Compare-Object $expected $actual -CaseSensitive) { throw "ILC results differ for $client" }
            }
        }
        if ($config -eq 'Release') {
            $stack = "$work/Stack.ilc"
            Invoke-RegressionCommand $compiler "$cases/TestCases.dll" -r $cases -o $stack
            $plain = Invoke-TestCases $config $stack '-' 'Stack'
            Invoke-RegressionCommand $compiler "$cases/TestCases.dll" -r $cases --debug -o "$work/StackDebug.ilc"
            $symbols = Invoke-TestCases $config "$work/StackDebug.ilc" '-' 'StackDebug'
            if (Compare-Object $plain $symbols -CaseSensitive) { throw 'StackVM results differ with debug symbols' }
        }
        # Compare discovery without the separate patch suite, then run it as well.
        $dll = Invoke-TestCases $config "$cases/TestCases.dll" '-' 'DLL'
        if (Compare-Object $dll $expected -CaseSensitive) { throw "DLL and ILC results differ for $config" }
        Invoke-TestCases $config "$cases/TestCases.dll" $patch 'DLL-Patch' | Out-Null
    }
} finally {
    $env:ILRUNTIME_TEST_COMPILER = $previousCompiler
    $env:ILRUNTIME_TEST_METADATA_KEY = $previousKey
    $env:ILRUNTIME_TEST_OPCODE_PSK = $previousPsk
    Pop-Location
}
