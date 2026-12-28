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
        $modes = if ($config -like '*_Neo') { 2 } else { 0, 1 }
        foreach ($mode in $modes) {
            $flags = @()
            if ($mode -eq 1) { $flags += '--register' }
            if ($mode -ne 0) {
                & $compiler 'ILRuntimeCompiler.Tests/Minimal/bin/Release/netstandard2.1/Minimal.dll' @flags -o "$fixture/minimal.ilc"
                if ($LASTEXITCODE) { throw 'Minimal compilation failed' }
                & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" --execute "$fixture/minimal.ilc" --minimal
                if ($LASTEXITCODE) { throw 'Minimal execution failed' }
            }
            & $compiler "$fixture/Fixture.dll" @flags -r $fixture -o "$fixture/$mode.ilc"
            if ($LASTEXITCODE) { throw "Compilation failed for mode $mode" }
            & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" "$fixture/Fixture.dll" "$fixture/$mode.ilc" $mode
            if ($LASTEXITCODE) { throw "Verification failed for mode $mode" }
            if ($mode -ne 0) {
                & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" --execute "$fixture/$mode.ilc"
                if ($LASTEXITCODE) { throw "Execution failed for mode $mode" }
            }
        }
    }
} finally {
    Pop-Location
}
