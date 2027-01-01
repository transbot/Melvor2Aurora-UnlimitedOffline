#requires -Version 5.1
param([Parameter(Mandatory)][string]$ManagedDir)
$ErrorActionPreference = 'Stop'
$ManagedDir = (Resolve-Path -LiteralPath $ManagedDir).ProviderPath
foreach ($name in 'GamesByMalcs.Melvor2.dll','GodotSharp.dll') {
    if (![IO.File]::Exists((Join-Path $ManagedDir $name))) { throw "Missing game reference $name" }
}
[xml]$props = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Directory.Build.props'))
$version = $props.Project.PropertyGroup.Version.Trim()
$feature = $props.Project.PropertyGroup.AuroraFeature.Trim()
if ($feature -cnotmatch '^[A-Z][a-zA-Z0-9]{0,47}$' -or $version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid module identity' }
$module = "Aurora$feature"
$checks = Join-Path $PSScriptRoot 'tests'
python -B -X utf8 "$checks\check.py"
if ($LASTEXITCODE) { throw 'Source verification failed' }
python -B -X utf8 -m unittest discover -s $checks -v
if ($LASTEXITCODE) { throw 'Delivery tests failed' }
dotnet run --project "$checks\Logic.csproj" -c Release -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Logic tests failed' }
. "$PSScriptRoot\installer\package.ps1"
$spec = @{
    Root = $PSScriptRoot
    Module = $module
    Project = "$module.Core"
    Properties = @("-p:Melvor2ManagedDir=$ManagedDir")
    ArchiveName = "Melvor2Aurora-$feature-$version-win64.zip"
    Cover = $true
    TestPackage = {
        param($folder,$zip)
        python -B -X utf8 "$checks\check.py" $folder $zip
        if ($LASTEXITCODE) { throw 'Archive verification failed' }
    }
}
New-AuroraPackage @spec
