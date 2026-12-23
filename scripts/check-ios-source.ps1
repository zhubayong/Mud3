#requires -Version 5.1
<#
  check-ios-source.ps1 - Windows static gate for the Zircon iOS 18.1 source tree.

  Verifies:
    a) all 50 planned source files and the 8 copied shader files exist;
    b) Info.plist / Entitlements.plist / PrivacyInfo.xcprivacy / download.json parse;
    c) the iOS shims and UIKit shell contain no desktop/legacy platform calls;
    d) the four precompiled .spv files match the Android shell byte-for-byte;
    e) every newly added text file is UTF-8 without BOM and has consistent newlines;
    f) the read-only Android source tree still matches the copy audit and pinned hashes.
#>
[CmdletBinding()]
param(
    [string]$IosRoot = 'D:\Mud3_Source\00-everyday-update\Zircon-Apple-iOS18.1-Source',
    [string]$AndroidRoot = 'D:\Mud3_Source\00-everyday-update\Zircon-Android-Source',
    [string]$ZdAppRoot = 'D:\Mud3_Source\00-everyday-update\ZDApp',
    [string]$AuditPath = 'D:\0-83-Zircon-Apple-iOS18.1\.pipeline\copy_audit.txt'
)

$ErrorActionPreference = 'Stop'
$Errors = New-Object System.Collections.ArrayList
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Add-Error([string]$Message) {
    [void]$Errors.Add($Message)
}

function Get-Sha256([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return '' }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Test-Utf8NoBom([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        Add-Error ('missing_file ' + $Path)
        return
    }

    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        Add-Error ('utf8_bom ' + $Path)
        return
    }

    try {
        $text = $Utf8NoBom.GetString($bytes)
        $hasCrLf = $text.Contains("`r`n")
        $withoutCrLf = $text.Replace("`r`n", '')
        $hasLoneLf = $withoutCrLf.Contains("`n")
        $hasLoneCr = $withoutCrLf.Contains("`r")
        if ($hasCrLf -and ($hasLoneLf -or $hasLoneCr)) {
            Add-Error ('mixed_newlines ' + $Path)
        }
    }
    catch {
        Add-Error ('utf8_decode ' + $Path + ' ' + $_.Exception.Message)
    }
}

$RequiredFiles = @(
    'RenderingCore\RenderingCore.csproj',
    'RenderingCore\Rendering\RenderingPipelineManager.cs',
    'RenderingCore\Rendering\DisplayModeManager.cs',
    'RenderingCore\Rendering\SilkVulkan\VulkanHost.cs',
    'RenderingCore\Rendering\SilkVulkan\SilkVulcanRenderingPipeline.cs',
    'Client\TargetForm.cs',
    'Client\Envir\Config.cs',
    'Client\Envir\CEnvir.cs',
    'Client\Envir\CConnection.cs',
    'Client\Controls\DXConfigWindow.cs',
    'Client\Controls\DXTextBox.cs',
    'Client\Scenes\GameScene.cs',
    'Client\Scenes\LoginScene.cs',
    'Client\Scenes\Views\BigMapDialog.cs',
    'Client\Scenes\Views\MiniMapDialog.cs',
    'Client\Scenes\Views\CommunicationDialog.cs',
    'Client\Scenes\Views\GuildDialog.cs',
    'Client\Envir\DXSound.cs',
    'Client\Envir\DXSoundManager.cs',
    'Client\Envir\MobileHostBridge.cs',
    'RenderingCore\Shims\iOS\IosDrawingShim.cs',
    'RenderingCore\Shims\iOS\IosFormsShim.cs',
    'RenderingCore\Shims\iOS\IosPngEncoder.cs',
    'RenderingCore\Shims\iOS\IosPngSupport.cs',
    'RenderingCore\Shims\iOS\IosResourcesShim.cs',
    'RenderingCore\Shims\iOS\IosTextRaster.cs',
    'ZirconIosApp\ZirconIosApp.csproj',
    'ZirconIosApp\Info.plist',
    'ZirconIosApp\Entitlements.plist',
    'ZirconIosApp\PrivacyInfo.xcprivacy',
    'ZirconIosApp\Main.cs',
    'ZirconIosApp\AppDelegate.cs',
    'ZirconIosApp\MetalSurfaceView.cs',
    'ZirconIosApp\GameViewController.cs',
    'ZirconIosApp\IosLog.cs',
    'ZirconIosApp\IosLayoutMath.cs',
    'ZirconIosApp\IosHost.cs',
    'ZirconIosApp\IosMobileHud.cs',
    'ZirconIosApp\IosUpdateUrlHelper.cs',
    'ZirconIosApp\IosDataBootstrap.cs',
    'ZirconIosApp\IosUpdater.cs',
    'ZirconIosApp\Assets\download.json',
    'ZirconIosApp\Assets\Rendering\SilkVulkan\Shaders\README.md',
    'Zircon.iOS.sln',
    'Tests\Zircon.IosCore.Tests\Zircon.IosCore.Tests.csproj',
    'Tests\Zircon.IosCore.Tests\Program.cs',
    'scripts\check-ios-source.ps1',
    'scripts\build-ios-mac.sh',
    'ci\ios-build.yml',
    'docs\PORTING_NOTES_IOS18.1.md'
)

