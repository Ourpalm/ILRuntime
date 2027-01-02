$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
. "$PSScriptRoot/TestBinders.ps1"
function Invoke-CheckedProgram([string]$binaryPath) {
    & $binaryPath @args
    if ($LASTEXITCODE) { throw "$binaryPath failed with $LASTEXITCODE" }
}
function Assert-CompilerError($binaryPath, $expected) {
    $failure = & $binaryPath $fixture @args -o "$work/rejected.ilc" 2>&1
    if ($LASTEXITCODE -ne 1 -or "$failure" -notmatch $expected) {
        throw "Expected '$expected' for $args, got $failure"
    }
}
try {
    $work = Join-Path $PSScriptRoot 'bin/Integration'
    $folder = Join-Path $work 'Runtime/Intepreter/OpCodes'
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $source = Join-Path $folder 'OpCodeREnum.Generated.cs'
    $fixture = "$PSScriptRoot/Fixture/bin/Release/netstandard2.1/Fixture.dll"
    $compiler = 'ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe'
    $tool = 'PatchTool/bin/Release_Neo/net8.0/PatchTool.exe'
    $base = "$work/HotfixAOT"
    foreach ($config in 'Release','Release_Patched') {
        Invoke-CheckedProgram dotnet build HotfixAOT -c $config -f net8.0 '-clp:ErrorsOnly'
    }
    Invoke-CheckedProgram dotnet build "$PSScriptRoot/Fixture" -c Release '-clp:ErrorsOnly'
    Invoke-CheckedProgram dotnet build "$PSScriptRoot/Launcher" -c Release '-clp:ErrorsOnly'
    Invoke-CheckedProgram dotnet build "$PSScriptRoot/Caller" -c Release '-clp:ErrorsOnly'
    Invoke-CheckedProgram dotnet build TestCases -c Release_Neo '-clp:ErrorsOnly'
    Invoke-CheckedProgram dotnet build $PSScriptRoot -c Release_Neo '-clp:ErrorsOnly'
    $hosts = 'ILRuntimeTestBase/bin/Release_Neo/netstandard2.1'
    $cases = 'TestCases/bin/Release/netstandard2.1/TestCases.dll'
    $baseline = Invoke-CheckedProgram "$PSScriptRoot/bin/Release_Neo/net8.0/ILRuntimeCompiler.Tests.exe" --compare $hosts $cases
    foreach ($config in 'Release','Release_Neo') {
        Invoke-CheckedProgram dotnet build ILRuntimeCompiler -c $config '-clp:ErrorsOnly'
    }
    foreach ($hardened in $false,$true) {
        $build = @()
        $options = @()
        $key = '-'
        if ($hardened) {
            $key = "$work/metadata.key"
            $psk = "$work/opcode.key"
            foreach ($file in $key,$psk) {
                [IO.File]::WriteAllBytes($file, [Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
            }
            Invoke-CheckedProgram $compiler --generate-opcodes $work $psk
            $hash = (Get-FileHash $source).Hash
            Invoke-CheckedProgram $compiler --generate-opcodes $work $psk
            if ($hash -ne (Get-FileHash $source).Hash) { throw 'Non-deterministic opcode map' }
            $build = @('-p:ILRuntimeHardened=true', "-p:ILRuntimeOpcodeSource=$source")
            $options = @('--metadata-key', $key)
        }
        foreach ($config in 'Debug_Neo_AOT','Release_Neo_AOT') {
            Invoke-CheckedProgram dotnet build ILRuntime -c $config @build '-clp:ErrorsOnly'
        }
        Invoke-CheckedProgram dotnet build PatchTool -f net8.0 -c Release_Neo @build '-clp:ErrorsOnly'
        Invoke-CheckedProgram $tool -i -h "$base.hash" -o "$base.dll" HotfixAOT/bin/Release/net8.0/HotfixAOT.dll
        Invoke-CheckedProgram $tool -p @options -o "$base.patch" "$base.hash" HotfixAOT/bin/Release_Patched/net8.0/HotfixAOT.dll
        if ($hardened) { $options += @('--opcode-psk', $psk) }
        foreach ($config in 'Release','Release_Neo') {
            $client = if ($config -eq 'Release') { 'Release' } else { 'Release_Neo_AOT' }
            Invoke-CheckedProgram dotnet build $PSScriptRoot -c $client @build '-clp:ErrorsOnly'
            $test = "$PSScriptRoot/bin/$client/net8.0/ILRuntimeCompiler.Tests.exe"
            $output = "$work/$config-$hardened.ilc"
            if ($hardened) {
                $binary = if ($config -eq 'Release') { 'ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe' } else { $compiler }
                Assert-CompilerError $binary 'requires --opcode-psk' --metadata-key $key
                $launcher = "$work/$config-launcher.ilc"
                $launcherOptions = @('--opcode-psk', $psk)
                if ($config -eq 'Release') {
                    Assert-CompilerError $binary 'requires --register' @options
                    Assert-CompilerError $binary 'requires --register' @launcherOptions
                    $launcherOptions += '--register'
                } else {
                    Assert-CompilerError $binary '32-byte' --metadata-key $fixture --opcode-psk $psk
                    Assert-CompilerError $binary '32-byte' --metadata-key $key --opcode-psk $fixture
                }
                foreach ($flag in '--debug', "--debug=$([IO.Path]::ChangeExtension($fixture, '.pdb'))") {
                    Assert-CompilerError $binary 'incompatible with hardened builds' @options $flag
                    Assert-CompilerError $binary 'incompatible with hardened builds' @launcherOptions $flag
                }
                Invoke-CheckedProgram $binary $fixture @launcherOptions -o $launcher
                Invoke-CheckedProgram $test --execute $launcher
            }
            if ($config -eq 'Release') {
                Invoke-CheckedProgram ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe $fixture --register @options -o $output
                Invoke-CheckedProgram $test --execute $output $key
            } else {
                Invoke-CheckedProgram $compiler $fixture @options -o $output
                Invoke-CheckedProgram $test --execute $output $key $base
                foreach ($assembly in 'Minimal','Caller') {
                    Invoke-CheckedProgram $compiler "$PSScriptRoot/Caller/bin/Release/netstandard2.1/$assembly.dll" @options -o "$work/$assembly.ilc"
                }
                Invoke-CheckedProgram $test --cross "$work/Minimal.ilc" "$work/Caller.ilc" $key
                Invoke-CheckedProgram dotnet build $PSScriptRoot -c Release_Neo @build '-clp:ErrorsOnly'
                $mixed = "$PSScriptRoot/bin/Release_Neo/net8.0/ILRuntimeCompiler.Tests.exe"
                $callerDir = "$PSScriptRoot/Caller/bin/Release/netstandard2.1"
                Invoke-CheckedProgram $mixed --cross "$callerDir/Minimal.dll" "$callerDir/Caller.dll" $key
                Invoke-CheckedProgram $mixed --cross "$callerDir/Minimal.dll" "$work/Caller.ilc" $key
                Invoke-CheckedProgram $mixed --cross "$work/Minimal.ilc" "$callerDir/Caller.dll" $key
                Invoke-CheckedProgram $compiler $cases --binder $testBinders @options -o "$work/TestCases.ilc"
                if (!$hardened) {
                    Invoke-CheckedProgram $mixed --check-inlining $hosts $cases "$work/TestCases.ilc" TestCases.HotfixPerformance
                }
                $keyArg = @()
                if ($hardened) { $keyArg += $key }
                $actual = Invoke-CheckedProgram $test --compare $hosts "$work/TestCases.ilc" @keyArg
                if (($actual -join "`n") -cne ($baseline -join "`n")) {
                    Compare-Object $baseline $actual -CaseSensitive -SyncWindow 2
                    throw 'DLL and ILC results differ'
                }
                Write-Output '72 reflection and delegate comparisons and 5 Neo exception filter tests passed'
            }
            if ($hardened) {
                Invoke-CheckedProgram $binary "$PSScriptRoot/Launcher/bin/Release/netstandard2.1/Launcher.dll" @launcherOptions -o "$work/$config-bootstrap.ilc"
                Invoke-CheckedProgram $test --launcher "$work/$config-bootstrap.ilc" $output $key
            }
        }
    }
} finally {
    Pop-Location
}
