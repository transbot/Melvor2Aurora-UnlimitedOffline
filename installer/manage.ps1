[CmdletBinding(DefaultParameterSetName='Directory')]
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('install', 'uninstall')][string]$ActionName,
    [Parameter(Position = 1, ParameterSetName = 'Directory')][string]$GameDir = '',
    [Parameter(Mandatory, ParameterSetName = 'Edition')][ValidateSet('All','Retail','Playtest')][string]$Target
)
$ErrorActionPreference = 'Stop'
# Aurora v1 package manager. Compatible with Windows PowerShell 5.1+ and PowerShell 7+.
$AuroraAssembly = 'Aurora.Bootstrapper'
$AuroraUtf8 = [System.Text.UTF8Encoding]::new($false, $true)

$candidates = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter 'Aurora*.Core.dll')
if ($candidates.Count -ne 1 -or $candidates[0].Name -cnotmatch '^(Aurora[A-Za-z0-9]{1,48})\.Core\.dll$') {
    throw 'Extract one complete Aurora package into its own folder. / 请把一个完整的 Aurora 安装包解压到单独的目录。'
}
$ModuleId = $Matches[1]
$ModuleFile = $candidates[0].FullName
if ([Reflection.AssemblyName]::GetAssemblyName($ModuleFile).Name -cne "$ModuleId.Core") {
    throw 'Module name mismatch. / 模块名称不匹配。'
}

function Get-AuroraRunningGamePaths {
    $running = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    Get-Process -Name "Melvor2*" -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            if ($_.MainModule -and $_.MainModule.FileName) {
                [void]$running.Add([System.IO.Path]::GetFullPath($_.MainModule.FileName))
            }
        } catch {
        }
    }
    return ,$running
}

function Assert-AuroraOrdinaryPath([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Will not modify linked path / 不会改动链接路径 '$Path'."
        }
    }
}

function Test-AuroraJunction([string]$Path, [string]$Managed) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $false }
    if ($item.LinkType -ne 'Junction' -or @($item.Target).Count -ne 1 -or
        [IO.Path]::GetFullPath([string]$item.Target).TrimEnd('\') -ine [IO.Path]::GetFullPath($Managed).TrimEnd('\')) {
        throw "Unknown startup folder or link / 启动目录或链接异常，未作更改: $Path"
    }
    return $true
}

function Get-AuroraOverride([string]$Path) {
    Assert-AuroraOrdinaryPath $Path
    $exists = Test-Path -LiteralPath $Path -PathType Leaf
    $text = ''
    if ($exists) {
        $text = $AuroraUtf8.GetString([IO.File]::ReadAllBytes($Path))
        if ($text.Contains([char]0)) { throw "Expected UTF-8 / 文件编码应为 UTF-8: $Path" }
    }
    $section = ''
    $loader = ''
    $settings = @()
    foreach ($line in ($text.TrimStart([char]0xfeff) -split '\r?\n')) {
        if ($line -match '^\s*\[([^\]]+)\]') { $section = $Matches[1].Trim(); continue }
        if (-not $section -and $line -match '^\s*dotnet/project/assembly_name\s*=') {
            throw "Check the root assembly setting / 请先检查根节点程序集设置: $Path"
        }
        if ($section -eq 'dotnet' -and $line -match '^\s*project/assembly_name\s*=') {
            if ($line -notmatch '^\s*project/assembly_name\s*=\s*"?([^"\s;#]+)"?\s*(?:[;#].*)?$') {
                throw "Invalid assembly setting / 程序集设置无效: $Path"
            }
            $loader = $Matches[1]
            $settings += $loader
        }
    }
    if ($settings.Count -gt 1) { throw "Duplicate assembly settings / 程序集设置重复: $Path" }
    return [PSCustomObject]@{ Path = $Path; Exists = $exists; Text = $text; Loader = $loader }
}

