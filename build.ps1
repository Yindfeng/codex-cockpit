param([switch]$SkipTests, [string]$Artifacts = (Join-Path $PSScriptRoot 'artifacts'))
$ErrorActionPreference = 'Stop'
$Artifacts = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Artifacts)
function Invoke-DotnetBuildStep {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet exited with code $LASTEXITCODE" }
}
if (!$SkipTests) {
    Invoke-DotnetBuildStep build (Join-Path $PSScriptRoot 'tests\Cockpit.Tests.csproj') --artifacts-path $Artifacts -c Release --nologo
    $testExe = Join-Path $Artifacts 'bin\Cockpit.Tests\release\Cockpit.Tests.exe'
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}
$target = Join-Path $PSScriptRoot 'plugins\context-card'
Invoke-DotnetBuildStep publish (Join-Path $PSScriptRoot 'src\CodexCockpit.csproj') --artifacts-path $Artifacts -c Release -r win-x64 --self-contained false '-p:PublishSingleFile=true' '-p:DebugType=None' '-p:DebugSymbols=false' -o $target --nologo
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $target 'LICENSE') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD_PARTY_NOTICES.txt') -Destination (Join-Path $target 'THIRD_PARTY_NOTICES.txt') -Force
Write-Output (Join-Path $target 'CodexCockpit.exe')
