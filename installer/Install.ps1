[CmdletBinding()]
param(
    [string]$GamePath,
    [ValidateSet('Menu','Install','Uninstall','Restore','Check')][string]$Action = 'Install',
    [switch]$Launcher
)
if ($Launcher -and -not $PSBoundParameters.ContainsKey('Action')) {
    $Action = 'Menu'
}
$ErrorActionPreference = 'Stop'
$PackageRoot = $PSScriptRoot
function Hash([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose(); $stream.Dispose() }
}
function Assert-Stopped {
    if (Get-Process -Name 'Death Must Die' -ErrorAction SilentlyContinue) { throw '请先退出 Death Must Die，再安装、卸载或恢复。' }
}
function Safe-Path([string]$Root,[string]$Relative) {
    if ([IO.Path]::IsPathRooted($Relative) -or $Relative.Contains(':')) { throw "不是有效的相对路径：$Relative" }
    $full = [IO.Path]::GetFullPath((Join-Path $Root $Relative))
    $prefix = $Root.TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw "路径超出目标目录：$Relative" }
    for ($current = $full; $current.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase); $current = [IO.Path]::GetDirectoryName($current)) {
        $item = Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "不支持链接目录或文件：$current" }
    }
    return $full
}
function Find-GamePaths {
    $found = @()
    $steamRoots = @()
    foreach ($key in @('HKCU:\Software\Valve\Steam','HKLM:\SOFTWARE\WOW6432Node\Valve\Steam')) {
        if (Test-Path $key) {
            $entry = Get-ItemProperty $key
            foreach ($field in @('SteamPath','InstallPath')) { if ($entry.$field) { $steamRoots += $entry.$field } }
        }
    }
    foreach ($steam in ($steamRoots | Select-Object -Unique)) {
        $libraries = @($steam)
        $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw),'"path"\s+"([^"]+)"')) {
                $libraries += $m.Groups[1].Value.Replace('\\','\')
            }
        }
        foreach ($library in $libraries) { $found += Join-Path $library 'steamapps\common\Death Must Die' }
    }
    $found += (Get-Location).Path
    $found += (Split-Path -Parent $PackageRoot)
    $found | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'Death Must Die.exe') -PathType Leaf } |
        ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') } | Sort-Object -Unique
}

function Read-Input([string]$Prompt) {
    if ([Console]::IsInputRedirected) {
        Write-Host $Prompt
        return [Console]::ReadLine()
    }
    return Read-Host $Prompt
}

function Find-Game {
    $valid = @(Find-GamePaths)
    if ($valid.Count -eq 1) { return $valid[0] }
    if ($valid.Count -gt 1) {
        Write-Host ('找到多个目录，请输入目标游戏的完整路径：' + ($valid -join '、'))
    }
    return Read-Input '请输入游戏目录（包含 Death Must Die.exe 的文件夹）'
}

function Restore-Entries([string]$GamePath, $Entries, [string]$Backup) {
    foreach ($entry in $Entries) {
        $dest = Safe-Path $GamePath $entry.path
        if ($entry.existed) {
            $source = Safe-Path (Join-Path $Backup 'original') $entry.path
            if ((Hash $source) -ne $entry.originalHash) { throw "备份校验失败：$($entry.path)" }
            [IO.Directory]::CreateDirectory((Split-Path -Parent $dest)) | Out-Null
            Copy-Item -LiteralPath $source -Destination $dest -Force
        } elseif (Test-Path -LiteralPath $dest -PathType Leaf) {
            Remove-Item -LiteralPath $dest -Force
        } elseif (Test-Path -LiteralPath $dest) {
            throw "目标已不是文件：$($entry.path)"
        }
    }
}

