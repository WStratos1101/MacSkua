#!/usr/bin/env bash
# © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
OUT_DIR="${ROOT_DIR}/MacSkua-mac-Portable"
APP_DIR="${OUT_DIR}/MacSkua.app"
CONTENTS_DIR="${APP_DIR}/Contents"
MACOS_DIR="${CONTENTS_DIR}/MacOS"
RESOURCES_DIR="${CONTENTS_DIR}/Resources"
PLAYER_SRC="${ROOT_DIR}/MacSkuaPlayer/MacSkuaPlayer"
SKADI_SRC="${MACSKUA_SKADI_SRC:-}"
if [[ -z "${SKADI_SRC}" ]]; then
    if [[ -f "${ROOT_DIR}/.local/SKADI/MacSkua.Skadi.csproj" ]]; then
        SKADI_SRC="${ROOT_DIR}/.local/SKADI"
    elif [[ -f "${ROOT_DIR}/../.local/SKADI/MacSkua.Skadi.csproj" ]]; then
        SKADI_SRC="${ROOT_DIR}/../.local/SKADI"
    elif [[ -f "${ROOT_DIR}/../MacSkua/.local/SKADI/MacSkua.Skadi.csproj" ]]; then
        SKADI_SRC="${ROOT_DIR}/../MacSkua/.local/SKADI"
    fi
fi
ICON_SRC="${ROOT_DIR}/Skua.App.Avalonia/Assets/AppIcon.icns"
ENTITLEMENTS_FILE="${ROOT_DIR}/Build/macskua-dotnet.entitlements"
AUDIT_SCRIPT="${ROOT_DIR}/scripts/audit-release.sh"
SIGN_IDENTITY="${MACSKUA_SIGN_IDENTITY:--}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "${ROOT_DIR}/Directory.Build.props" | head -n 1)"
VERSION="${VERSION:-2.3.0}"

BUILD_ZIP=0
BUILD_DMG=0
SKIP_AUDIT=0
for arg in "$@"; do
    case "${arg}" in
        --zip) BUILD_ZIP=1 ;;
        --dmg) BUILD_DMG=1 ;;
        --all) BUILD_ZIP=1; BUILD_DMG=1 ;;
        --skip-audit) SKIP_AUDIT=1 ;;
        -h|--help)
            echo "Usage: ./build-macos.sh [--zip] [--dmg] [--all] [--skip-audit]"
            exit 0
            ;;
        *)
            echo "Unknown option: ${arg}" >&2
            exit 1
            ;;
    esac
done

DOTNET_BIN="${DOTNET_BIN:-dotnet}"
if ! command -v "${DOTNET_BIN}" >/dev/null 2>&1 && [[ -x "${HOME}/.dotnet/dotnet" ]]; then
    DOTNET_BIN="${HOME}/.dotnet/dotnet"
fi

echo "==> Checking prerequisites (Apple Silicon arm64)..."
if [[ ! -x "${PLAYER_SRC}" ]]; then
    echo "ERROR: Missing native MacSkuaPlayer binary at ${PLAYER_SRC}" >&2
    exit 1
fi
if [[ "${MACSKUA_ALLOW_LEGACY_MUGETSU:-0}" != "1" ]]; then
    if grep -aq "2\.0\.3-skua" "${PLAYER_SRC}" || ! grep -aq "3\.0\.0-skua" "${PLAYER_SRC}"; then
        echo "ERROR: Legacy Mugetsu 2.0.3 detected or Mugetsu 3.0.0 missing in ${PLAYER_SRC}." >&2
        echo "       Mugetsu 2.0.3 is locked. Pass MACSKUA_ALLOW_LEGACY_MUGETSU=1 only if explicitly requested." >&2
        exit 1
    fi
fi

echo "==> Publishing Skua.App.Avalonia (osx-arm64, self-contained)..."
"${DOTNET_BIN}" publish "${ROOT_DIR}/Skua.App.Avalonia/Skua.App.Avalonia.csproj" \
    -c Release -r osx-arm64 --self-contained true -m:1 \
    -p:PublishSingleFile=false \
    -o "${OUT_DIR}/_publish_app"

echo "==> Publishing Skua.Manager.Avalonia (osx-arm64, self-contained)..."
"${DOTNET_BIN}" publish "${ROOT_DIR}/Skua.Manager.Avalonia/Skua.Manager.Avalonia.csproj" \
    -c Release -r osx-arm64 --self-contained true -m:1 \
    -p:PublishSingleFile=false \
    -o "${OUT_DIR}/_publish_mgr"

