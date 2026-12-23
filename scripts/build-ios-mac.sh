#!/usr/bin/env bash
set -euo pipefail

# Build entry point for macOS + Xcode. The Windows development machine cannot
# compile the net10.0-ios target (no Xcode / iOS workload), so this script is the
# authoritative path for producing and validating the iOS binary.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
CONFIGURATION="${CONFIGURATION:-Release}"
IOS_RID="${IOS_RID:-ios-arm64}"
ENABLE_CODE_SIGNING="${ENABLE_CODE_SIGNING:-false}"

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "build-ios-mac: this script requires macOS with Xcode (current: $(uname -s))" >&2
  exit 2
fi

if ! command -v xcodebuild >/dev/null 2>&1; then
  echo "build-ios-mac: xcodebuild not found; install Xcode and run xcode-select" >&2
  exit 2
fi

if [[ -z "$(xcode-select -p 2>/dev/null || true)" ]]; then
  echo "build-ios-mac: Xcode command line tools are not configured" >&2
  exit 2
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "build-ios-mac: dotnet SDK not found; install .NET 10 SDK" >&2
  exit 2
fi

if ! dotnet --list-sdks | grep -q '^10\.'; then
  echo "build-ios-mac: .NET 10 SDK is required" >&2
  exit 2
fi

if ! dotnet workload list | tr -d '\r' | grep -qi '^ios'; then
  echo "build-ios-mac: the 'ios' workload is missing; run: dotnet workload install ios" >&2
  exit 2
fi

MOLTENVK_DIR="${REPO_ROOT}/Vendor/MoltenVK/MoltenVK.xcframework"
if [[ ! -d "${MOLTENVK_DIR}" ]]; then
  echo "build-ios-mac: missing ${MOLTENVK_DIR}; place MoltenVK v1.4.2 there before building" >&2
  exit 2
fi

echo "build-ios-mac: Xcode $(xcodebuild -version | head -n 1)"
echo "build-ios-mac: building ZirconIosApp (${CONFIGURATION}, ${IOS_RID}, codesign=${ENABLE_CODE_SIGNING})"

SIGN_ARGS=()
if [[ "${ENABLE_CODE_SIGNING}" == "false" ]]; then
  SIGN_ARGS=(-p:EnableCodeSigning=false -p:ArchiveOnBuild=false)
fi

EXTRA_ARGS=()
if [[ -n "${IOS_EXTRA_BUILD_ARGS:-}" ]]; then
  # shellcheck disable=SC2206
  EXTRA_ARGS=(${IOS_EXTRA_BUILD_ARGS})
fi

dotnet build "${REPO_ROOT}/ZirconIosApp/ZirconIosApp.csproj" \
  -c "${CONFIGURATION}" \
  -r "${IOS_RID}" \
  "${SIGN_ARGS[@]}" \
  "${EXTRA_ARGS[@]}" \
  --nologo

echo "build-ios-mac: running pure-managed CPU tests"
dotnet run --project "${REPO_ROOT}/Tests/Zircon.IosCore.Tests/Zircon.IosCore.Tests.csproj" -c "${CONFIGURATION}"

echo "build-ios-mac: done"
