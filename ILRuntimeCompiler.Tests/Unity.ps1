param([Parameter(Mandatory)] [string]$Editor, [switch]$PlayersOnly, [switch]$ManagedOnly)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
function Invoke-SmokeProgram([string]$binaryPath) {
    & $binaryPath @args
    if ($LASTEXITCODE) { throw "$binaryPath failed with $LASTEXITCODE" }
}
function Invoke-SmokeProcess([string]$binaryPath, [string]$log, [string]$arguments) {
    $process = Start-Process -FilePath $binaryPath -WindowStyle Hidden -ArgumentList "$arguments -batchmode -nographics -logFile `"$log`"" -PassThru -Wait
    if ($process.ExitCode) { throw "$binaryPath failed with $($process.ExitCode), see $log" }
}
try {
    $work = "$PSScriptRoot/bin/Integration"
    $project = "$PSScriptRoot/bin/UnitySmoke"
    $assets = "$project/Assets"
    $data = "$assets/StreamingAssets"
    $runtime = 'ILRuntime/bin/Release_Neo_AOT/netstandard2.1'
    $tool = 'PatchTool/bin/Release_Neo/net8.0/PatchTool.exe'
    if (!$PlayersOnly) {
        $build = @('-p:ILRuntimeHardened=true', "-p:ILRuntimeOpcodeSource=$work/Runtime/Intepreter/OpCodes/OpCodeREnum.Generated.cs")
        Invoke-SmokeProgram dotnet build ILRuntime -c Release_Neo_AOT -f netstandard2.1 @build '-p:ILRuntimeUnityIL2CPP=true' '-clp:ErrorsOnly'
        Invoke-SmokeProgram dotnet build PatchTool -c Release_Neo -f net8.0 @build '-clp:ErrorsOnly'
        foreach ($config in 'Release','Patched') {
            Invoke-SmokeProgram dotnet build "$PSScriptRoot/UnitySmoke/Host" -c $config '-clp:ErrorsOnly'
        }
        New-Item -ItemType Directory -Force -Path $data | Out-Null
        foreach ($dir in 'Assets','Packages','ProjectSettings') {
            Copy-Item -Path "$PSScriptRoot/UnitySmoke/$dir" -Destination $project -Recurse -Force
        }
        $base = "$PSScriptRoot/UnitySmoke/Host/bin"
        Invoke-SmokeProgram $tool -i -h "$work/SmokeHost.hash" -o "$assets/SmokeHost.dll" "$base/Release/netstandard2.1/SmokeHost.dll"
        Invoke-SmokeProgram $tool -p --metadata-key "$work/metadata.key" -o "$data/host.patch" "$work/SmokeHost.hash" "$base/Patched/netstandard2.1/SmokeHost.dll"
        Copy-Item "$runtime/ILRuntime*.dll" -Destination $assets
        Copy-Item "$env:USERPROFILE/.nuget/packages/system.runtime.compilerservices.unsafe/6.1.2/lib/netstandard2.0/System.Runtime.CompilerServices.Unsafe.dll" -Destination $assets
        Copy-Item "$work/Release_Neo-True.ilc" -Destination "$data/fixture.ilc"
        Copy-Item "$work/metadata.key" -Destination "$data/test.bytes"
        if ($ManagedOnly) {
            $mono = Join-Path (Split-Path $Editor) 'Data/MonoBleedingEdge'
            Invoke-SmokeProgram "$mono/bin/mono.exe" "$mono/lib/mono/4.5/csc.exe" -nologo "-r:$mono/lib/mono/4.5/Facades/netstandard.dll" "-r:$assets/ILRuntime.dll" "-r:$assets/ILRuntime.Mono.Cecil.dll" "-r:$assets/SmokeHost.dll" "-out:$project/Smoke.exe" "$assets/SmokeRunner.cs"
            $envPath = $env:MONO_PATH
            try {
                $env:MONO_PATH = $assets
                Invoke-SmokeProgram "$mono/bin/mono.exe" "$project/Smoke.exe" $data
            } finally { $env:MONO_PATH = $envPath }
            return
        }
        Invoke-SmokeProcess $Editor "$project/build.log" "-projectPath `"$project`" -quit -executeMethod SmokeBuild.Run"
    }
    foreach ($backend in 'Mono2x','IL2CPP') {
        $log = "$project/$backend.log"
        Invoke-SmokeProcess "$project/Players/$backend/Probe.exe" $log ''
        if (!(Select-String -Path $log -Pattern 'ILRN PLAYER PASSED' -Quiet)) { throw "Missing success marker in $log" }
        Write-Output "$backend passed"
    }
} finally {
    Pop-Location
}