$RequiredShaders = @(
    'Line.frag', 'Line.frag.spv',
    'Line.vert', 'Line.vert.spv',
    'Texture.frag', 'Texture.frag.spv',
    'Texture.vert', 'Texture.vert.spv'
)

$NewTextFiles = @(
    'Client\Envir\MobileHostBridge.cs',
    'RenderingCore\Shims\iOS\IosDrawingShim.cs',
    'RenderingCore\Shims\iOS\IosFormsShim.cs',
    'RenderingCore\Shims\iOS\IosPngEncoder.cs',
    'RenderingCore\Shims\iOS\IosPngSupport.cs',
    'RenderingCore\Shims\iOS\IosResourcesShim.cs',
    'RenderingCore\Shims\iOS\IosTextRaster.cs',
    'ZirconIosApp\ZirconIosApp.csproj',
    'ZirconIosApp\Info.plist',
    'ZirconIosApp\Entitlements.plist',
    'ZirconIosApp\PrivacyInfo.xcprivacy',
    'ZirconIosApp\Main.cs',
    'ZirconIosApp\AppDelegate.cs',
    'ZirconIosApp\MetalSurfaceView.cs',
    'ZirconIosApp\GameViewController.cs',
    'ZirconIosApp\IosLog.cs',
    'ZirconIosApp\IosLayoutMath.cs',
    'ZirconIosApp\IosHost.cs',
    'ZirconIosApp\IosMobileHud.cs',
    'ZirconIosApp\IosUpdateUrlHelper.cs',
    'ZirconIosApp\IosDataBootstrap.cs',
    'ZirconIosApp\IosUpdater.cs',
    'ZirconIosApp\Assets\download.json',
    'ZirconIosApp\Assets\Rendering\SilkVulkan\Shaders\README.md',
    'Zircon.iOS.sln',
    'Tests\Zircon.IosCore.Tests\Zircon.IosCore.Tests.csproj',
    'Tests\Zircon.IosCore.Tests\Program.cs',
    'scripts\check-ios-source.ps1',
    'scripts\build-ios-mac.sh',
    'ci\ios-build.yml',
    'docs\PORTING_NOTES_IOS18.1.md'
)

