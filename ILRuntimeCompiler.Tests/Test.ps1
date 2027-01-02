$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $fixture = 'ILRuntimeCompiler.Tests/Fixture/bin/Release/netstandard2.1'
    dotnet build ILRuntimeCompiler.Tests/Minimal -c Release
    if ($LASTEXITCODE) { throw 'Minimal build failed' }
    dotnet build ILRuntimeCompiler.Tests/Fixture -c Release
    if ($LASTEXITCODE) { throw 'Fixture build failed' }
    foreach ($config in 'Debug', 'Debug_Neo', 'Release', 'Release_Neo') {
        foreach ($project in 'ILRuntimeCompiler', 'ILRuntimeCompiler.Tests') {
            dotnet build $project -c $config
            if ($LASTEXITCODE) { throw "$project build failed" }
        }
        $tool = if ($config -like '*_Neo') { 'ilrtc-neo' } else { 'ilrtc' }
        $compiler = "ILRuntimeCompiler/bin/$config/net8.0/$tool.exe"
        $hint = (& $compiler 2>&1) -join "`n"
        if ($LASTEXITCODE -ne 1 -or $hint -notmatch 'Usage:' -or $hint -notmatch '--help' -or $hint -match 'Exception') {
            throw "$tool did not show a short usage hint without arguments"
        }
        $helpText = (& $compiler --help) -join "`n"
        if ($LASTEXITCODE -ne 0 -or ($helpText.Contains('--register') -ne ($tool -eq 'ilrtc'))) {
            throw "$tool showed incorrect VM options"
        }
        foreach ($section in 'Usage:', 'Options:', 'Hardening:', '--opcode-psk', '--metadata-key', '--generate-opcodes', 'Examples:') {
            if (!$helpText.Contains($section)) { throw "$tool help missing $section" }
        }
        foreach ($flag in '-h', '/help', '/help\', '/?') {
            $aliasText = (& $compiler $flag) -join "`n"
            if ($LASTEXITCODE -ne 0 -or $aliasText -cne $helpText) { throw "$tool $flag differs from --help" }
        }
        $modes = if ($config -like '*_Neo') { 2 } else { 0, 1 }
        foreach ($mode in $modes) {
            $flags = @()
            if ($mode -eq 1) { $flags += '--register' }
            & $compiler 'ILRuntimeCompiler.Tests/Minimal/bin/Release/netstandard2.1/Minimal.dll' @flags -o "$fixture/minimal.ilc"
            if ($LASTEXITCODE) { throw 'Minimal compilation failed' }
            & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" --execute "$fixture/minimal.ilc" --minimal
            if ($LASTEXITCODE) { throw 'Minimal execution failed' }
            & $compiler "$fixture/Fixture.dll" @flags -r $fixture -o "$fixture/$mode.ilc"
            if ($LASTEXITCODE) { throw "Compilation failed for mode $mode" }
            if ($mode -eq 2) {
                $plainHash = (Get-FileHash "$fixture/2.ilc").Hash
                & $compiler "$fixture/Fixture.dll" -r $fixture --debug -o "$fixture/symbols.ilc"
                if ($LASTEXITCODE) { throw 'Debug symbol compilation failed' }
                $symbolHash = (Get-FileHash "$fixture/symbols.ilc").Hash
                if ($config -eq 'Debug_Neo') {
                    $debugPlain = $plainHash
                    $debugSymbols = $symbolHash
                } elseif ($plainHash -ne $debugPlain -or $symbolHash -ne $debugSymbols) {
                    throw 'Compiler configuration changed the NEO image'
                }
            }
            & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" "$fixture/Fixture.dll" "$fixture/$mode.ilc" $mode
            if ($LASTEXITCODE) { throw "Verification failed for mode $mode" }
            & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" --execute "$fixture/$mode.ilc"
            if ($LASTEXITCODE) { throw "Execution failed for mode $mode" }
        }
    }
} finally {
    Pop-Location
}
