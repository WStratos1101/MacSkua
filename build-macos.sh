#!/usr/bin/env bash
# MacSkua — macOS Apple Silicon (arm64) Self-Contained App Bundle, ZIP & DMG Builder
# macOS Port Credits: Wstratos & Nguyen Gia Bao (MIT License, based on auqw/skua & VibeSkua)
# Note: Apple Silicon (arm64) ONLY — Intel (x86_64) is intentionally not supported.

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
OUT_DIR="${ROOT_DIR}/MacSkua-mac-Portable"
APP_DIR="${OUT_DIR}/MacSkua.app"
CONTENTS_DIR="${APP_DIR}/Contents"
MACOS_DIR="${CONTENTS_DIR}/MacOS"
RESOURCES_DIR="${CONTENTS_DIR}/Resources"
PLAYER_SRC="${ROOT_DIR}/MacSkuaPlayer/MacSkuaPlayer"
ICON_SRC="${ROOT_DIR}/Skua.App.Avalonia/Assets/AppIcon.icns"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "${ROOT_DIR}/Directory.Build.props" | head -n 1)"
VERSION="${VERSION:-2.3.0}"

BUILD_ZIP=0
BUILD_DMG=0
for arg in "$@"; do
    case "${arg}" in
        --zip) BUILD_ZIP=1 ;;
        --dmg) BUILD_DMG=1 ;;
        --all) BUILD_ZIP=1; BUILD_DMG=1 ;;
        -h|--help)
            echo "Usage: ./build-macos.sh [--zip] [--dmg] [--all]"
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

echo "==> Assembling MacSkua.app..."
mkdir -p "${MACOS_DIR}" "${RESOURCES_DIR}"

# Generate Contents/Info.plist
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

# Merge published self-contained files into Contents/MacOS
rsync -a --delete \
    --exclude 'MacSkuaPlayer' \
    "${OUT_DIR}/_publish_app/" "${MACOS_DIR}/"

# Copy Manager binary, managed DLLs, and self-contained runtimeconfig/deps
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.dll" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.deps.json" "${MACOS_DIR}/"
cp -f "${OUT_DIR}/_publish_mgr/MacSkua.Manager.runtimeconfig.json" "${MACOS_DIR}/"

# Bundle native arm64 Metal MacSkuaPlayer (with no-sharp-snapshots so AQW aura icons render cleanly)
mkdir -p "${MACOS_DIR}/MacSkuaPlayer"
cp -f "${PLAYER_SRC}" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
touch "${MACOS_DIR}/MacSkuaPlayer/no-sharp-snapshots"
chmod +x "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" "${MACOS_DIR}/MacSkua" "${MACOS_DIR}/MacSkua.Manager"

# Clean temporary staging folders
rm -rf "${OUT_DIR}/_publish_app" "${OUT_DIR}/_publish_mgr"

# Strip quarantine attributes and apply clean ad-hoc signature
xattr -cr "${APP_DIR}" 2>/dev/null || true
codesign --force --deep --sign - "${APP_DIR}"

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