# Files not present in copy_audit.txt because they were intentionally modified
# (19) or deliberately excluded from copy (6 Android shims). Pinning their
# original SHA-256 lets this gate prove the read-only source tree is unchanged.
$PinnedSource = @(
    "RenderingCore/RenderingCore.csproj|e57366426466c7c9ac364ec1114d90b180e72f7e03d8ebcf9748f0889338e21d",
    "RenderingCore/Rendering/RenderingPipelineManager.cs|31b440389d3a9690743c41cc67bf8514b2f1889f8cf1146ec4dc25eed602557e",
    "RenderingCore/Rendering/DisplayModeManager.cs|79782ca2d54b36161c6d09686637683d37bc6a46659fa3c10d6ca18a67509213",
    "RenderingCore/Rendering/SilkVulkan/VulkanHost.cs|83e5361812d744c476470b0b818bae8c87433510153949deabe93b54644dafca",
    "RenderingCore/Rendering/SilkVulkan/SilkVulcanRenderingPipeline.cs|f2b16def367f47a5b0b47db6e2255f4a7076fa82cea5cce04aa7c51d1ced508c",
    "Client/TargetForm.cs|a644028b5e19811c8c71a9cc41d7065d511ed1d215fee0f6a7a3970eebdf7022",
    "Client/Envir/Config.cs|377420cb4c91cfa881d5402db8d26c5c661de7c166b45ddf36e2fec943d0d96d",
    "Client/Envir/CEnvir.cs|ad4e1b29f195a7115a02405d6cb408c2c39f2a8d4d4e263882c3478966920be8",
    "Client/Envir/CConnection.cs|d9bb84cfb9bc96d7a0bf892582c33b72c45f3232a06d632351b7e2bc31635200",
    "Client/Controls/DXConfigWindow.cs|878b0b5d7eb67054edf7196b87752f7c272931e8b129cd30f4f29140844bed34",
    "Client/Controls/DXTextBox.cs|baf610230118c3ea629df1556ee08933e406fb834405dd2c1900b6ee58bf5f3a",
    "Client/Scenes/GameScene.cs|f7f7362648e2d9badeb6074d36e7412a9a66dad75825c029536b90c2d8ee64b1",
    "Client/Scenes/LoginScene.cs|bc17239f999916c4cbb8b0f3e83e37cb35e79a439025db2feeb48d6ccc7d546d",
    "Client/Scenes/Views/BigMapDialog.cs|861cf319953dc5c6455f532a5113850d4e6a26d5d3bdb729ab9c47e1f6b2d812",
    "Client/Scenes/Views/MiniMapDialog.cs|8bf61547920bd57588d0cb75982408c317370981e4af8e00e40e49e7024d446b",
    "Client/Scenes/Views/CommunicationDialog.cs|2b86921788156b33b5bf8eda88d4a3266f39d0a62acae6133cd2393f23643e2b",
    "Client/Scenes/Views/GuildDialog.cs|e7db6bc4aca8b6a243608ae77c8a0454d5016f15c8318aa3f708a7c41091071b",
    "Client/Envir/DXSound.cs|e9a1961f612431a960cdf1b2da165a244eb32e0766c37a1c3462340c29626293",
    "Client/Envir/DXSoundManager.cs|a0264b9141344adb4f28a52a5b3d74622b7adb3b4bd8d84c604dd1429dde9082",
    "RenderingCore/Shims/Android/AndroidDrawingShim.cs|6f2b7117459dfe485f0d95f2a442c23b313ca5e0d4add4379f353c3d516d3e03",
    "RenderingCore/Shims/Android/AndroidFormsShim.cs|5991bc857525e72daf43244f1cc91e0e9a803f4ee63079fd0d920f444be48376",
    "RenderingCore/Shims/Android/AndroidPngEncoder.cs|3e78e24ce5da02924e8ce59c7b86ebb5f10c5fada3abf0a9bd12271498b06704",
    "RenderingCore/Shims/Android/AndroidPngSupport.cs|e4a883afd312def910c79a0fda8745cf26554bf23051257846bc84d33793f3a1",
    "RenderingCore/Shims/Android/AndroidResourcesShim.cs|d87686b85af27feacc3c21ae665d022640ba61d5aa03eb2637c9021c2a31f88c",
    "RenderingCore/Shims/Android/AndroidTextRaster.cs|c34f4e6274215625a37947bf6befedd51eb7b25d53d814de3512386400652ffc"
)

Write-Output 'CHECK_IOS_SOURCE'
Write-Output ('root=' + $IosRoot)

foreach ($relative in $RequiredFiles) {
    $path = Join-Path $IosRoot $relative
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Add-Error ('missing_required_file ' + $relative)
    }
}

foreach ($name in $RequiredShaders) {
    $path = Join-Path $IosRoot ('ZirconIosApp\Assets\Rendering\SilkVulkan\Shaders\' + $name)
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Add-Error ('missing_shader ' + $name)
    }
}

# ---- (b) machine-readable configuration files
$plistFiles = @(
    'ZirconIosApp\Info.plist',
    'ZirconIosApp\Entitlements.plist',
    'ZirconIosApp\PrivacyInfo.xcprivacy'
)
foreach ($relative in $plistFiles) {
    $path = Join-Path $IosRoot $relative
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        try {
            [void][xml](Get-Content -LiteralPath $path -Raw)
        }
        catch {
            Add-Error ('invalid_xml ' + $relative + ' ' + $_.Exception.Message)
        }
    }
}

