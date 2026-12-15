#requires -Version 5.1
<#
  Import-FromSource.ps1 - 按 ImportMap.ps1 清单从只读源把 Android 客户端源码复制到本仓库。
  默认拒绝覆盖非空目标；-Force 时先备份仓库内允许修改的文件，再只删除本仓库内的四个导入目录后重新复制并恢复。
#>
param(
    [string]$ZdAppRoot  = '',
    [string]$ZirconRoot = '',
    [string]$RepoRoot   = (Split-Path -Parent $PSScriptRoot),
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ImportMap.ps1')

if (-not $ZdAppRoot)  { $ZdAppRoot  = $script:Mud3DefaultZdAppRoot }
if (-not $ZirconRoot) { $ZirconRoot = $script:Mud3DefaultZirconRoot }
$allowed = @($script:Mud3AllowedModified)

try {
    $files = @(Get-Mud3ImportFileList -ZdAppRoot $ZdAppRoot -ZirconRoot $ZirconRoot)
}
catch {
    Write-Output $_.Exception.Message
    exit 1
}

$repoFull = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
$zdFull   = [System.IO.Path]::GetFullPath($ZdAppRoot).TrimEnd('\')
$zirFull  = [System.IO.Path]::GetFullPath($ZirconRoot).TrimEnd('\')

$importDirs = @('ZirconDroidApp', 'Client', 'LibraryCore', 'RenderingCore')

# 预检：目标目录已存在且非空、未给 -Force → 拒绝，不复制任何文件
if (-not $Force) {
    foreach ($d in $importDirs) {
        $dest = Join-Path $repoFull $d
        if (Test-Path -LiteralPath $dest -PathType Container) {
            $children = @(Get-ChildItem -LiteralPath $dest -Force -ErrorAction SilentlyContinue)
            if ($children.Count -gt 0) {
                Write-Output "ERROR dest_not_empty $dest"
                exit 2
            }
        }
    }
}

function Test-Mud3PathOverlap {
    param([string]$A, [string]$B)
    if ($A -ieq $B) { return $true }
    if ($A.StartsWith($B + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    if ($B.StartsWith($A + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $false
}

# 安全护栏：目标仓库与源目录不得互相包含（在删除/写入之前检查）
if ((Test-Mud3PathOverlap $repoFull $zdFull) -or (Test-Mud3PathOverlap $repoFull $zirFull)) {
    Write-Output 'ERROR repo_overlaps_source'
    exit 3
}

$restoreDir = $null
$restoreRel = New-Object System.Collections.Generic.List[string]
$copyFailed = $false
$restoreFailed = $false

try {
    if ($Force) {
        # -Force 会删除四个导入目录；先备份仓库内允许修改的文件（例如已定制的 csproj）
        $restoreDir = Join-Path ([System.IO.Path]::GetTempPath()) ('mud3-restore-' + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $restoreDir -Force | Out-Null
        foreach ($rel in $allowed) {
            $existing = Join-Path $repoFull $rel
            if (Test-Path -LiteralPath $existing -PathType Leaf) {
                $backup = Join-Path $restoreDir $rel
                $backupParent = Split-Path -Parent $backup
                if (-not (Test-Path -LiteralPath $backupParent -PathType Container)) {
                    New-Item -ItemType Directory -Path $backupParent -Force | Out-Null
                }
                Copy-Item -LiteralPath $existing -Destination $backup -Force
                $restoreRel.Add($rel)
            }
        }
        foreach ($d in $importDirs) {
            $dest = Join-Path $repoFull $d
            if (Test-Path -LiteralPath $dest) {
                Remove-Item -LiteralPath $dest -Recurse -Force
            }
        }
    }

    foreach ($f in $files) {
        $dest = Join-Path $repoFull $f.DestRel
        try {
            $parent = Split-Path -Parent $dest
            if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            Copy-Item -LiteralPath $f.SourcePath -Destination $dest -Force
        }
        catch {
            Write-Output ("ERROR copy_failed " + $f.DestRel + " " + $_.Exception.Message)
            $copyFailed = $true
            break
        }
    }
}
finally {
    if ($restoreDir -and (Test-Path -LiteralPath $restoreDir -PathType Container)) {
        foreach ($rel in $restoreRel) {
            $backup = Join-Path $restoreDir $rel
            $dest = Join-Path $repoFull $rel
            try {
                $parent = Split-Path -Parent $dest
                if (-not (Test-Path -LiteralPath $parent -PathType Container)) {
                    New-Item -ItemType Directory -Path $parent -Force | Out-Null
                }
                Copy-Item -LiteralPath $backup -Destination $dest -Force
                Write-Output ("RESTORED_MODIFIED " + $rel)
            }
            catch {
                Write-Output ("ERROR restore_failed " + $rel + " " + $_.Exception.Message)
                $restoreFailed = $true
            }
        }
        Remove-Item -LiteralPath $restoreDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($copyFailed -or $restoreFailed) { exit 1 }

foreach ($u in @('C1', 'C2', 'C3', 'C4', 'C5', 'C6', 'C7', 'C8')) {
    $items = @($files | Where-Object { $_.Unit -eq $u })
    $unitBytes = [long](($items | Measure-Object -Property Length -Sum).Sum)
    Write-Output ("UNIT $u files=$($items.Count) bytes=$unitBytes")
}
$totalBytes = [long](($files | Measure-Object -Property Length -Sum).Sum)
Write-Output ("IMPORT OK files=$($files.Count) bytes=$totalBytes")
exit 0
