param([Parameter(Mandatory)][string]$Artifacts)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $Artifacts 'app\CodexCockpit.exe'
$plugin = Join-Path $root 'plugins\context-card'
$output = Join-Path $Artifacts 'packages'
New-Item -ItemType Directory -Path $output -Force | Out-Null

$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'src\CodexCockpit.csproj') -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$manifest = Get-Content -LiteralPath (Join-Path $plugin '.codex-plugin\plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($version -ne $manifest.version -or $version -ne (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion) {
    throw 'Application, project and plugin versions must match.'
}

# Use explicit archive paths so hidden manifests are included and local builds never leak into a ZIP.
function Write-CockpitPackage([string]$Suffix, [System.Collections.IDictionary]$Entries) {
    $name = "CodexCockpit-v$version-$Suffix.zip"
    $path = Join-Path $output $name
    $temp = Join-Path $output ([guid]::NewGuid().ToString('N') + '.tmp')
    $archive = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $Entries.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $entry.Value, $entry.Key, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
    Move-Item -LiteralPath $temp -Destination $path -Force
    Write-Output $path
}

$desktop = [ordered]@{
    'CodexCockpit.exe' = $exe
    '使用说明.txt' = Join-Path $root 'docs\使用说明.txt'
    'licenses/LICENSE' = Join-Path $root 'LICENSE'
    'licenses/THIRD_PARTY_NOTICES.txt' = Join-Path $root 'THIRD_PARTY_NOTICES.txt'
}
$marketplace = [ordered]@{
    '.agents/plugins/marketplace.json' = Join-Path $root '.agents/plugins/marketplace.json'
    'plugins/context-card/CodexCockpit.exe' = $exe
}
foreach ($file in @('.codex-plugin/plugin.json','hooks/hooks.json','skills/context-card/SKILL.md','LICENSE','THIRD_PARTY_NOTICES.txt')) {
    $marketplace["plugins/context-card/$file"] = Join-Path $plugin $file
}
foreach ($file in @('LICENSE','THIRD_PARTY_NOTICES.txt')) {
    if ((Get-FileHash -LiteralPath (Join-Path $root $file)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $plugin $file)).Hash) {
        throw "Plugin copy of $file is out of date."
    }
}
Write-CockpitPackage 'win-x64' $desktop
Write-CockpitPackage 'plugin' $marketplace