function Resolve-GameDirectory([string]$Path) {
    if (-not $Path) { $Path = Find-Game }
    if ([string]::IsNullOrWhiteSpace($Path)) { throw '未选择游戏目录。' }
    $full = [IO.Path]::GetFullPath($Path.Trim().Trim('"')).TrimEnd('\')
    if (-not (Test-Path -LiteralPath (Join-Path $full 'Death Must Die.exe') -PathType Leaf) -or
        -not (Test-Path -LiteralPath (Join-Path $full 'Death Must Die_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)) {
        throw '所选目录不是受支持的 Windows Mono 版 Death Must Die 游戏目录。'
    }
    return $full
}

function Get-ActiveRecords([string]$GamePath, [string]$BackupRoot, $Known) {
    $directories = @(Get-ChildItem -LiteralPath $BackupRoot -Directory -ErrorAction SilentlyContinue | Sort-Object Name)
    foreach ($dir in $directories) {
        $candidate = Join-Path $dir.FullName 'state.json'
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        $statePath = Safe-Path $BackupRoot ($dir.Name + '/state.json')
        $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($state.status -ne 'installed') { continue }
        if ($state.gamePath -ne $GamePath) { throw '备份记录的游戏目录不匹配。' }
        $seen = @{}
        foreach ($entry in $state.files) {
            if (-not $Known.ContainsKey($entry.path) -or $seen.ContainsKey($entry.path)) { throw "无法识别备份记录中的文件：$($entry.path)" }
            if ($entry.existed -isnot [bool] -or $entry.installedHash -notmatch '^[a-f0-9]{64}$' -or
                ($entry.existed -and $entry.originalHash -notmatch '^[a-f0-9]{64}$')) {
                throw "备份记录中的文件校验信息无效：$($entry.path)"
            }
            $seen[$entry.path] = $true
        }
        [pscustomobject]@{ Path=$statePath; Directory=$dir.FullName; State=$state }
    }
}

function Has-OtherMods([string]$GamePath, $Known) {
    foreach ($folder in @('BepInEx/plugins','BepInEx/patchers')) {
        $path = Safe-Path $GamePath $folder
        if (-not (Test-Path -LiteralPath $path -PathType Container)) { continue }
        foreach ($file in (Get-ChildItem -LiteralPath $path -Recurse -Force)) {
            if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $true }
            if ($file.PSIsContainer) { continue }
            $relative = $file.FullName.Substring($GamePath.Length + 1).Replace('\','/')
            if (-not $Known.ContainsKey($relative)) { return $true }
        }
    }
    return $false
}

function Undo-Installation([string]$GamePath, [string]$BackupRoot, $Known, [switch]$LatestOnly) {
    Assert-Stopped
    $records = @(Get-ActiveRecords $GamePath $BackupRoot $Known)
    if ($records.Count -eq 0) { throw '未找到本安装包的有效安装记录。请确认游戏目录与安装时一致。' }
    if ($LatestOnly) { $records = @($records[-1]) }

    $plan = [ordered]@{}
    foreach ($record in $records) {
        foreach ($entry in $record.State.files) {
            $path = $entry.path
            if ($plan.Contains($path)) {
                if (-not $entry.existed -or $entry.originalHash -ne $plan[$path].InstalledHash) {
                    throw "多次安装之间这个文件曾被更改：$path。可在 Start.cmd 菜单中先撤销最近一次安装。"
                }
                $plan[$path].InstalledHash = $entry.installedHash
            } else {
                $plan[$path] = [pscustomobject]@{
                    Original=$entry; Backup=$record.Directory; InstalledHash=$entry.installedHash
                }
            }
        }
    }

    $keepLoader = Has-OtherMods $GamePath $Known
    $writes = @()
    foreach ($path in $plan.Keys) {
        $item = $plan[$path]
        if ($keepLoader -and $Known[$path].kind -eq 'runtime' -and -not $item.Original.existed) { continue }
        $dest = Safe-Path $GamePath $path
        if (-not (Test-Path -LiteralPath $dest -PathType Leaf) -or (Hash $dest) -ne $item.InstalledHash) {
            throw "安装后文件已变化，已停止操作以保留现有内容：$path"
        }
        if ($item.Original.existed) {
            $source = Safe-Path (Join-Path $item.Backup 'original') $path
            if ((Hash $source) -ne $item.Original.originalHash) { throw "备份校验失败：$path" }
        }
        $writes += [pscustomobject]@{ Item=$item; Path=$dest; Previous=[IO.File]::ReadAllBytes($dest) }
    }
    $stateWrites = @()
    $fileWrites = @()
    try {
        foreach ($write in $writes) {
            $fileWrites += $write
            Restore-Entries $GamePath @($write.Item.Original) $write.Item.Backup
        }
        foreach ($record in $records) {
            $stateWrites += [pscustomobject]@{ Path=$record.Path; Previous=[IO.File]::ReadAllBytes($record.Path) }
            $record.State.status = if ($LatestOnly) { 'restored' } else { 'uninstalled' }
            $record.State | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $record.Path -Encoding UTF8
        }
    } catch {
        $reason = $_.Exception.Message
        $failed = @()
        foreach ($write in ($fileWrites + $stateWrites)) {
            try { [IO.File]::WriteAllBytes($write.Path, $write.Previous) }
            catch { $failed += $write.Path }
        }
        if ($failed.Count) { throw "操作失败，以下文件未能回滚：$($failed -join '、')。原因：$reason" }
        throw "操作未完成，已撤销本次写入。原因：$reason"
    }
    if ($LatestOnly) { Write-Host '恢复完成，已撤销最近一次安装。' -ForegroundColor Green }
    else { Write-Host '卸载完成，已还原本包安装前的文件状态。' -ForegroundColor Green }
    if ($keepLoader) { Write-Host '检测到其他 MOD，已保留共用加载器。' -ForegroundColor Yellow }
}

function Invoke-Operation([string]$GamePath, [string]$Action, $Manifest) {
    $backupRoot = Safe-Path $GamePath 'DMD-Chinese-Backups'
    Write-Host "游戏目录  $GamePath" -ForegroundColor Cyan
    if ($Action -in @('Restore','Uninstall')) {
        $known = @{}
        foreach ($file in $Manifest.files) { $known[$file.path] = $file }
        Undo-Installation $GamePath $backupRoot $known -LatestOnly:($Action -eq 'Restore')
        return
    }
    $changes = @()
    foreach ($file in $manifest.files) {
        $src = Safe-Path (Join-Path $PackageRoot 'payload') $file.path
        $dest = Safe-Path $GamePath $file.path
        if (Test-Path -LiteralPath $dest -PathType Container) { throw "目标文件路径被文件夹占用：$($file.path)" }
        if (-not (Test-Path -LiteralPath $src -PathType Leaf) -or (Hash $src) -ne $file.sha256) { throw "安装包文件缺失或损坏：$($file.path)" }
        $exists = Test-Path -LiteralPath $dest -PathType Leaf
        $oldHash = if ($exists) { Hash $dest } else { $null }
        if ($exists -and $oldHash -eq $file.sha256) { continue }
        if ($exists -and $file.kind -eq 'runtime') {
            throw "已有不同版本的加载器文件：$($file.path)。为避免影响其他 MOD，安装已停止。请先协调现有加载器版本；不要直接删除其他 MOD。"
        }
        $changes += [pscustomobject]@{path=$file.path;existed=$exists;originalHash=$oldHash;installedHash=$file.sha256}
    }
    Write-Host "汉化版本：$($manifest.version)；需要写入 $($changes.Count) 个文件。"
    if ($Action -eq 'Check') { Write-Host '检查通过，未修改游戏文件。' -ForegroundColor Green; return }
    Assert-Stopped
    if ($changes.Count -eq 0) { Write-Host '所有汉化和加载器文件均已安装，无需重复安装。' -ForegroundColor Green; return }
    $backup = Join-Path $backupRoot ((Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    [IO.Directory]::CreateDirectory($backup) | Out-Null
    foreach ($entry in $changes) {
        if ($entry.existed) {
            $saved = Safe-Path (Join-Path $backup 'original') $entry.path
            [IO.Directory]::CreateDirectory((Split-Path -Parent $saved)) | Out-Null
            Copy-Item -LiteralPath (Safe-Path $GamePath $entry.path) -Destination $saved
            if ((Hash $saved) -ne $entry.originalHash) { throw "备份校验失败：$($entry.path)" }
        }
    }
    $state = [pscustomobject]@{gamePath=$GamePath;version=$manifest.version;status='prepared';files=$changes}
    $statePath = Join-Path $backup 'state.json'
    $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath -Encoding UTF8
    $written = @()
    try {
        foreach ($entry in $changes) {
            $dest = Safe-Path $GamePath $entry.path
            [IO.Directory]::CreateDirectory((Split-Path -Parent $dest)) | Out-Null
            $written += $entry
            Copy-Item -LiteralPath (Safe-Path (Join-Path $PackageRoot 'payload') $entry.path) -Destination $dest -Force
            if ((Hash $dest) -ne $entry.installedHash) { throw "写入校验失败：$($entry.path)" }
        }
        $state.status = 'installed'
        $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath -Encoding UTF8
    } catch {
        $reason = $_
        Restore-Entries $GamePath $written $backup
        $state.status = 'rolled-back'
        $state | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $statePath -Encoding UTF8
        throw "安装失败，已回滚已写入文件。原因：$reason"
    }
    Write-Host '汉化安装成功！现在可以从 Steam 正常启动游戏。' -ForegroundColor Green
    Write-Host "备份目录：$backup"
}

function Invoke-ForGame([string]$GamePath, [string]$Action, $Manifest) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $key = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($GamePath.ToUpperInvariant()))).Replace('-','')
    } finally {
        $sha.Dispose()
    }
    $mutex = [Threading.Mutex]::new($false, "Local\DMD-Chinese-$key")
    $locked = $false
    try {
        try { $locked = $mutex.WaitOne(0) }
        catch [Threading.AbandonedMutexException] { $locked = $true }
        if (-not $locked) { throw '另一个终端正在处理此游戏目录，请稍后重试。' }
        Invoke-Operation $GamePath $Action $Manifest
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}

function Show-Menu([string]$Selected, $Manifest) {
    if (-not $Selected) {
        $found = @(Find-GamePaths)
        if ($found.Count -eq 1) { $Selected = $found[0] }
    }
    $operations = @{ '1'='Install'; '2'='Uninstall'; '3'='Check'; '5'='Restore' }
    $first = $true
    while ($true) {
        if ($first -or [Console]::IsOutputRedirected) {
            Write-Host ''
            Write-Host 'Death Must Die  |  简体中文汉化' -ForegroundColor Cyan
            Write-Host "汉化 $($Manifest.version)  ·  装备提示框 $($Manifest.tooltipVersion)"
            $display = if ($Selected) { $Selected } else { '尚未选择。执行操作时可输入路径。' }
            Write-Host "游戏目录  $display" -ForegroundColor DarkCyan
        }
        $first = $false
        Write-Host ''
        Write-Host '  [1] 一键安装' -ForegroundColor Green
        Write-Host '  [2] 一键卸载' -ForegroundColor Yellow
        Write-Host '  [3] 检查安装'
        Write-Host '  [4] 切换游戏目录'
        Write-Host '  [5] 撤销最近一次安装'
        Write-Host '  [0] 退出'
        Write-Host ''
        $choice = Read-Input '请选择并按 Enter'
        if ($null -eq $choice -or $choice.Trim() -eq '0') { return }
        $choice = $choice.Trim()
        try {
            if ($choice -eq '4') {
                $typed = Read-Input '请输入新的游戏目录，直接回车保留当前目录'
                if ($typed) {
                    $Selected = Resolve-GameDirectory $typed
                    Write-Host "已选择  $Selected" -ForegroundColor Cyan
                }
            } elseif ($operations.ContainsKey($choice)) {
                $Selected = Resolve-GameDirectory $Selected
                Invoke-ForGame $Selected $operations[$choice] $Manifest
            } else {
                Write-Host '请输入菜单中的数字。' -ForegroundColor Yellow
            }
        } catch {
            Write-Host ("操作失败：" + $_.Exception.Message) -ForegroundColor Red
        }
    }
}

try {
    $manifest = Get-Content -LiteralPath (Join-Path $PackageRoot 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $manifest.version -or -not $manifest.files) { throw '安装清单缺失或损坏。' }
    $knownPaths = @{}
    foreach ($file in $manifest.files) {
        if (-not $file.path -or $file.sha256 -notmatch '^[a-f0-9]{64}$' -or
            $file.kind -notin @('translation','runtime') -or $knownPaths.ContainsKey($file.path)) {
            throw '安装清单中的文件记录无效。'
        }
        $knownPaths[$file.path] = $true
    }
    if ($Action -eq 'Menu') {
        Show-Menu $GamePath $manifest
    } else {
        Invoke-ForGame (Resolve-GameDirectory $GamePath) $Action $manifest
    }
    exit 0
} catch {
    Write-Host ("操作失败：" + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