$infoPath = Join-Path $IosRoot 'ZirconIosApp\Info.plist'
if (Test-Path -LiteralPath $infoPath) {
    $infoText = Get-Content -LiteralPath $infoPath -Raw
    if ($infoText -notmatch '<key>MinimumOSVersion</key>\s*<string>18\.1</string>') {
        Add-Error 'info_plist_minimum_os_not_18.1'
    }
    if ($infoText -notmatch '<key>UIDeviceFamily</key>') {
        Add-Error 'info_plist_missing_device_family'
    }
}

$privacyPath = Join-Path $IosRoot 'ZirconIosApp\PrivacyInfo.xcprivacy'
if (Test-Path -LiteralPath $privacyPath) {
    $privacyText = Get-Content -LiteralPath $privacyPath -Raw
    if ($privacyText -notmatch '<key>NSPrivacyTracking</key>\s*<false\s*/>') {
        Add-Error 'privacy_manifest_tracking_not_false'
    }
    foreach ($reason in @('C617.1', 'E174.1', 'CA92.1')) {
        if ($privacyText -notmatch [regex]::Escape($reason)) {
            Add-Error ('privacy_manifest_missing_reason_' + $reason)
        }
    }
}

$downloadPath = Join-Path $IosRoot 'ZirconIosApp\Assets\download.json'
if (Test-Path -LiteralPath $downloadPath) {
    try {
        $download = Get-Content -LiteralPath $downloadPath -Raw | ConvertFrom-Json
        if (-not $download.baseUrl -or -not $download.updateBaseUrl -or -not $download.manifest) {
            Add-Error 'download_json_missing_fields'
        }
        if ([int]$download.parallelism -lt 1) {
            Add-Error 'download_json_parallelism_invalid'
        }
    }
    catch {
        Add-Error ('invalid_json download.json ' + $_.Exception.Message)
    }
}

# ---- (c) platform leakage in the iOS-only source
$forbidden = 'Android\.|ANativeWindow|user32\.dll|SharpDX\.DirectSound|Process\.KillProcess'
$scanRoots = @(
    (Join-Path $IosRoot 'RenderingCore\Shims\iOS'),
    (Join-Path $IosRoot 'ZirconIosApp')
)
$scanExtensions = @('.cs', '.csproj', '.plist', '.xcprivacy', '.json', '.md', '.txt')
foreach ($scanRoot in $scanRoots) {
    if (-not (Test-Path -LiteralPath $scanRoot -PathType Container)) {
        Add-Error ('missing_scan_root ' + $scanRoot)
        continue
    }

    $files = Get-ChildItem -LiteralPath $scanRoot -Recurse -File | Where-Object {
        $scanExtensions -contains $_.Extension.ToLowerInvariant()
    }

    foreach ($file in $files) {
        $text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
        $matches = [regex]::Matches($text, $forbidden, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if ($matches.Count -gt 0) {
            $relative = $file.FullName.Substring($IosRoot.Length + 1).Replace('\', '/')
            Add-Error ('forbidden_platform_token ' + $relative + ' count=' + $matches.Count)
        }
    }
}

# ---- (d) shader bytes match the Android shell
$shaderSourceRoot = Join-Path $ZdAppRoot 'Assets\Rendering\SilkVulkan\Shaders'
$shaderTargetRoot = Join-Path $IosRoot 'ZirconIosApp\Assets\Rendering\SilkVulkan\Shaders'
foreach ($name in $RequiredShaders) {
    $source = Join-Path $shaderSourceRoot $name
    $target = Join-Path $shaderTargetRoot $name
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        Add-Error ('missing_source_shader ' + $name)
        continue
    }
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) {
        continue
    }

    $sourceHash = Get-Sha256 $source
    $targetHash = Get-Sha256 $target
    if ($sourceHash -ne $targetHash) {
        Add-Error ('shader_hash_mismatch ' + $name)
    }
}

# ---- (e) new text files are UTF-8 without BOM and have consistent newlines
foreach ($relative in $NewTextFiles) {
    $path = Join-Path $IosRoot $relative
    Test-Utf8NoBom $path
}

$macScript = Join-Path $IosRoot 'scripts\build-ios-mac.sh'
if (Test-Path -LiteralPath $macScript -PathType Leaf) {
    $shellBytes = [System.IO.File]::ReadAllBytes($macScript)
    $shellText = $Utf8NoBom.GetString($shellBytes)
    if ($shellText.Contains("`r")) {
        Add-Error 'build_ios_mac_sh_contains_cr'
    }
}

