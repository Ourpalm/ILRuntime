$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $fixture = 'ILRuntimeCompiler.Tests/Fixture/bin/Release/netstandard2.1'
    dotnet build ILRuntimeCompiler.Tests/Fixture -c Release
    if ($LASTEXITCODE) { throw 'Fixture build failed' }
    foreach ($config in 'Release', 'Release_Neo') {
        foreach ($project in 'ILRuntimeCompiler', 'ILRuntimeCompiler.Tests') {
            dotnet build $project -c $config
            if ($LASTEXITCODE) { throw "$project build failed" }
        }
        $tool = if ($config -eq 'Release') { 'ilrtc' } else { 'ilrtc-neo' }
        $compiler = "ILRuntimeCompiler/bin/$config/net8.0/$tool.exe"
        $modes = if ($config -eq 'Release') { 0, 1 } else { 2 }
        foreach ($mode in $modes) {
            $flags = @()
            if ($mode -eq 1) { $flags += '--register' }
            & $compiler "$fixture/Fixture.dll" @flags -r $fixture -o "$fixture/$mode.ilc"
            if ($LASTEXITCODE) { throw "Compilation failed for mode $mode" }
            & "ILRuntimeCompiler.Tests/bin/$config/net8.0/ILRuntimeCompiler.Tests.exe" "$fixture/Fixture.dll" "$fixture/$mode.ilc" $mode
            if ($LASTEXITCODE) { throw "Verification failed for mode $mode" }
        }
    }
} finally {
    Pop-Location
}