function Set-AuroraFileBytes([string]$Path, [byte[]]$Bytes) {
    Assert-AuroraOrdinaryPath $Path
    $temp = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllBytes($temp, $Bytes)
        if ([IO.File]::Exists($Path)) {
            [IO.File]::Replace($temp, $Path, $temp + '.previous')
            [IO.File]::Delete($temp + '.previous')
        }
        else { [IO.File]::Move($temp, $Path) }
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

function Write-AuroraOverride($Config) {
    if ($Config.Loader -eq $AuroraAssembly) { return }
    if ($Config.Loader) { throw "Existing assembly / 已配置程序集: $($Config.Loader) ($($Config.Path))" }
    $mode = if ($Config.Exists) { 'appended' } else { 'created' }
    $block = @(
        "; Aurora Modules ($mode)"
        '[dotnet]'
        'project/assembly_name="Aurora.Bootstrapper"'
        '; End Aurora Modules'
        ''
    ) -join [char]10
    $output = $Config.Text + [char]10 + $block
    Set-AuroraFileBytes $Config.Path ($AuroraUtf8.GetBytes($output))
}

function Get-AuroraOwnedBlock($Config) {
    $pattern = '\n; Aurora Modules \((created|appended)\)\r?\n\[dotnet\]\r?\nproject/assembly_name="Aurora\.Bootstrapper"\r?\n; End Aurora Modules(?:\r?\n|\z)'
    return [regex]::Match($Config.Text, $pattern)
}

function Remove-AuroraOverride($Config) {
    if ($Config.Loader -ne $AuroraAssembly) { return }
    $owned = Get-AuroraOwnedBlock $Config
    if ($owned.Success) {
        $before = $Config.Text.Substring(0, $owned.Index)
        $after = $Config.Text.Substring($owned.Index + $owned.Length)
        foreach ($line in ($after -split '\r?\n')) {
            if ($line -match '^\s*(?:[;#]|$)') { continue }
            if ($line -notmatch '^\s*\[') { $after = "[dotnet]" + [char]10 + $after }
            break
        }
        if ($before.Length -and $after.Length -and $before -notmatch '[\r\n]\z' -and $after -notmatch '^[\r\n]') {
            $before += [char]10
        }
        $rest = $before + $after
        if ($owned.Groups[1].Value -eq 'created' -and $rest.Length -eq 0) {
            [IO.File]::Delete($Config.Path)
        } else {
            Set-AuroraFileBytes $Config.Path ($AuroraUtf8.GetBytes($rest))
        }
    } else { throw 'Unknown loader marker. / 启动标记异常，没有移除文件。' }
}

function Get-AuroraStreamDigest([IO.Stream]$Reader) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Reader)).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-AuroraDigest([string]$File) {
    $stream = [IO.File]::OpenRead($File)
    try { return Get-AuroraStreamDigest $stream }
    finally { $stream.Dispose() }
}

function Invoke-AuroraFileChange([string[]]$SnapshotPaths, [scriptblock]$Action) {
    $original = @{}
    foreach ($file in $SnapshotPaths) {
        Assert-AuroraOrdinaryPath $file
        if ([IO.Directory]::Exists($file)) { throw "Expected a file / 此处应为文件: $file" }
        if ([IO.File]::Exists($file)) {
            $original[$file] = [IO.File]::ReadAllBytes($file)
        }
    }
    try {
        & $Action
    } catch {
        $cause = $_
        $failed = @()
        foreach ($file in $SnapshotPaths) {
            try {
                Assert-AuroraOrdinaryPath $file
                if ($original.ContainsKey($file)) {
                    $buffer = [IO.MemoryStream]::new($original[$file])
                    try { $hash = Get-AuroraStreamDigest $buffer } finally { $buffer.Dispose() }
                    if (-not [IO.File]::Exists($file) -or (Get-AuroraDigest $file) -ne $hash) {
                        Set-AuroraFileBytes $file $original[$file]
                    }
                } elseif ([IO.File]::Exists($file)) {
                    [IO.File]::Delete($file)
                }
            } catch { $failed += $file }
        }
        if ($failed.Count) { throw "Update failed ($cause). Could not restore / 无法恢复以下文件: $($failed -join ', ')" }
        throw $cause
    }
}

