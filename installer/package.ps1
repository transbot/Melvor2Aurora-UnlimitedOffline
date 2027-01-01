# The build, staged verification and replacement sequence is shared by Aurora modules.
function Get-AuroraHash([IO.Stream]$Stream) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Stream)).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-AuroraPackageDigest([string]$Path) {
    $file = [IO.File]::OpenRead($Path)
    try { return Get-AuroraHash $file } finally { $file.Dispose() }
}

function Assert-PackagePath([string]$Root, [string]$Path) {
    $prefix = [IO.Path]::GetFullPath($Root).TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
    $cursor = [IO.Path]::GetFullPath($Path)
    if (!$cursor.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Outside build root: $Path" }
    while ($cursor.Length -ge $prefix.Length) {
        if (Test-Path -LiteralPath $cursor) {
            if ((Get-Item -LiteralPath $cursor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing a linked build path: $cursor"
            }
        }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
}

function Write-AuroraArchive([string]$Folder, [string]$Archive, [string[]]$Names) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $entries = @(Get-ChildItem -LiteralPath $Folder -File -Recurse -Force)
    if ($entries.Count -ne $Names.Count) { throw 'Unexpected staging files.' }
    $zip = [IO.Compression.ZipFile]::Open($Archive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $Names) {
            $file = Join-Path $Folder $name
            Assert-PackagePath $Folder $file
            $entry = $zip.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $source = [IO.File]::OpenRead($file)
            try {
                $destination = $entry.Open()
                try { $source.CopyTo($destination) } finally { $destination.Dispose() }
            } finally { $source.Dispose() }
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        if ($zip.Entries.Count -ne $Names.Count) { throw "Wrong ZIP entry count in $Archive" }
        foreach ($name in $Names) {
            $entry = $zip.GetEntry($name)
            $file = Join-Path $Folder $name
            if ($null -eq $entry -or $entry.Length -ne (Get-Item -LiteralPath $file).Length) { throw "Invalid entry: $name" }
            $reader = $entry.Open()
            try { $hash = Get-AuroraHash $reader } finally { $reader.Dispose() }
            if ($hash -cne (Get-AuroraPackageDigest $file)) { throw "ZIP digest mismatch: $name" }
        }
    } finally { $zip.Dispose() }
}

# Only discard compiler output from this invocation and byte-identical backups.
# A changed backup can contain user files (including saves) and must survive.
function Clear-AuroraPackageStage([string]$Root, [string]$Work, [string]$ArchiveName, [string[]]$Names) {
    $parent = [IO.Path]::GetFullPath((Join-Path $Root 'bin\package-tests'))
    $Work = [IO.Path]::GetFullPath($Work)
    if ([IO.Path]::GetDirectoryName($Work) -cne $parent -or
        [IO.Path]::GetFileName($Work) -cnotmatch '^[0-9a-f]{32}$') { throw 'Unknown build directory.' }
    Assert-PackagePath $Root $Work
    $discard = @()
    foreach ($child in 'artifacts','test-artifacts','previous-dist','previous-release') {
        $folder = [IO.Path]::GetFullPath((Join-Path $Work $child))
        if (![IO.Directory]::Exists($folder)) { continue }
        Assert-PackagePath $Work $folder
        $pending = [Collections.Generic.Stack[string]]::new()
        $pending.Push($folder)
        $previous = $child.StartsWith('previous-')
        $same = $true
        $files = @()
        while ($pending.Count) {
            foreach ($item in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
                if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked build output.' }
                if ($item.PSIsContainer) {
                    if ($previous -and ($child -ne 'previous-dist' -or $item.FullName -cne (Join-Path $folder 'media'))) {
                        $same = $false
                    }
                    $pending.Push($item.FullName)
                } elseif ($previous) {
                    $files += $item.FullName.Substring($folder.Length+1).Replace('\','/')
                }
            }
        }
        if ($previous) {
            $target = Join-Path $Root 'dist'
            $expected = $Names
            if ($child -eq 'previous-release') {
                $target = Join-Path $Root 'artifacts\release'
                $expected = @($ArchiveName)
            }
            if (!$same -or $files.Count -ne $expected.Count) { continue }
            foreach ($name in $files) {
                if ($name -cnotin $expected) { $same=$false; break }
                $fresh = Join-Path $target $name
                Assert-PackagePath $Root $fresh
                if ((Get-AuroraPackageDigest (Join-Path $folder $name)) -cne (Get-AuroraPackageDigest $fresh)) {
                    $same=$false
                    break
                }
            }
        }
        if ($same) { $discard += $folder }
    }
    foreach ($folder in $discard) {
        Assert-PackagePath $Root $folder
        if ([IO.Path]::GetDirectoryName($folder) -cne $Work) { throw 'Unexpected staging path.' }
        Remove-Item -LiteralPath $folder -Recurse -Force
    }
    if (![IO.Directory]::GetFileSystemEntries($Work).Length) { [IO.Directory]::Delete($Work) }
    else { Write-Host "Preserved earlier output / 已保留不同的旧文件 $Work" }
}

function New-AuroraPackage {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][ValidatePattern('^Aurora[A-Za-z0-9]{1,48}$')][string]$Module,
        [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9.]+$')][string]$Project,
        [Parameter(Mandatory)][ValidatePattern('^Melvor2Aurora-[A-Za-z0-9]+-[0-9]+\.[0-9]+\.[0-9]+(?:-win64)?\.zip$')][string]$ArchiveName,
        [string[]]$Properties = @(),
        [switch]$Offline,
        [switch]$Cover,
        [switch]$Mac,
        [scriptblock]$TestBuild,
        [scriptblock]$TestPackage
    )
    $ErrorActionPreference = 'Stop'
    $Root = (Resolve-Path -LiteralPath $Root).ProviderPath
    $work = Join-Path $Root ('bin\package-tests\' + [Guid]::NewGuid().ToString('N'))
    Assert-PackagePath $Root $work
    $fresh = Join-Path $work 'artifacts'
    $out = Join-Path $work 'stage'
    $release = Join-Path $work 'release'
    $archive = Join-Path $release $ArchiveName
    $homeDir = if ($Offline) { Join-Path $work 'offline-only' } else { $Root }
    $distTarget = Join-Path $homeDir 'dist'
    $releaseTarget = Join-Path $homeDir 'artifacts\release'
    foreach ($dir in @($out,$release)) { [IO.Directory]::CreateDirectory($dir) | Out-Null }
    $inputs = [ordered]@{}
    foreach ($item in @($Project,'Aurora.Bootstrapper')) {
        $assembly = if ($item -ceq $Project) { "$Module.Core" } else { $item }
        $source = Join-Path $Root "src\$item\$item.csproj"
        Assert-PackagePath $Root $source
        & dotnet build $source -c Release --nologo --artifacts-path $fresh -m:1 -v:q -p:UseSharedCompilation=false -p:AuroraPackage=true @Properties -p:DebugType=none -p:DebugSymbols=false -p:Deterministic=true
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $item (exit $LASTEXITCODE)." }
        $dll = Join-Path $fresh "bin\$item\release\$assembly.dll"
        Assert-PackagePath $Root $dll
        if (![IO.File]::Exists($dll) -or [Reflection.AssemblyName]::GetAssemblyName($dll).Name -cne $assembly) {
            throw "No fresh assembly produced for $assembly."
        }
        $inputs["$assembly.dll"] = $dll
    }
    if ($TestBuild) { & $TestBuild $work }
    foreach ($name in 'install.cmd','uninstall.cmd','manage.ps1') { $inputs[$name] = Join-Path $Root "installer\$name" }
    foreach ($name in 'README.md','README.zh-CN.md','LICENSE') { $inputs[$name] = Join-Path $Root $name }
    if ($Cover) { $inputs['media/cover.png'] = Join-Path $Root 'media\cover.png' }
    if ($Mac) {
        foreach ($name in 'install.sh','uninstall.sh','installer-mac.py') { $inputs[$name] = Join-Path $Root "scripts\$name" }
    }
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    foreach ($name in $inputs.Keys) {
        $file = $inputs[$name]
        Assert-PackagePath $Root $file
        $target = Join-Path $out $name
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        if ($name.EndsWith('.sh')) {
            [IO.File]::WriteAllText($target, [IO.File]::ReadAllText($file, $utf8).Replace([string][char]13,''), $utf8)
        } else { [IO.File]::Copy($file,$target) }
    }
    $boot = $inputs['Aurora.Bootstrapper.dll']
    $payload = [ordered]@{
        module = $Module
        version = [Reflection.AssemblyName]::GetAssemblyName($boot).Version.ToString()
        runtime = Get-AuroraPackageDigest $boot
        core = Get-AuroraPackageDigest $inputs["$Module.Core.dll"]
    }
    [IO.File]::WriteAllText((Join-Path $out 'payload.json'), ($payload | ConvertTo-Json -Compress) + [char]10, $utf8)
    Write-AuroraArchive $out $archive (@($inputs.Keys) + @('payload.json'))
    if ($TestPackage) { & $TestPackage $out $archive }

    # Keep the previous output intact until both the folder and the ZIP have been checked.
    foreach ($dir in @($distTarget,$releaseTarget)) {
        Assert-PackagePath $Root $dir
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dir)) | Out-Null
    }
    $previousDist = Join-Path $work 'previous-dist'
    $previousRelease = Join-Path $work 'previous-release'
    $placed = $false
    try {
        if ([IO.Directory]::Exists($distTarget)) { [IO.Directory]::Move($distTarget,$previousDist) }
        if ([IO.Directory]::Exists($releaseTarget)) { [IO.Directory]::Move($releaseTarget,$previousRelease) }
        [IO.Directory]::Move($out,$distTarget)
        $placed = $true
        [IO.Directory]::Move($release,$releaseTarget)
    } catch {
        if ($placed) { [IO.Directory]::Move($distTarget,$out) }
        if ([IO.Directory]::Exists($previousRelease)) { [IO.Directory]::Move($previousRelease,$releaseTarget) }
        if ([IO.Directory]::Exists($previousDist)) { [IO.Directory]::Move($previousDist,$distTarget) }
        throw
    }
    $result = Join-Path $releaseTarget $ArchiveName
    Write-Host "Verified $result"
    Write-Host "SHA-256 $(Get-AuroraPackageDigest $result)"
    if (!$Offline) {
        try { Clear-AuroraPackageStage $Root $work $ArchiveName (@($inputs.Keys) + @('payload.json')) }
        catch { Write-Warning "Preserved build files / 已保留构建文件 $work ($($_.Exception.Message))" }
    }
}