echo "==> Building Skua.Plugin.Cosmetics (Release)..."
"${DOTNET_BIN}" build "${ROOT_DIR}/Skua.Plugin.Cosmetics/Skua.Plugin.Cosmetics.csproj" \
    -c Release -m:1

echo "==> Assembling MacSkua.app..."
# Fresh APFS inode
rm -rf "${APP_DIR}"
mkdir -p "${MACOS_DIR}" "${RESOURCES_DIR}"

cat > "${CONTENTS_DIR}/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key>
  <string>en</string>
  <key>CFBundleDisplayName</key>
  <string>MacSkua</string>
  <key>CFBundleExecutable</key>
  <string>MacSkua</string>
  <key>CFBundleIconFile</key>
  <string>AppIcon</string>
  <key>CFBundleIdentifier</key>
  <string>com.wstratos.macskua</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>MacSkua</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>${VERSION}</string>
  <key>CFBundleVersion</key>
  <string>${VERSION}</string>
  <key>NSHumanReadableCopyright</key>
  <string>MIT License — Built on auqw/skua &amp; VibeSkua. macOS port credited to Wstratos &amp; Nguyen Gia Bao.</string>
  <key>LSMinimumSystemVersion</key>
  <string>13.0</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSAppTransportSecurity</key>
  <dict>
    <key>NSAllowsArbitraryLoads</key>
    <true/>
    <key>NSAllowsLocalNetworking</key>
    <true/>
  </dict>
</dict>
</plist>
EOF

if [[ -f "${ICON_SRC}" ]]; then
    cp -f "${ICON_SRC}" "${RESOURCES_DIR}/AppIcon.icns"
fi

rsync -a --delete \
    --exclude 'MacSkuaPlayer' \
    "${OUT_DIR}/_publish_app/" "${MACOS_DIR}/"

cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.dll" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.deps.json" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.runtimeconfig.json" "${MACOS_DIR}/"
rsync -a --ignore-existing --include='*.dll' --exclude='*' "${OUT_DIR}/_publish_mgr/" "${MACOS_DIR}/"

mkdir -p "${MACOS_DIR}/MacSkuaPlayer"
cp -f "${PLAYER_SRC}" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
touch "${MACOS_DIR}/MacSkuaPlayer/no-sharp-snapshots"
chmod +x "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" "${MACOS_DIR}/MacSkua" "${MACOS_DIR}/MacSkua.Manager"

if [[ -f "${ROOT_DIR}/Skua.Plugin.SquadMonitor/Skua.Plugin.SquadMonitor.csproj" ]]; then
    echo "==> Building Host Plugin: Skua.Plugin.SquadMonitor..."
    "${DOTNET_BIN}" build "${ROOT_DIR}/Skua.Plugin.SquadMonitor/Skua.Plugin.SquadMonitor.csproj" \
        -c Release -m:1
    mkdir -p "${MACOS_DIR}/HostPlugins"
    cp -f "${ROOT_DIR}/Skua.Plugin.SquadMonitor/bin/Release/net10.0/Skua.Plugin.SquadMonitor.dll" \
        "${MACOS_DIR}/HostPlugins/Skua.Plugin.SquadMonitor.dll"
fi

if [[ -n "${SKADI_SRC}" && -f "${SKADI_SRC}/MacSkua.Skadi.csproj" ]]; then
    echo "==> Building partner module SKADI Assistant (MacSkua.Skadi.dll)..."
    SKADI_BUILD_ARGS=(-c Release -m:1 "-p:MacSkuaHostRoot=${ROOT_DIR}")
    if [[ -f "${SKADI_SRC}/obj/project.assets.json" ]] && grep -q "${ROOT_DIR}" "${SKADI_SRC}/obj/project.assets.json" 2>/dev/null; then
        SKADI_BUILD_ARGS+=(--no-restore)
    fi
    "${DOTNET_BIN}" build "${SKADI_SRC}/MacSkua.Skadi.csproj" "${SKADI_BUILD_ARGS[@]}"
    mkdir -p "${MACOS_DIR}/Modules/SKADI"
    cp -f "${SKADI_SRC}/bin/Release/net10.0/MacSkua.Skadi.dll" "${MACOS_DIR}/Modules/SKADI/MacSkua.Skadi.dll"
    [[ -f "${SKADI_SRC}/LICENSE-SKADI" ]] && cp -f "${SKADI_SRC}/LICENSE-SKADI" "${MACOS_DIR}/Modules/SKADI/LICENSE-SKADI"
    [[ -f "${SKADI_SRC}/COPYRIGHT-SKADI.md" ]] && cp -f "${SKADI_SRC}/COPYRIGHT-SKADI.md" "${MACOS_DIR}/Modules/SKADI/COPYRIGHT-SKADI.md"
