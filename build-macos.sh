#!/usr/bin/env bash
# © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
OUT_DIR="${ROOT_DIR}/MacSkua-mac-Portable"
APP_DIR="${OUT_DIR}/MacSkua.app"
APP_BUNDLE_NAME="$(basename "${APP_DIR}")"
CONTENTS_DIR="${APP_DIR}/Contents"
MACOS_DIR="${CONTENTS_DIR}/MacOS"
RESOURCES_DIR="${CONTENTS_DIR}/Resources"

PLAYER_ARM64="${ROOT_DIR}/MacSkuaPlayer/MacSkuaPlayer"
PLAYER_X64="${MACSKUA_PLAYER_X64:-}"
if [[ -z "${PLAYER_X64}" ]]; then
    if [[ -x "${ROOT_DIR}/MacSkuaPlayer/MacSkuaPlayer-x64" ]]; then
        PLAYER_X64="${ROOT_DIR}/MacSkuaPlayer/MacSkuaPlayer-x64"
    elif [[ -x "${ROOT_DIR}/../MacSkua for Intel/MacSkuaPlayer/MacSkuaPlayer" ]]; then
        PLAYER_X64="${ROOT_DIR}/../MacSkua for Intel/MacSkuaPlayer/MacSkuaPlayer"
    elif [[ -x "${ROOT_DIR}/../../MacSkua for Intel/MacSkuaPlayer/MacSkuaPlayer" ]]; then
        PLAYER_X64="${ROOT_DIR}/../../MacSkua for Intel/MacSkuaPlayer/MacSkuaPlayer"
    fi
fi

LAUNCHER_SRC="${ROOT_DIR}/Build/macskua_universal_launcher.c"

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
VERSION="${VERSION:-2.7.0}"

BUILD_UNIVERSAL=1
BUILD_ZIP=0
BUILD_DMG=0
SKIP_AUDIT=0
for arg in "$@"; do
    case "${arg}" in
        --universal) BUILD_UNIVERSAL=1 ;;
        --arm64-only) BUILD_UNIVERSAL=0 ;;
        --zip) BUILD_ZIP=1 ;;
        --dmg) BUILD_DMG=1 ;;
        --all) BUILD_ZIP=1; BUILD_DMG=1 ;;
        --skip-audit) SKIP_AUDIT=1 ;;
        -h|--help)
            echo "Usage: ./build-macos.sh [--universal|--arm64-only] [--zip] [--dmg] [--all] [--skip-audit]"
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

verify_mugetsu_player() {
    local bin="$1"
    local label="$2"
    if [[ ! -x "${bin}" ]]; then
        echo "ERROR: Missing native MacSkuaPlayer (${label}) at ${bin}" >&2
        exit 1
    fi
    if [[ "${MACSKUA_ALLOW_LEGACY_MUGETSU:-0}" != "1" ]]; then
        if grep -aq "2\.0\.3-skua" "${bin}" || ! grep -aq "3\.0\.0-skua" "${bin}"; then
            echo "ERROR: Legacy Mugetsu 2.0.3 detected or Mugetsu 3.0.0 missing in ${bin} (${label})." >&2
            exit 1
        fi
    fi
}

echo "==> Checking prerequisites (version=${VERSION}, universal=${BUILD_UNIVERSAL})..."
verify_mugetsu_player "${PLAYER_ARM64}" "arm64"
if [[ "${BUILD_UNIVERSAL}" -eq 1 ]]; then
    if [[ -z "${PLAYER_X64}" || ! -x "${PLAYER_X64}" ]]; then
        echo "ERROR: Universal build requires x86_64 MacSkuaPlayer (set MACSKUA_PLAYER_X64 or keep 'MacSkua for Intel/MacSkuaPlayer/MacSkuaPlayer')." >&2
        exit 1
    fi
    verify_mugetsu_player "${PLAYER_X64}" "x86_64"
    if ! nm -u "${PLAYER_X64}" 2>/dev/null | grep -q "objc_msgSend_stret"; then
        echo "ERROR: x86_64 MacSkuaPlayer is missing objc_msgSend_stret ABI symbol (required on Intel Macs)." >&2
        exit 1
    fi
    if [[ ! -f "${LAUNCHER_SRC}" ]]; then
        echo "ERROR: Missing Universal host source at ${LAUNCHER_SRC}" >&2
        exit 1
    fi
