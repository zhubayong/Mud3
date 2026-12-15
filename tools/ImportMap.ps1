#requires -Version 5.1
<#
  ImportMap.ps1 - 复制清单的单一真相源（被 Import-FromSource.ps1 / Verify-Import.ps1 dot-source）。
  只读源目录；不执行复制。清单规则对应 01_plan.md 2.1 节 C1~C8。
#>

# 默认源路径常量
$script:Mud3DefaultZdAppRoot  = 'D:\Mud3_Source\ZDApp'
$script:Mud3DefaultZirconRoot = 'D:\Mud3_Source\Strata-Qwen-buddy\Mud3-2027-交付-0-2期-DSH-261111\Zircon_source - add_python\Zircon'

# 复制后允许与源不一致的文件（REPO 相对路径，反斜杠分隔）
# csproj 使用相对路径/签名覆盖；AndroidHost.cs 移除测试钩子的默认明文密码
$script:Mud3AllowedModified = @('ZirconDroidApp\ZirconDroidApp.csproj', 'ZirconDroidApp\AndroidHost.cs')

function Get-Mud3FullPath {
    param([Parameter(Mandatory)][string]$Path)
    return [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
}

function Test-Mud3ExcludedDirectorySegment {
    param([Parameter(Mandatory)][string]$RelativePath)
    $segments = $RelativePath -split '[\\/]'
    # 只检查目录段（最后一段是文件名），按段精确匹配，避免误伤 Combine 之类的名字
    for ($i = 0; $i -lt ($segments.Length - 1); $i++) {
        $s = $segments[$i]
        if ($s -ieq 'bin' -or $s -ieq 'obj' -or $s -ieq '.vs') { return $true }
    }
    return $false
}

function Get-Mud3ImportFileList {
    [CmdletBinding()]
    [OutputType([pscustomobject[]])]
    param(
        [Parameter(Mandatory)][string]$ZdAppRoot,
        [Parameter(Mandatory)][string]$ZirconRoot
    )

    if (-not (Test-Path -LiteralPath $ZdAppRoot -PathType Container)) {
        throw "ERROR source_missing $ZdAppRoot"
    }
    if (-not (Test-Path -LiteralPath $ZirconRoot -PathType Container)) {
        throw "ERROR source_missing $ZirconRoot"
    }

    $zdRoot  = Get-Mud3FullPath $ZdAppRoot
    $zirRoot = Get-Mud3FullPath $ZirconRoot

    $all = New-Object System.Collections.Generic.List[object]

    # C1: ZDAPP 根目录白名单
    # autologin.txt.sample 含明文测试凭据，禁止复制入库（见 .gitignore）
    $c1 = @(
        'AndroidHost.cs', 'DataBootstrap.cs', 'InstallResultReceiver.cs', 'MainActivity.cs',
        'MobileHud.cs', 'Updater.cs', 'UpdateUrlHelper.cs', 'ZirconDroidApp.csproj',
        'rebuild.sh', 'download.intra.json', 'download.relay.json'
    )
    foreach ($name in $c1) {
        $src = Join-Path $zdRoot $name
        if (-not (Test-Path -LiteralPath $src -PathType Leaf)) {
            throw "ERROR source_missing $src"
        }
        $fi = Get-Item -LiteralPath $src
        $all.Add([pscustomobject]@{
            SourcePath = $fi.FullName
            DestRel    = 'ZirconDroidApp\' + $name
            Unit       = 'C1'
            Length     = [long]$fi.Length
        })
    }

    # C2~C5: ZDAPP 下按目录原样复制（C3 排除 autologin.txt）
    $dirMappings = @(
        @{ Unit = 'C2'; SrcRel = 'Properties';   DestPrefix = 'ZirconDroidApp\Properties\' },
        @{ Unit = 'C3'; SrcRel = 'Assets';       DestPrefix = 'ZirconDroidApp\Assets\' },
        @{ Unit = 'C4'; SrcRel = 'paycode_real'; DestPrefix = 'ZirconDroidApp\paycode_real\' },
        @{ Unit = 'C5'; SrcRel = 'paycode_src';  DestPrefix = 'ZirconDroidApp\paycode_src\' }
    )
    foreach ($map in $dirMappings) {
        $root = Join-Path $zdRoot $map.SrcRel
        if (-not (Test-Path -LiteralPath $root -PathType Container)) {
            throw "ERROR source_missing $root"
        }
        $rootFull = Get-Mud3FullPath $root
        Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object {
            $rel = $_.FullName.Substring($rootFull.Length + 1)
            if ($map.Unit -eq 'C3' -and ($_.Name -ieq 'autologin.txt')) { return }
            $all.Add([pscustomobject]@{
                SourcePath = $_.FullName
                DestRel    = $map.DestPrefix + $rel
                Unit       = $map.Unit
                Length     = [long]$_.Length
            })
        }
    }

    # C6~C8: SQZ 三个工程目录，排除 bin/obj/.vs 目录段、*.bak*、Client 顶层 Client.csproj
    $codeMappings = @(
        @{ Unit = 'C6'; SrcRel = 'Client';        DestPrefix = 'Client\' },
        @{ Unit = 'C7'; SrcRel = 'LibraryCore';   DestPrefix = 'LibraryCore\' },
        @{ Unit = 'C8'; SrcRel = 'RenderingCore'; DestPrefix = 'RenderingCore\' }
    )
    foreach ($map in $codeMappings) {
        $root = Join-Path $zirRoot $map.SrcRel
        if (-not (Test-Path -LiteralPath $root -PathType Container)) {
            throw "ERROR source_missing $root"
        }
        $rootFull = Get-Mud3FullPath $root
        Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object {
            $rel = $_.FullName.Substring($rootFull.Length + 1)
            if (Test-Mud3ExcludedDirectorySegment $rel) { return }
            if ($_.Name -like '*.bak*') { return }
            if ($map.Unit -eq 'C6' -and $rel -ieq 'Client.csproj') { return }
            $all.Add([pscustomobject]@{
                SourcePath = $_.FullName
                DestRel    = $map.DestPrefix + $rel
                Unit       = $map.Unit
                Length     = [long]$_.Length
            })
        }
    }

    # 按 DestRel 升序（序数比较，忽略大小写）排序；手写插入排序，避免 Sort-Object 的区域性比较
    $sorted = New-Object System.Collections.Generic.List[object]
    foreach ($item in $all) {
        $i = $sorted.Count - 1
        while ($i -ge 0 -and [System.StringComparer]::OrdinalIgnoreCase.Compare($sorted[$i].DestRel, $item.DestRel) -gt 0) {
            $i--
        }
        $sorted.Insert($i + 1, $item)
    }
    return $sorted.ToArray()
}