fi

COSMETICS_DLL="${ROOT_DIR}/Skua.Plugin.Cosmetics/bin/Release/net10.0/Skua.Plugin.Cosmetics.dll"
if [[ -f "${COSMETICS_DLL}" ]]; then
    mkdir -p "${MACOS_DIR}/plugins"
    cp -f "${COSMETICS_DLL}" "${MACOS_DIR}/plugins/Skua.Plugin.Cosmetics.dll"
else
    echo "WARNING: Skua.Plugin.Cosmetics.dll not found at ${COSMETICS_DLL}" >&2
fi

rm -rf "${OUT_DIR}/_publish_app" "${OUT_DIR}/_publish_mgr"

xattr -cr "${APP_DIR}" 2>/dev/null || true
find "${MACOS_DIR}" -maxdepth 3 -type f -name "*.dll" -exec chmod 644 {} +

echo "==> Signing MacSkua.app with Hardened Runtime (identity: ${SIGN_IDENTITY})..."
find "${MACOS_DIR}" -type f \
    ! -name "MacSkua" \
    ! -name "MacSkua.Manager" \
    ! -name "MacSkuaPlayer" \
    ! -name "createdump" \
    ! -name "*.dylib" \
    -exec codesign --force --sign "${SIGN_IDENTITY}" {} \; 2>/dev/null || true

find "${MACOS_DIR}" -maxdepth 3 -type f -name "*.dylib" \
    -exec codesign --force --sign "${SIGN_IDENTITY}" --options runtime {} \; 2>/dev/null || true

if [[ -f "${MACOS_DIR}/createdump" ]]; then
    codesign --force --sign "${SIGN_IDENTITY}" --options runtime "${MACOS_DIR}/createdump" 2>/dev/null || true
fi
codesign --force --sign "${SIGN_IDENTITY}" --options runtime "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
codesign --force --sign "${SIGN_IDENTITY}" --options runtime --entitlements "${ENTITLEMENTS_FILE}" "${MACOS_DIR}/MacSkua.Manager"
codesign --force --sign "${SIGN_IDENTITY}" --options runtime --entitlements "${ENTITLEMENTS_FILE}" "${MACOS_DIR}/MacSkua"
codesign --force --sign "${SIGN_IDENTITY}" --options runtime --entitlements "${ENTITLEMENTS_FILE}" "${APP_DIR}"

if [[ "${SKIP_AUDIT}" -eq 0 && -x "${AUDIT_SCRIPT}" ]]; then
    "${AUDIT_SCRIPT}" "${APP_DIR}"
fi

echo "==> App bundle ready: ${APP_DIR} ($(du -sh "${APP_DIR}" | awk '{print $1}'))"

if [[ "${BUILD_ZIP}" -eq 1 ]]; then
    ZIP_PATH="${OUT_DIR}/MacSkua-${VERSION}-macos-arm64.zip"
    rm -f "${ZIP_PATH}"
    echo "==> Packaging ZIP: ${ZIP_PATH}..."
    (cd "${OUT_DIR}" && ditto -c -k --sequesterRsrc --keepParent "MacSkua.app" "${ZIP_PATH}")
    ls -lh "${ZIP_PATH}"
fi

if [[ "${BUILD_DMG}" -eq 1 ]]; then
    DMG_PATH="${OUT_DIR}/MacSkua-${VERSION}-macos-arm64.dmg"
    DMG_STAGE="${OUT_DIR}/_dmg_stage"
    rm -rf "${DMG_STAGE}" "${DMG_PATH}"
    mkdir -p "${DMG_STAGE}"
    cp -a "${APP_DIR}" "${DMG_STAGE}/MacSkua.app"
    ln -s /Applications "${DMG_STAGE}/Applications"
    if [[ -f "${OUT_DIR}/README-macOS.txt" ]]; then
        cp -f "${OUT_DIR}/README-macOS.txt" "${DMG_STAGE}/README-macOS.txt"
    fi
    echo "==> Packaging DMG: ${DMG_PATH}..."
    hdiutil create -volname "MacSkua ${VERSION}" \
        -srcfolder "${DMG_STAGE}" \
        -ov -format UDZO \
        "${DMG_PATH}"
    rm -rf "${DMG_STAGE}"
    ls -lh "${DMG_PATH}"
fi

echo "==> All done!"