fi

thin_universal_dylibs() {
    local dir="$1"
    local target_arch="$2"
    while IFS= read -r -d '' dylib; do
        local archs
        archs="$(lipo -archs "${dylib}" 2>/dev/null || true)"
        if echo "${archs}" | grep -qw "arm64" && echo "${archs}" | grep -qw "x86_64"; then
            lipo -thin "${target_arch}" "${dylib}" -output "${dylib}.thin"
            mv -f "${dylib}.thin" "${dylib}"
        fi
    done < <(find "${dir}" -maxdepth 1 -type f -name "*.dylib" -print0)
}

publish_slice() {
    local rid="$1"
    local target_dir="$2"
    local mach_arch="$3"
    local remove_apphosts="$4"
    local tmp_app="${OUT_DIR}/_publish_app_${rid}"
    local tmp_mgr="${OUT_DIR}/_publish_mgr_${rid}"

    rm -rf "${tmp_app}" "${tmp_mgr}"
    echo "==> Publishing Skua.App.Avalonia (${rid}, self-contained, -m:1)..."
    "${DOTNET_BIN}" publish "${ROOT_DIR}/Skua.App.Avalonia/Skua.App.Avalonia.csproj" \
        -c Release -r "${rid}" --self-contained true -m:1 \
        -p:PublishSingleFile=false \
        -o "${tmp_app}"

    echo "==> Publishing Skua.Manager.Avalonia (${rid}, self-contained, -m:1)..."
    "${DOTNET_BIN}" publish "${ROOT_DIR}/Skua.Manager.Avalonia/Skua.Manager.Avalonia.csproj" \
        -c Release -r "${rid}" --self-contained true -m:1 \
        -p:PublishSingleFile=false \
        -o "${tmp_mgr}"

    mkdir -p "${target_dir}"
    rsync -a --delete --exclude 'MacSkuaPlayer' --exclude '*.pdb' --exclude '*.xml' "${tmp_app}/" "${target_dir}/"

    cp -f "${tmp_mgr}/MacSkua.Manager" "${target_dir}/"
    cp -f "${tmp_mgr}/MacSkua.Manager.dll" "${target_dir}/"
    cp -f "${tmp_mgr}/MacSkua.Manager.deps.json" "${target_dir}/"
    cp -f "${tmp_mgr}/MacSkua.Manager.runtimeconfig.json" "${target_dir}/"
    rsync -a --ignore-existing --include='*.dll' --exclude='*' "${tmp_mgr}/" "${target_dir}/"

    if [[ "${remove_apphosts}" -eq 1 ]]; then
        rm -f "${target_dir}/MacSkua" "${target_dir}/MacSkua.Manager"
    else
        chmod +x "${target_dir}/MacSkua" "${target_dir}/MacSkua.Manager"
    fi

    thin_universal_dylibs "${target_dir}" "${mach_arch}"

    rm -rf "${tmp_app}" "${tmp_mgr}"
}

echo "==> Assembling ${APP_BUNDLE_NAME}..."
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
  <string>© 2026 Wstratos &amp; Nguyen Gia Bao. All rights reserved. MIT License — Built on auqw/skua &amp; VibeSkua.</string>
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

