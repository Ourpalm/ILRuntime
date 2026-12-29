$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
function Invoke-SymbolCheck([string]$program) {
    & $program @args
    if ($LASTEXITCODE) { throw "$program failed with $LASTEXITCODE" }
}
function Assert-SymbolError([string]$program) {
    $diagnostic = & $program @args 2>&1
    if ($LASTEXITCODE -ne 1) { throw "Expected compilation failure for $args. $diagnostic" }
}
try {
    $work = Join-Path $PSScriptRoot "bin/Symbols/$([Guid]::NewGuid())"
    $source = "$work/source"
    $output = "$work/runtime"
    New-Item -ItemType Directory -Path $output | Out-Null
    $fixture = 'ILRuntimeCompiler.Tests/Fixture'
    Invoke-SymbolCheck dotnet build $fixture -c Debug '-p:Optimize=false' "-p:IntermediateOutputPath=$source/obj/" -o $source '-clp:ErrorsOnly'
    Invoke-SymbolCheck dotnet build $fixture -c Debug '-p:Optimize=false' '-p:DebugType=embedded' "-p:IntermediateOutputPath=$work/embedded/obj/" -o "$work/embedded" '-clp:ErrorsOnly'
    Invoke-SymbolCheck dotnet build ILRuntimeCompiler.Tests/Minimal -c Debug -o "$work/minimal" '-clp:ErrorsOnly'
    $dll = "$source/Fixture.dll"
    $pdb = "$source/Fixture.pdb"
    Copy-Item $dll "$work/only.dll"
    foreach ($config in 'Release','Release_Neo') {
        Invoke-SymbolCheck dotnet build ILRuntimeCompiler -c $config '-clp:ErrorsOnly'
        $neo = $config -eq 'Release_Neo'
        $client = if ($neo) { 'Debug_Neo' } else { 'Debug' }
        $name = if ($neo) { 'ilrtc-neo' } else { 'ilrtc' }
        $tool = "ILRuntimeCompiler/bin/$config/net8.0/$name.exe"
        Invoke-SymbolCheck dotnet build ILRuntimeCompiler.Tests -c $client '-clp:ErrorsOnly'
        $test = "ILRuntimeCompiler.Tests/bin/$client/net8.0/ILRuntimeCompiler.Tests.exe"
        Assert-SymbolError $tool "$work/only.dll" --debug
        Assert-SymbolError $tool $dll --debug --debug
        Assert-SymbolError $tool $dll --debug=
        Assert-SymbolError $tool "$work/embedded/Fixture.dll" "--debug=$work/minimal/Minimal.pdb"
        Assert-SymbolError $tool $dll "--debug=$work/missing.pdb"
        Assert-SymbolError $tool $dll --debug --metadata-key $pdb
        $modes = if ($neo) { 2 } else { 0,1 }
        foreach ($mode in $modes) {
            $flags = @()
            if ($mode -eq 1) { $flags += '--register' }
            $target = "$output/debug$mode.ilc"
            Invoke-SymbolCheck $tool $dll @flags -o "$work/plain$mode.ilc"
            Invoke-SymbolCheck $tool $dll @flags --debug -o $target
            Invoke-SymbolCheck $tool "$work/only.dll" @flags "--debug=$pdb" -o "$output/explicit$mode.ilc"
            Invoke-SymbolCheck $tool "$work/embedded/Fixture.dll" @flags --debug -o "$output/embedded$mode.ilc"
            Invoke-SymbolCheck $test --symbols $dll $mode
            Invoke-SymbolCheck $test $dll $target $mode --roundtrip
            foreach ($kind in 'debug','explicit','embedded') {
                Invoke-SymbolCheck $test --symbols "$output/$kind$mode.ilc" $mode
            }
            Invoke-SymbolCheck $test --execute $target
            $data = [IO.File]::ReadAllBytes($target)
            if (($data[8] -band 2) -eq 0) { throw 'Missing symbol flag' }
            if (([IO.File]::ReadAllBytes("$work/plain$mode.ilc")[8] -band 2) -ne 0) { throw 'Unexpected symbol flag' }
            $size = [BitConverter]::ToInt32($data, 16 + 8 * 20 + 8)
            $plain = (Get-Item "$work/plain$mode.ilc").Length
            if ($mode -eq 0 -and $data.Length - $plain -ne $size + 20) {
                throw 'StackVM debug output must add only the symbols and their directory entry'
            }
            Write-Host "Mode $mode plain=$plain debug=$($data.Length) symbols=$size PDB=$((Get-Item $pdb).Length)"
        }
    }
    Invoke-SymbolCheck dotnet build ILRuntimeCompiler.Tests -c Debug_Neo_AOT '-clp:ErrorsOnly'
    Invoke-SymbolCheck ILRuntimeCompiler.Tests/bin/Debug_Neo_AOT/net8.0/ILRuntimeCompiler.Tests.exe --symbols "$output/debug2.ilc" 2
} finally {
    Pop-Location
}
