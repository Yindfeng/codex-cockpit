param(
    [switch]$SkipTests,
    [switch]$Package,
    [string]$Artifacts = (Join-Path $PSScriptRoot 'artifacts')
)
$ErrorActionPreference = 'Stop'
$Artifacts = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Artifacts)
function Invoke-DotnetBuildStep {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet exited with code $LASTEXITCODE" }
}

if (!$SkipTests) {
    Invoke-DotnetBuildStep build (Join-Path $PSScriptRoot 'tests\Cockpit.Tests.csproj') --artifacts-path $Artifacts -c Release --nologo
    $testExe = Join-Path $Artifacts 'bin\Cockpit.Tests\release\Cockpit.Tests.exe'
    $testArgs = @()
    if ($Package) { $testArgs = @('--tray-test', '--picker-test', '--menu-test') }
    & $testExe @testArgs
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

$target = Join-Path $Artifacts 'app'
Invoke-DotnetBuildStep publish (Join-Path $PSScriptRoot 'src\CodexCockpit.csproj') --artifacts-path $Artifacts -c Release -r win-x64 --self-contained false '-p:PublishSingleFile=true' '-p:DebugType=None' '-p:DebugSymbols=false' -o $target --nologo
$exe = Join-Path $target 'CodexCockpit.exe'
Write-Output $exe
if ($Package) {
    & (Join-Path $PSScriptRoot 'scripts\package.ps1') -Artifacts $Artifacts
}