if [[ "${BUILD_UNIVERSAL}" -eq 1 ]]; then
    publish_slice "osx-arm64" "${RESOURCES_DIR}/runtime/arm64" "arm64" 1
    publish_slice "osx-x64" "${RESOURCES_DIR}/runtime/x64" "x86_64" 1

    for shared_file in QuestData.json AdvancedSkills.json skua.swf; do
        if [[ -f "${RESOURCES_DIR}/runtime/arm64/${shared_file}" ]]; then
            cp -f "${RESOURCES_DIR}/runtime/arm64/${shared_file}" "${RESOURCES_DIR}/${shared_file}"
            rm -f "${RESOURCES_DIR}/runtime/arm64/${shared_file}" "${RESOURCES_DIR}/runtime/x64/${shared_file}"
        fi
    done

    echo "==> Compiling Universal In-Process .NET 10 Hosts (MacSkua & MacSkua.Manager)..."
    clang -std=c11 -O2 -Wall -Wextra -Werror -Wpedantic \
        -arch arm64 -arch x86_64 \
        -mmacosx-version-min=13.0 \
        -DMACSKUA_ENTRY_DLL='"MacSkua.dll"' \
        "${LAUNCHER_SRC}" -o "${MACOS_DIR}/MacSkua"
    clang -std=c11 -O2 -Wall -Wextra -Werror -Wpedantic \
        -arch arm64 -arch x86_64 \
        -mmacosx-version-min=13.0 \
        -DMACSKUA_ENTRY_DLL='"MacSkua.Manager.dll"' \
        "${LAUNCHER_SRC}" -o "${MACOS_DIR}/MacSkua.Manager"
    chmod +x "${MACOS_DIR}/MacSkua" "${MACOS_DIR}/MacSkua.Manager"

    echo "==> Creating Universal MacSkuaPlayer via lipo (arm64 + x86_64)..."
    mkdir -p "${MACOS_DIR}/MacSkuaPlayer"
    lipo -create "${PLAYER_ARM64}" "${PLAYER_X64}" -output "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
    chmod +x "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
else
    publish_slice "osx-arm64" "${MACOS_DIR}" "arm64" 0
    mkdir -p "${MACOS_DIR}/MacSkuaPlayer"
    cp -f "${PLAYER_ARM64}" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
    chmod +x "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
fi

ASSETS_ROOT="${MACOS_DIR}"
if [[ "${BUILD_UNIVERSAL}" -eq 1 ]]; then
    ASSETS_ROOT="${RESOURCES_DIR}"
fi

if [[ -f "${ROOT_DIR}/Skua.Plugin.SquadMonitor/Skua.Plugin.SquadMonitor.csproj" ]]; then
    echo "==> Building Host Plugin: Skua.Plugin.SquadMonitor..."
    "${DOTNET_BIN}" build "${ROOT_DIR}/Skua.Plugin.SquadMonitor/Skua.Plugin.SquadMonitor.csproj" \
        -c Release -m:1
    mkdir -p "${ASSETS_ROOT}/HostPlugins"
    cp -f "${ROOT_DIR}/Skua.Plugin.SquadMonitor/bin/Release/net10.0/Skua.Plugin.SquadMonitor.dll" \
        "${ASSETS_ROOT}/HostPlugins/Skua.Plugin.SquadMonitor.dll"
fi

mkdir -p "${ASSETS_ROOT}/plugins"
for plugin_name in Skua.Plugin.Cosmetics Skua.Plugin.DailyTracker Skua.Plugin.Omniscope; do
    plugin_csproj="${ROOT_DIR}/${plugin_name}/${plugin_name}.csproj"
    if [[ -f "${plugin_csproj}" ]]; then
        echo "==> Building Client Plugin: ${plugin_name}..."
        "${DOTNET_BIN}" build "${plugin_csproj}" -c Release -m:1
        plugin_dll="${ROOT_DIR}/${plugin_name}/bin/Release/net10.0/${plugin_name}.dll"
        if [[ -f "${plugin_dll}" ]]; then
            cp -f "${plugin_dll}" "${ASSETS_ROOT}/plugins/${plugin_name}.dll"
        fi
    fi
done