# ---- (f) read-only Android source verification
$expectedAndroid = @{}
$auditRows = 0
$auditMismatch = 0

if (-not (Test-Path -LiteralPath $AuditPath -PathType Leaf)) {
    Add-Error ('missing_copy_audit ' + $AuditPath)
}
else {
    $auditLines = Get-Content -LiteralPath $AuditPath
    foreach ($line in $auditLines) {
        if ($line -match '^([0-9a-f]{64}) ([0-9a-f]{64}) (.+)$') {
            $auditRows++
            $sourceHash = $Matches[1]
            $targetHash = $Matches[2]
            $relative = $Matches[3].Trim()

            if ($relative.StartsWith('ZDApp/')) {
                $sourcePath = Join-Path $ZdAppRoot ($relative.Substring('ZDApp/'.Length))
                $targetPath = Join-Path $IosRoot ('ZirconIosApp/Assets/Rendering/SilkVulkan/Shaders/' + [System.IO.Path]::GetFileName($relative))
            }
            else {
                $sourcePath = Join-Path $AndroidRoot ($relative.Replace('/', '\'))
                $targetPath = Join-Path $IosRoot ($relative.Replace('/', '\'))
                $expectedAndroid[$relative] = $sourceHash
            }

            if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
                $auditMismatch++
                Add-Error ('audit_source_missing ' + $relative)
                continue
            }
            if ((Get-Sha256 $sourcePath) -ne $sourceHash) {
                $auditMismatch++
                Add-Error ('audit_source_changed ' + $relative)
            }
            if (-not (Test-Path -LiteralPath $targetPath -PathType Leaf) -or (Get-Sha256 $targetPath) -ne $targetHash) {
                $auditMismatch++
                Add-Error ('audit_target_changed ' + $relative)
            }
        }
    }
}

foreach ($entry in $PinnedSource) {
    $parts = $entry.Split('|')
    if ($parts.Length -ne 2) {
        Add-Error 'pinned_source_malformed'
        continue
    }

    $relative = $parts[0]
    $expectedAndroid[$relative] = $parts[1]
    $sourcePath = Join-Path $AndroidRoot ($relative.Replace('/', '\'))
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        Add-Error ('pinned_source_missing ' + $relative)
    }
    elseif ((Get-Sha256 $sourcePath) -ne $parts[1]) {
        Add-Error ('pinned_source_changed ' + $relative)
    }
}

$actualAndroid = @{}
if (Test-Path -LiteralPath $AndroidRoot -PathType Container) {
    $sourceFiles = Get-ChildItem -LiteralPath $AndroidRoot -Recurse -File | Where-Object {
        $relative = $_.FullName.Substring($AndroidRoot.Length + 1).Replace('\', '/')
        -not ($relative -match '(^|/)(bin|obj)/') -and -not $relative.EndsWith('.bak-loc')
    }

    foreach ($file in $sourceFiles) {
        $relative = $file.FullName.Substring($AndroidRoot.Length + 1).Replace('\', '/')
        $actualAndroid[$relative] = $true
    }
}

foreach ($relative in $expectedAndroid.Keys) {
    if (-not $actualAndroid.ContainsKey($relative)) {
        Add-Error ('android_source_deleted ' + $relative)
    }
}

foreach ($relative in $actualAndroid.Keys) {
    if (-not $expectedAndroid.ContainsKey($relative)) {
        Add-Error ('android_source_added ' + $relative)
    }
}

Write-Output ('required_files=' + $RequiredFiles.Count)
Write-Output ('required_shaders=' + $RequiredShaders.Count)
Write-Output ('new_text_files=' + $NewTextFiles.Count)
Write-Output ('android_expected_files=' + $expectedAndroid.Count)
Write-Output ('android_actual_files=' + $actualAndroid.Count)
Write-Output ('copy_audit_rows=' + $auditRows)
Write-Output ('copy_audit_mismatch=' + $auditMismatch)

foreach ($err in $Errors) {
    Write-Output ('ERROR ' + $err)
}

if ($Errors.Count -gt 0) {
    Write-Output ('CHECK_IOS_SOURCE FAIL errors=' + $Errors.Count)
    exit 1
}

Write-Output 'CHECK_IOS_SOURCE PASS'
exit 0