function Find-AuroraSteamInstalls {
    $roots = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($regPath in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
        if (Test-Path $regPath) {
            $prop = Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue
            foreach ($val in @($prop.SteamPath, $prop.InstallPath)) {
                if ($val -and (Test-Path -LiteralPath $val)) {
                    [void]$roots.Add(([IO.Path]::GetFullPath(($val -replace '/', '\'))))
                }
            }
        }
    }
    foreach ($drive in [IO.DriveInfo]::GetDrives()) {
        if ($drive.DriveType -ne [IO.DriveType]::Fixed) { continue }
        foreach ($rel in @('Program Files (x86)\Steam', 'Steam', 'SteamLibrary', 'Games\SteamLibrary')) {
            $cand = Join-Path $drive.Name $rel
            if (Test-Path -LiteralPath $cand) { [void]$roots.Add([IO.Path]::GetFullPath($cand)) }
        }
    }
    $libs = [System.Collections.Generic.HashSet[string]]::new($roots, [System.StringComparer]::OrdinalIgnoreCase)
    foreach ($steamRoot in @($roots)) {
        $vdf = Join-Path $steamRoot 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($line in [IO.File]::ReadAllLines($vdf)) {
                if ($line -match '"path"\s+"([^"]+)"') {
                    $libPath = ($Matches[1] -replace '\\\\', '\')
                    if (Test-Path -LiteralPath $libPath) { [void]$libs.Add([IO.Path]::GetFullPath($libPath)) }
                }
            }
        }
    }
    $found = @()
    $seenDirs = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($lib in $libs) {
        $common = if (Test-Path -LiteralPath (Join-Path $lib 'steamapps\common')) { Join-Path $lib 'steamapps\common' } else { Join-Path $lib 'common' }
        foreach ($app in @(
            @{ Id = '3218350'; Edition = 'Retail'; Label = 'Melvor Idle 2' }
            @{ Id = '3794500'; Edition = 'Playtest'; Label = 'Melvor Idle 2 Playtest' }
        )) {
            $folder = $app.Label
            $acf = Join-Path (Split-Path -Parent $common) "appmanifest_$($app.Id).acf"
            if ([IO.File]::Exists($acf)) {
                if ([IO.File]::ReadAllText($acf, $AuroraUtf8) -notmatch '"installdir"\s+"([^"]+)"') { continue }
                $folder = $Matches[1]
                if ($folder -in @('.', '..') -or $folder.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) {
                    throw "Invalid install directory / 游戏安装目录无效: $acf"
                }
            }
            $gamePath = Join-Path $common $folder
            if ((Test-Path -LiteralPath (Join-Path $gamePath 'Melvor2.exe')) -and
                (Test-Path -LiteralPath (Join-Path $gamePath 'data_GamesByMalcs.Melvor2_windows_x86_64')) -and
                $seenDirs.Add([IO.Path]::GetFullPath($gamePath))) {
                $found += [PSCustomObject]@{ Edition = $app.Edition; Label = $app.Label; Path = [IO.Path]::GetFullPath($gamePath) }
            }
        }
    }
    return $found
}

function Read-AuroraRegistry([string]$Path) {
    $records = @{}
    foreach ($line in [IO.File]::ReadAllLines($Path, $AuroraUtf8)) {
        if ($line -cnotmatch '^(Aurora(?:\.Bootstrapper|[A-Za-z0-9]{1,48}))=([A-F0-9]{64})$' -or
            $records.ContainsKey($Matches[1])) {
            throw 'Invalid Aurora installation record. No changes made. / Aurora 安装记录异常，未作更改。'
        }
        $records[$Matches[1]] = $Matches[2]
    }
    if (!$records.ContainsKey($AuroraAssembly) -or $records.Count -lt 2) {
        throw 'Incomplete Aurora installation record. / Aurora 安装记录不完整。'
    }
    return $records
}

function Write-AuroraRegistry([string]$Path, $Records) {
    $rows = foreach ($id in ($Records.Keys | Sort-Object)) { "$id=$($Records[$id])" }
    Set-AuroraFileBytes $Path ($AuroraUtf8.GetBytes(($rows -join [char]10) + [char]10))
}

function Get-AuroraSaveList([string]$Root) {
    $files = @{}
    $todo = [Collections.Generic.Stack[string]]::new()
    $todo.Push($Root)
    while ($todo.Count -gt 0) {
        $dir = $todo.Pop()
        foreach ($entry in Get-ChildItem -LiteralPath $dir -Force -ErrorAction Stop) {
            if ($dir -eq $Root -and $entry.Name -eq 'mods' -and $entry.PSIsContainer) { continue }
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Cannot verify a linked save path '$($entry.FullName)'."
            }
            if ($entry.PSIsContainer) { $todo.Push($entry.FullName); continue }
            $name = $entry.FullName.Substring($Root.Length + 1)
            $files[$name] = "$($entry.Length) $(Get-AuroraDigest $entry.FullName)"
        }
    }
    return $files
}

function Backup-AuroraSaves([string]$Root, [string]$Folder) {
    # New users can have no save folder. Unreadable or invalid roots must abort.
    try { $saveDir = Get-Item -LiteralPath $Root -Force -ErrorAction Stop }
    catch [System.Management.Automation.ItemNotFoundException] { return }
    if (-not $saveDir.PSIsContainer) { throw "Expected the save directory at '$Root'." }
    $Root = [IO.Path]::GetFullPath($Root)
    if ([IO.Path]::GetFullPath($Folder).StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Extract the installer outside the save directory.'
    }
    Assert-AuroraOrdinaryPath $Root
    Assert-AuroraOrdinaryPath $Folder
    $files = Get-AuroraSaveList $Root
    if (-not $files.Count) { return }
    $stamp = (Get-Date -Format 'yyyyMMdd_HHmmss') + '_' + [Guid]::NewGuid().ToString('N')
    $pending = Join-Path $Folder ('.partial_' + $stamp)
    $destination = Join-Path $Folder ('pre_install_' + $stamp)
    [IO.Directory]::CreateDirectory($pending) | Out-Null
    foreach ($name in $files.Keys) {
        $target = Join-Path $pending $name
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
        [IO.File]::Copy((Join-Path $Root $name), $target)
    }
    foreach ($path in @($pending, $Root)) {
        $check = Get-AuroraSaveList $path
        if ($check.Count -ne $files.Count) { throw "Save file list changed while backing up '$Root'." }
        foreach ($name in $files.Keys) {
            if ($files[$name] -ne $check[$name]) { throw "Could not verify save backup for '$name'." }
        }
    }
    [IO.Directory]::Move($pending, $destination)
    Write-Host "[Backup] Verified $($files.Count) save/settings files in $destination" -ForegroundColor Green
}

function Invoke-AuroraTarget([string]$TargetDir) {
    $dir = (Resolve-Path -LiteralPath $TargetDir).ProviderPath.TrimEnd('\')
    if (![IO.File]::Exists("$dir\Melvor2.exe")) { throw "Invalid game folder / 游戏目录无效: $dir" }
    $folder = [IO.MemoryStream]::new($AuroraUtf8.GetBytes($dir.ToUpperInvariant()))
    try { $key = Get-AuroraStreamDigest $folder } finally { $folder.Dispose() }
    $lock = [Threading.Mutex]::new($false, "Local\Melvor2AuroraInstallerV1-$key")
    try {
        try { $acquired = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $acquired = $true }
        if (!$acquired) { throw 'Another Aurora installer is running. / 另一个 Aurora 安装程序正在运行。' }
        try { Update-AuroraTarget $dir } finally { $lock.ReleaseMutex() }
    } finally { $lock.Dispose() }
}

function Update-AuroraTarget([string]$dir) {
    $data = "$dir\data_GamesByMalcs.Melvor2_windows_x86_64"
    $mods = "$dir\mods"
    $registry = "$mods\aurora-v1.txt"
    $mod = "$mods\$ModuleId"
    $core = "$mod\$ModuleId.Core.dll"
    $boot = "$data\$AuroraAssembly.dll"
    $runtime = "$data\$AuroraAssembly.runtimeconfig.json"
    $deps = "$data\$AuroraAssembly.deps.json"
    $link = "$dir\data_Aurora.Bootstrapper_windows_x86_64"
    if (![IO.Directory]::Exists($data)) { throw "Invalid game directory / 游戏目录无效: $dir" }
    if ((Get-AuroraRunningGamePaths).Contains("$dir\Melvor2.exe")) { throw "Close the game / 请先退出游戏 '$dir'." }
    foreach ($path in @($dir, $data, $mods, $mod, $registry, $core, $boot, $runtime, $deps)) {
        Assert-AuroraOrdinaryPath $path
    }
    $config = Get-AuroraOverride "$dir\override.cfg"
    if ($config.Loader -and $config.Loader -cne $AuroraAssembly) {
        throw "Another loader is active ($($config.Loader)). Uninstall it with its original tools first. / 已有其他加载器，请先用原安装工具卸载。"
    }
    $hasLink = Test-AuroraJunction $link $data
    $hasBoot = [IO.File]::Exists($boot)
    $records = @{}
    if ([IO.File]::Exists($registry)) {
        $records = Read-AuroraRegistry $registry
        if ($config.Loader -cne $AuroraAssembly -or !(Get-AuroraOwnedBlock $config).Success -or
            ($hasBoot -and (Get-AuroraDigest $boot) -cne $records[$AuroraAssembly])) {
            throw 'Aurora startup files changed. No changes made. / 检测到 Aurora 启动文件有变动，操作已停止。'
        }
    } elseif ($config.Loader -or $hasLink -or [IO.File]::Exists($boot) -or
              [IO.File]::Exists($runtime) -or [IO.File]::Exists($deps)) {
        throw 'Unregistered startup files found. / 发现未登记的启动文件，已停止。'
    }
    if ($records.ContainsKey($ModuleId)) {
        if ([IO.File]::Exists($core) -and (Get-AuroraDigest $core) -ne $records[$ModuleId]) {
            throw "Modified module file, keeping it / 模块文件已更改，已保留: $core"
        }
    } elseif ($ActionName -eq 'uninstall') {
        Write-Host "$ModuleId not installed / 未安装 '$dir'."
        return
    } elseif ([IO.File]::Exists($core) -or [IO.File]::Exists("$mod\installed.txt")) {
        throw 'Remove the previous installation first. / 请先使用原安装包卸载旧版。'
    }

    $files = @($core, $registry)
    $shared = @($boot, $runtime, $deps, $config.Path)
    if ($ActionName -eq 'uninstall') {
        $records.Remove($ModuleId)
        $last = $records.Count -eq 1
        if ($last) { $files += $shared }
        Invoke-AuroraFileChange $files {
            [IO.File]::Delete($core)
            if ($last) {
                Remove-AuroraOverride $config
                foreach ($file in @($registry, $boot, $runtime, $deps)) { [IO.File]::Delete($file) }
                if ($hasLink) { [IO.Directory]::Delete($link) }
            } else { Write-AuroraRegistry $registry $records }
        }
        if (!$last -and (!$hasBoot -or !$hasLink -or ![IO.File]::Exists($runtime) -or ![IO.File]::Exists($deps))) {
            Write-Warning 'Reinstall a remaining module to restore shared files. / 请重新安装保留的模块以修复启动文件。'
        }
        if ([IO.Directory]::Exists($mod) -and ![IO.Directory]::GetFileSystemEntries($mod).Length) { [IO.Directory]::Delete($mod) }
        Write-Host "[OK] $ModuleId uninstalled / 卸载完成 '$dir'."
        return
    }

    $bootSource = "$PSScriptRoot\$AuroraAssembly.dll"
    Assert-AuroraOrdinaryPath $bootSource
    Assert-AuroraOrdinaryPath $ModuleFile
    $bootHash = Get-AuroraDigest $bootSource
    $moduleHash = Get-AuroraDigest $ModuleFile
    $bootName = [Reflection.AssemblyName]::GetAssemblyName($bootSource)
    $payloadPath = Join-Path $PSScriptRoot 'payload.json'
    Assert-AuroraOrdinaryPath $payloadPath
    $expected = [ordered]@{
        module = $ModuleId
        version = $bootName.Version.ToString()
        runtime = $bootHash
        core = $moduleHash
    }
    $record = ($expected | ConvertTo-Json -Compress) + [char]10
    if (![IO.File]::Exists($payloadPath) -or [IO.File]::ReadAllText($payloadPath, $AuroraUtf8) -cne $record) {
        throw 'Missing or mismatched package manifest. / 安装包清单缺失或内容不匹配，请重新解压完整安装包。'
    }
    if ($bootName.Name -cne $AuroraAssembly -or $bootName.Version.Major -ne 1) {
        throw 'Incorrect Aurora runtime. / Aurora 启动组件版本不匹配。'
    }
    # A missing DLL has no trustworthy version. Restore only its recorded build.
    if (!$hasBoot -and $records.Count -gt 0 -and $records[$AuroraAssembly] -cne $bootHash) {
        throw 'Use the original runtime package or uninstall the modules first. / 请用原版启动组件修复，或先卸载已登记的模块。'
    }
    if ($hasBoot) {
        $installed = [Reflection.AssemblyName]::GetAssemblyName($boot)
        if ($installed.Name -cne $AuroraAssembly -or $installed.Version.Major -ne 1) {
            throw 'Unsupported Aurora runtime. / 不支持此 Aurora 启动组件版本。'
        }
        if ($installed.Version -eq $bootName.Version -and $records[$AuroraAssembly] -cne $bootHash) {
            throw 'Different runtime builds share one version. / 相同版本的启动组件内容不一致，已停止。'
        }
        if ($installed.Version -ge $bootName.Version) {
            $bootSource = $boot
            $bootName = $installed
            $bootHash = $records[$AuroraAssembly]
        }
    }
    $bootKey = "$AuroraAssembly/$($bootName.Version.ToString(3))"
    $files += $shared
    $VanillaRuntimeCfg = "$data\GamesByMalcs.Melvor2.runtimeconfig.json"
    $VanillaDepsPath = "$data\GamesByMalcs.Melvor2.deps.json"
    Assert-AuroraOrdinaryPath $VanillaRuntimeCfg
    Assert-AuroraOrdinaryPath $VanillaDepsPath
    $null = [IO.File]::ReadAllText($VanillaRuntimeCfg, $AuroraUtf8) | ConvertFrom-Json
    $DepsObj = [IO.File]::ReadAllText($VanillaDepsPath, $AuroraUtf8) | ConvertFrom-Json
    if (!$DepsObj.runtimeTarget.name) { throw "Invalid runtime target / 游戏运行时配置无效: $VanillaDepsPath" }
    $TargetGraph = $DepsObj.targets.($DepsObj.runtimeTarget.name)
    $BootEntry = [PSCustomObject]@{ runtime = [PSCustomObject]@{ 'Aurora.Bootstrapper.dll' = [PSCustomObject]@{} } }
    $TargetGraph | Add-Member -NotePropertyName $bootKey -NotePropertyValue $BootEntry -Force
    if ($DepsObj.PSObject.Properties["libraries"]) {
        $LibEntry = [PSCustomObject]@{ type = "project"; serviceable = $false; sha512 = "" }
        $DepsObj.libraries | Add-Member -NotePropertyName $bootKey -NotePropertyValue $LibEntry -Force
    }
    $depsBytes = $AuroraUtf8.GetBytes(($DepsObj | ConvertTo-Json -Depth 64))
    if ($ModuleId -ceq 'AuroraSuite') {
        Backup-AuroraSaves (Join-Path $env:APPDATA 'Games By Malcs\Melvor Idle 2') (Join-Path $PSScriptRoot 'save-backups')
    }
    $created = @($mod, $mods) | Where-Object { ![IO.Directory]::Exists($_) }
    try {
      [IO.Directory]::CreateDirectory($mod) | Out-Null
      Invoke-AuroraFileChange $files {
        Set-AuroraFileBytes $core ([IO.File]::ReadAllBytes($ModuleFile))
        if ($bootSource -ne $boot) { Set-AuroraFileBytes $boot ([IO.File]::ReadAllBytes($bootSource)) }
        Set-AuroraFileBytes $runtime ([IO.File]::ReadAllBytes($VanillaRuntimeCfg))
        Set-AuroraFileBytes $deps $depsBytes
        $records[$ModuleId] = Get-AuroraDigest $core
        $records[$AuroraAssembly] = Get-AuroraDigest $boot
        if ($records[$ModuleId] -cne $moduleHash -or $records[$AuroraAssembly] -cne $bootHash) {
            throw 'Package changed during installation. / 安装过程中组件已变化，正在恢复。'
        }
        Write-AuroraRegistry $registry $records
        Write-AuroraOverride $config
        if (!$hasLink) {
            $target = if ($PSVersionTable.PSVersion.Major -eq 5) { [Management.Automation.WildcardPattern]::Escape($data) } else { $data }
            New-Item -ItemType Junction -Path $link -Target $target | Out-Null
        }
      }
    } catch {
        foreach ($path in $created) {
            Assert-AuroraOrdinaryPath $path
            if ([IO.Directory]::Exists($path) -and ![IO.Directory]::GetFileSystemEntries($path).Length) {
                [IO.Directory]::Delete($path)
            }
        }
        throw
    }
    Write-Host "[OK] $ModuleId installed / 安装完成 -> $dir"
}

if (![string]::IsNullOrWhiteSpace($GameDir)) {
    Invoke-AuroraTarget $GameDir
    exit 0
}

Write-Host "========================================================"
Write-Host " Melvor2Aurora / $ModuleId ($ActionName)"
Write-Host "========================================================"
$detected = @(Find-AuroraSteamInstalls)
$targets = @()
if ($Target) {
    $selected = @($detected | Where-Object { $Target -eq 'All' -or $_.Edition -eq $Target })
    if (!$selected.Count -or ($Target -ne 'All' -and $selected.Count -ne 1)) {
        throw 'No unique game folder found. Use -GameDir. / 无法确定游戏目录，请使用 -GameDir。'
    }
    foreach ($edition in $selected) { Invoke-AuroraTarget $edition.Path }
    exit 0
}
if ($detected.Count -gt 0) {
    Write-Host "Detected installations / 检测到的游戏目录"
    for ($i = 0; $i -lt $detected.Count; $i++) {
        Write-Host ("  [{0}] {1} - {2}" -f ($i + 1), $detected[$i].Label, $detected[$i].Path)
    }
    if ($detected.Count -gt 1) {
        Write-Host "  [A] All installations / 全部安装目录"
    }
    Write-Host "  [M] Enter folder manually / 手动输入目录"
    Write-Host "  [Q] Cancel / 取消"
    $defaultHint = if ($detected.Count -eq 1) { '1' } else { 'Q' }
    $choice = (Read-Host "Select target / 请选择目录 [$defaultHint]").Trim()
    if ([string]::IsNullOrEmpty($choice)) { $choice = $defaultHint }
    if ($choice -match '^[Qq]$') { Write-Host "Cancelled / 已取消"; exit 0 }
    elseif ($choice -match '^[Aa]$' -and $detected.Count -gt 1) {
        $targets = $detected | ForEach-Object { $_.Path }
    }
    elseif ($choice -match '^[Mm]$') {
        $manual = (Read-Host 'Game folder / 请输入包含 Melvor2.exe 的目录').Trim().Trim('"')
        if ([string]::IsNullOrWhiteSpace($manual)) { throw 'No directory specified. / 未指定游戏目录。' }
        $targets = @($manual)
    }
    elseif ($choice -match '^\d+$' -and [int]$choice -ge 1 -and [int]$choice -le $detected.Count) {
        $targets = @($detected[[int]$choice - 1].Path)
    }
    else {
        throw "Invalid selection / 选项无效: '$choice'"
    }
} else {
    Write-Host "Steam game not found / 未找到游戏，请手动指定目录"
    $manual = (Read-Host 'Game folder / 请输入包含 Melvor2.exe 的目录').Trim().Trim('"')
    if ([string]::IsNullOrWhiteSpace($manual)) { throw 'No directory specified. / 未指定游戏目录。' }
    $targets = @($manual)
}

foreach ($t in $targets) {
    Invoke-AuroraTarget $t
}