if [[ -n "${SKADI_SRC}" && -f "${SKADI_SRC}/MacSkua.Skadi.csproj" ]]; then
    echo "==> Building partner module SKADI Assistant (MacSkua.Skadi.dll)..."
    SKADI_BUILD_ARGS=(-c Release -m:1 "-p:MacSkuaHostRoot=${ROOT_DIR}")
    if [[ -f "${SKADI_SRC}/obj/project.assets.json" ]] && grep -qF "\"${ROOT_DIR}/Skua.App.Avalonia/Skua.App.Avalonia.csproj\"" "${SKADI_SRC}/obj/project.assets.json" 2>/dev/null; then
        SKADI_BUILD_ARGS+=(--no-restore)
    fi
    "${DOTNET_BIN}" build "${SKADI_SRC}/MacSkua.Skadi.csproj" "${SKADI_BUILD_ARGS[@]}"
    mkdir -p "${ASSETS_ROOT}/Modules/SKADI"
    cp -f "${SKADI_SRC}/bin/Release/net10.0/MacSkua.Skadi.dll" "${ASSETS_ROOT}/Modules/SKADI/MacSkua.Skadi.dll"
    [[ -f "${SKADI_SRC}/LICENSE-SKADI" ]] && cp -f "${SKADI_SRC}/LICENSE-SKADI" "${ASSETS_ROOT}/Modules/SKADI/LICENSE-SKADI"
    [[ -f "${SKADI_SRC}/COPYRIGHT-SKADI.md" ]] && cp -f "${SKADI_SRC}/COPYRIGHT-SKADI.md" "${ASSETS_ROOT}/Modules/SKADI/COPYRIGHT-SKADI.md"
fi

xattr -cr "${APP_DIR}" 2>/dev/null || true
find "${CONTENTS_DIR}" -type f -name "*.dll" -exec chmod 644 {} +

CODESIGN_COMMON=(--force --sign "${SIGN_IDENTITY}" --options runtime)
if [[ "${SIGN_IDENTITY}" != "-" ]]; then
    CODESIGN_COMMON+=(--timestamp)
fi

echo "==> Signing ${APP_BUNDLE_NAME} Mach-O binaries with Hardened Runtime (identity: ${SIGN_IDENTITY})..."
while IFS= read -r -d '' dylib; do
    codesign "${CODESIGN_COMMON[@]}" "${dylib}"
done < <(find "${CONTENTS_DIR}" -type f -name "*.dylib" -print0)

while IFS= read -r -d '' dump_bin; do
    codesign "${CODESIGN_COMMON[@]}" "${dump_bin}"
done < <(find "${CONTENTS_DIR}" -type f -name "createdump" -print0)

codesign "${CODESIGN_COMMON[@]}" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
codesign "${CODESIGN_COMMON[@]}" --entitlements "${ENTITLEMENTS_FILE}" "${MACOS_DIR}/MacSkua.Manager"
codesign "${CODESIGN_COMMON[@]}" --entitlements "${ENTITLEMENTS_FILE}" "${MACOS_DIR}/MacSkua"
codesign "${CODESIGN_COMMON[@]}" --entitlements "${ENTITLEMENTS_FILE}" "${APP_DIR}"

if [[ "${SKIP_AUDIT}" -eq 0 && -x "${AUDIT_SCRIPT}" ]]; then
    "${AUDIT_SCRIPT}" "${APP_DIR}"
fi

echo "==> App bundle ready: ${APP_DIR} ($(du -sh "${APP_DIR}" | awk '{print $1}'))"

ARCH_SUFFIX="macos-arm64"
if [[ "${BUILD_UNIVERSAL}" -eq 1 ]]; then
    ARCH_SUFFIX="macos-universal"
fi

if [[ "${BUILD_ZIP}" -eq 1 ]]; then
    ZIP_PATH="${OUT_DIR}/MacSkua-${VERSION}-${ARCH_SUFFIX}.zip"
    rm -f "${ZIP_PATH}"
    echo "==> Packaging ZIP: ${ZIP_PATH}..."
    (cd "${OUT_DIR}" && ditto -c -k --sequesterRsrc --keepParent "${APP_BUNDLE_NAME}" "${ZIP_PATH}")
    ls -lh "${ZIP_PATH}"
fi

if [[ "${BUILD_DMG}" -eq 1 ]]; then
    DMG_PATH="${OUT_DIR}/MacSkua-${VERSION}-${ARCH_SUFFIX}.dmg"
    DMG_STAGE="${OUT_DIR}/_dmg_stage"
    rm -rf "${DMG_STAGE}" "${DMG_PATH}"
    mkdir -p "${DMG_STAGE}"
    cp -a "${APP_DIR}" "${DMG_STAGE}/${APP_BUNDLE_NAME}"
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
