# Zircon iOS 18.1 porting notes

This source tree is an iOS 18.1 UIKit shell built from the Android client baseline.
The shared `LibraryCore`, `RenderingCore` and `Client` sources are copied into this
tree; only the files listed in `.pipeline/01_plan.md` section 2 are changed. The
Android source tree and `ZDApp` remain read-only.

## 1. Project layout

| Area | iOS file(s) | Notes |
|---|---|---|
| Shared data model | `LibraryCore\**` | Byte-for-byte copy of the Android baseline; no platform code. |
| Rendering | `RenderingCore\Rendering\**` | Android shell and `Shims\Android` removed. `SilkVulk*` now targets MoltenVK through `VK_EXT_metal_surface`. |
| System.Drawing / WinForms shims | `RenderingCore\Shims\iOS\**` | `Bitmap` keeps a BGRA buffer; text is rendered by CoreText; PNG decode uses ImageIO/UIKit. |
| Game logic | `Client\**` | Linked into the app, excluding the desktop `Program.cs` and designer `Properties` folder. |
| UIKit shell | `ZirconIosApp\**` | `AppDelegate`, `GameViewController`, `MetalSurfaceView`, `IosHost`, native HUD, updater, data bootstrap. |
| Tests / gates | `Tests\Zircon.IosCore.Tests\**`, `scripts\check-ios-source.ps1` | Pure-managed tests and static checks run on Windows. |
| macOS build | `scripts\build-ios-mac.sh`, `ci\ios-build.yml` | Requires macOS, Xcode and the .NET 10 iOS workload. |

## 2. MoltenVK integration

1. Download MoltenVK v1.4.2 from the Khronos Group release page.
2. Put `MoltenVK.xcframework` at `Vendor/MoltenVK/MoltenVK.xcframework` (the
   framework itself is intentionally not committed).
3. `ZirconIosApp.csproj` conditionally adds it as a `NativeReference` with
   `Kind=Framework`, `SmartLink=false` and `ForceLoad=true` when that directory
   exists. No `NativeReference` is emitted for Windows builds.
4. `Main.cs` installs a `NativeLibrary.SetDllImportResolver` so the managed
   `MoltenVK` library name resolves to
   `Frameworks/MoltenVK.framework/MoltenVK` inside the app bundle.
5. `SilkVulkanRenderingPipeline` enables `VK_KHR_portability_enumeration` and
   `VK_EXT_metal_surface` on the instance and appends `VK_KHR_portability_subset`
   to the device extension list only when it is reported. Silk.NET 2.23.0 does not
   generate a wrapper for the no-command portability-enumeration extension, so its
   name is kept in a tiny local `KhrPortabilityEnumeration` class next to the
   pipeline.
6. The `.spv` shader files are copied from `ZDApp` and loaded from
   `Rendering/SilkVulkan/Shaders` in the bundle. Do not add a shaderc native
   dependency for iOS.

## 3. Build and device steps

```bash
dotnet workload install ios
bash scripts/build-ios-mac.sh
```

The script validates macOS/Xcode, .NET 10 SDK, the iOS workload and the presence
of the MoltenVK framework, then builds `ZirconIosApp` for `ios-arm64` and runs the
pure-managed CPU tests. The GitHub Actions template `ci/ios-build.yml` performs
the same steps on `macos-15`.

For device installation, create the normal Xcode signing identity/provisioning
profile outside this repository and select it in Xcode or via CI secrets. Do not
commit certificates, passwords, provisioning profiles or `autologin.txt`. The
entitlements file is intentionally empty (no push, IAP or other high-risk
entitlement).

## 4. iOS-specific behavior

- **Display**: `GameViewController` computes the logical canvas with
  `IosLayoutMath` from physical pixels, safe-area insets and keyboard height, then
  publishes `DisplayWidth/Height`, `DisplayScale`, `NativeLayer`, and the safe
  insets through `VulkanHost`.
- **Input**: the Metal view forwards single-finger touches into the shared
  WinForms shim, which drives the same click/hover/right-click paths as the
  desktop client. A 450ms press becomes a right click. The native joystick feeds
  `IosHost.ProcessJoystickInput`.
- **Keyboard**: a hidden `UITextField` owns the system keyboard. Text changes are
  queued into `IosHost`, which applies them to `DXTextBox.ActiveTextBox` on the
  game thread.
- **Lifecycle**: backgrounding pauses the frame loop instead of killing the
  process. Exit persists the session and calls `Application.Exit`; it never
  forcefully terminates the process, and the UI shows a re-entrant stopped state.
- **Assets**: `IosDataBootstrap` downloads to
  `Library/Application Support/Zircon`, resumes partial `.part` files with HTTP
  Range, verifies MD5, and marks the root with
  `NSURLIsExcludedFromBackupKey` to keep the large cache out of iCloud backups.
  A hot-updated `Data/System.db` is preserved during first-run bundle staging.
- **Updates**: `IosUpdater` only reads `version.json`, compares it with the bundle
  version, and offers a store/TestFlight link through an alert. It never downloads
  or attempts to install an application package.
- **Privacy**: `PrivacyInfo.xcprivacy` declares no tracking and lists the
  FileTimestamp, DiskSpace and UserDefaults accessed-API reasons. The
  `NSAppTransportSecurity` exception is limited to the HTTP backup domain
  `mir3.roote.cn`; the primary CDN remains HTTPS.

## 5. Known limits and follow-up work

The following items are deliberately not claimed as verified in stage ②:

- `net10.0-ios` compilation, MoltenVK linking and `.ipa` signing were not run on
  the Windows development machine (no macOS/Xcode and no .NET 10 iOS workload).
- Simulator and physical-device rendering/smoke tests have not been run.
- CoreText/CoreGraphics text metrics and pixel orientation need a visual pass on
  a Mac; the Windows unit tests cover layout and URL logic only.
- Real audio playback is a silent API-compatible stub. `AVAudioEngine` should be
  wired behind `DXSound.Play/Stop` in a later phase.
- Apple IAP, Sign in with Apple and push notifications are out of scope.
- The multi-touch bridge currently maps the game surface to a single primary
  pointer; the native joystick is tracked separately.
- Resource CDN paths are placeholders until operations publishes the iOS assets.
