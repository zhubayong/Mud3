#requires -Version 5.1
<#
  Verify-Import.ps1 - 逐文件 SHA256 比对源与复制件，检查导入目录中没有清单之外的 EXTRA 文件，
  并对允许修改的文件 ZirconDroidApp\ZirconDroidApp.csproj、ZirconDroidApp\AndroidHost.cs 做必须/禁止内容断言。
#>
param(
    [string]$ZdAppRoot  = '',
    [string]$ZirconRoot = '',
    [string]$RepoRoot   = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ImportMap.ps1')

if (-not $ZdAppRoot)  { $ZdAppRoot  = $script:Mud3DefaultZdAppRoot }
if (-not $ZirconRoot) { $ZirconRoot = $script:Mud3DefaultZirconRoot }

try {
    $files = @(Get-Mud3ImportFileList -ZdAppRoot $ZdAppRoot -ZirconRoot $ZirconRoot)
}
catch {
    Write-Output $_.Exception.Message
    exit 1
}

$repoFull = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
$allowed  = @($script:Mud3AllowedModified)
$missing = 0
$mismatch = 0
$extra = 0
$needs = 0
$modifiedAllowed = 0

$manifest = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

foreach ($f in $files) {
    [void]$manifest.Add($f.DestRel)
    $dest = Join-Path $repoFull $f.DestRel
    if (-not (Test-Path -LiteralPath $dest -PathType Leaf)) {
        Write-Output ("MISSING " + $f.DestRel)
        $missing++
        continue
    }
    $srcHash = (Get-FileHash -LiteralPath $f.SourcePath -Algorithm SHA256).Hash
    $dstHash = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash

    $isAllowed = $false
    foreach ($a in $allowed) {
        if ($a -ieq $f.DestRel) { $isAllowed = $true; break }
    }

    if ($isAllowed) {
        $contentOk = $true
        if ($srcHash -eq $dstHash) {
            $contentOk = $false
        }
        else {
            try {
                $content = [System.IO.File]::ReadAllText($dest, [System.Text.Encoding]::UTF8)
                if ($f.DestRel -ieq 'ZirconDroidApp\ZirconDroidApp.csproj') {
                    foreach ($marker in @('..\Client\**\*.cs', '..\LibraryCore\LibraryCore.csproj', '..\RenderingCore\RenderingCore.csproj')) {
                        if ($content.IndexOf($marker, [System.StringComparison]::Ordinal) -lt 0) { $contentOk = $false }
                    }
                    foreach ($marker in @('Mud3_Source\Strata-Qwen-buddy', 'Mud3_Source\ZDApp')) {
                        if ($content.IndexOf($marker, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) { $contentOk = $false }
                    }
                }
                elseif ($f.DestRel -ieq 'ZirconDroidApp\AndroidHost.cs') {
                    if ($content.IndexOf('_newAccountPassword = string.Empty;', [System.StringComparison]::Ordinal) -lt 0) { $contentOk = $false }
                    if ($content -match '_newAccountPassword\s*=\s*"[^"]+"') { $contentOk = $false }
                }
                else {
                    $contentOk = $false
                }
            }
            catch {
                $contentOk = $false
            }
        }
        if ($contentOk) {
            Write-Output ("MODIFIED_ALLOWED " + $f.DestRel)
            $modifiedAllowed++
        }
        else {
            Write-Output ("NEEDS_MODIFICATION " + $f.DestRel)
            $needs++
        }
        continue
    }

    if ($srcHash -ne $dstHash) {
        Write-Output ("MISMATCH " + $f.DestRel)
        $mismatch++
    }
}

$importDirs = @('ZirconDroidApp', 'Client', 'LibraryCore', 'RenderingCore')
$extrasFound = New-Object System.Collections.Generic.List[string]
foreach ($d in $importDirs) {
    $root = Join-Path $repoFull $d
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
    $rootFull = [System.IO.Path]::GetFullPath($root).TrimEnd('\')
    Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object {
        $relFromRoot = $_.FullName.Substring($rootFull.Length + 1)
        if (Test-Mud3ExcludedDirectorySegment $relFromRoot) { return }
        $rel = $d + '\' + $relFromRoot
        if (-not $manifest.Contains($rel)) { $extrasFound.Add($rel) }
    }
}

$sortedExtras = New-Object System.Collections.Generic.List[string]
foreach ($e in $extrasFound) {
    $i = $sortedExtras.Count - 1
    while ($i -ge 0 -and [System.StringComparer]::OrdinalIgnoreCase.Compare($sortedExtras[$i], $e) -gt 0) {
        $i--
    }
    $sortedExtras.Insert($i + 1, $e)
}
foreach ($e in $sortedExtras) {
    Write-Output ("EXTRA " + $e)
    $extra++
}

if ($missing -eq 0 -and $mismatch -eq 0 -and $extra -eq 0 -and $needs -eq 0) {
    Write-Output ("VERIFY_IMPORT PASS files=$($files.Count) modified_allowed=$modifiedAllowed")
    exit 0
}
Write-Output ("VERIFY_IMPORT FAIL missing=$missing mismatch=$mismatch extra=$extra needs=$needs")
exit 1
