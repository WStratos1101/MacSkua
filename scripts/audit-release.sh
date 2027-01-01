#!/usr/bin/env bash
# © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

set -euo pipefail

APP_DIR="${1:-$(cd "$(dirname "$0")/.." && pwd)/MacSkua-mac-Portable/MacSkua.app}"
CONTENTS_DIR="${APP_DIR}/Contents"
MACOS_DIR="${CONTENTS_DIR}/MacOS"
RESOURCES_DIR="${CONTENTS_DIR}/Resources"
PLIST="${CONTENTS_DIR}/Info.plist"

PASS=0
FAIL=0

pass() {
    echo "  [PASS] $1"
    PASS=$((PASS + 1))
}

fail() {
    echo "  [FAIL] $1" >&2
    FAIL=$((FAIL + 1))
}

echo "==> Auditing MacSkua bundle: ${APP_DIR}"
if [[ ! -d "${APP_DIR}" ]]; then
    echo "ERROR: App bundle not found: ${APP_DIR}" >&2
    exit 1
fi

IS_UNIVERSAL=0
RUNTIME_ROOT="${MACOS_DIR}"
ASSETS_ROOT="${MACOS_DIR}"
if [[ -d "${RESOURCES_DIR}/runtime/arm64" && -d "${RESOURCES_DIR}/runtime/x64" ]]; then
    IS_UNIVERSAL=1
    RUNTIME_ROOT="${RESOURCES_DIR}/runtime"
    ASSETS_ROOT="${RESOURCES_DIR}"
    echo "    Mode: Universal macOS bundle (arm64 + x86_64, TN2206 in-process hostfxr)"
elif [[ -d "${MACOS_DIR}/arm64" && -d "${MACOS_DIR}/x64" ]]; then
    IS_UNIVERSAL=1
    echo "    Mode: Universal macOS bundle (arm64 + x86_64, in-process hostfxr)"
else
    echo "    Mode: Single-architecture macOS bundle"
fi

echo "--- [1/5] Code Signatures, Universal Slices & Hardened Runtime ---"
if codesign --verify --deep --strict "${APP_DIR}" 2>/dev/null; then
    pass "Bundle signature valid (codesign --verify --deep --strict)"
else
    fail "Bundle signature verification failed"
fi

if [[ "${IS_UNIVERSAL}" -eq 1 ]]; then
    for uni_bin in \
        "${MACOS_DIR}/MacSkua" \
        "${MACOS_DIR}/MacSkua.Manager" \
        "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"; do
        rel="${uni_bin#${MACOS_DIR}/}"
        archs="$(lipo -archs "${uni_bin}" 2>/dev/null || true)"
        if echo "${archs}" | grep -qw "arm64" && echo "${archs}" | grep -qw "x86_64"; then
            pass "Universal ${rel}: architectures [${archs}]"
        else
            fail "Universal ${rel} missing arm64/x86_64 slice (got: '${archs}')"
        fi
    done

    if [[ -f "${RUNTIME_ROOT}/arm64/libhostfxr.dylib" && -f "${RUNTIME_ROOT}/arm64/MacSkua.dll" \
        && -f "${RUNTIME_ROOT}/x64/libhostfxr.dylib" && -f "${RUNTIME_ROOT}/x64/MacSkua.dll" ]]; then
        pass "Both arm64 & x64 .NET 10 runtime slices present (libhostfxr.dylib + MacSkua.dll)"
    else
        fail "Missing arm64 or x64 .NET 10 runtime slice payloads under ${RUNTIME_ROOT}"
    fi

    if nm -arch x86_64 -u "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null | grep -q "objc_msgSend_stret"; then
        pass "Universal MacSkuaPlayer (x86_64 slice): objc_msgSend_stret ABI verified"
    else
        fail "Universal MacSkuaPlayer (x86_64 slice): missing objc_msgSend_stret ABI"
    fi
fi

DOTNET_BINS=(
    "${MACOS_DIR}/MacSkua"
    "${MACOS_DIR}/MacSkua.Manager"
)
ZERO_ENT_BINS=(
    "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"
)
ALL_EXECS=("${DOTNET_BINS[@]}" "${ZERO_ENT_BINS[@]}")

for bin in "${ALL_EXECS[@]}"; do
    rel="${bin#${MACOS_DIR}/}"
    if [[ ! -x "${bin}" ]]; then
        fail "Missing executable: ${rel}"
        continue
    fi
    info="$(codesign -dvvv "${bin}" 2>&1 || true)"
    if echo "${info}" | grep -q "flags=.*runtime"; then
        pass "${rel}: Hardened Runtime enabled"
    else
        fail "${rel}: Hardened Runtime flag missing"
    fi
done

dylib_total=0
dylib_bad=0
while IFS= read -r -d '' dylib; do
    dylib_total=$((dylib_total + 1))
    dinfo="$(codesign -dvvv "${dylib}" 2>&1 || true)"
    if ! echo "${dinfo}" | grep -q "flags=.*runtime"; then
        dylib_bad=$((dylib_bad + 1))
    fi
done < <(find "${CONTENTS_DIR}" -type f -name "*.dylib" -print0)
if [[ "${dylib_total}" -gt 0 && "${dylib_bad}" -eq 0 ]]; then
    pass "All ${dylib_total} native .dylib libraries have Hardened Runtime enabled"
else
    fail "${dylib_bad}/${dylib_total} native .dylib libraries missing Hardened Runtime"
fi

xattr_dlls="$(find "${CONTENTS_DIR}" -type f -name "*.dll" -exec xattr -p com.apple.cs.CodeDirectory {} \; 2>/dev/null | wc -l | tr -d ' ')"
if [[ "${xattr_dlls}" -eq 0 ]]; then
    pass "Managed .dll payloads sealed via CodeResources (zero fragile xattr signatures)"
else
    fail "Found ${xattr_dlls} .dll files with fragile xattr code signatures"
fi

echo "--- [2/5] Entitlements Policy ---"
for bin in "${ZERO_ENT_BINS[@]}"; do
    rel="${bin#${MACOS_DIR}/}"
    ent="$(codesign -d --entitlements - --xml "${bin}" 2>/dev/null || true)"
    if [[ -z "${ent}" ]] || ! echo "${ent}" | grep -q "<key>"; then
        pass "${rel}: 0 entitlements (strict native binary)"
    else
        fail "${rel} has unexpected entitlements: ${ent}"
    fi
done

FORBIDDEN_ENTITLEMENTS=(
    "com.apple.security.get-task-allow"
    "com.apple.security.cs.disable-executable-page-protection"
    "com.apple.security.device.audio-input"
    "com.apple.security.device.camera"
    "com.apple.security.automation.apple-events"
    "com.apple.security.personal-information.addressbook"
    "com.apple.security.personal-information.photos-library"
    "com.apple.security.files.all"
)

for bin in "${DOTNET_BINS[@]}"; do
    rel="${bin#${MACOS_DIR}/}"
    ent="$(codesign -d --entitlements - --xml "${bin}" 2>/dev/null || true)"
    if [[ -z "${ent}" ]]; then
        fail "${rel}: missing required .NET JIT entitlements"
        continue
    fi
    bad_found=0
    for forbidden in "${FORBIDDEN_ENTITLEMENTS[@]}"; do
        if echo "${ent}" | grep -q "${forbidden}"; then
            fail "${rel}: forbidden entitlement detected (${forbidden})"
            bad_found=1
        fi
    done
    if [[ "${bad_found}" -eq 0 ]]; then
        pass "${rel}: entitlements within minimal .NET 10 allowlist"
    fi
done

echo "--- [3/5] Forbidden Native Symbols (Anti-Keylogger / Anti-Capture, All Slices) ---"
FORBIDDEN_SYMBOLS_ALL=(
    "CGEventTapCreate"
    "CGWindowListCreateImage"
    "CGDisplayCreateImage"
    "SCScreenshotManager"
    "AXUIElementCreateSystemWide"
)
FORBIDDEN_SYMBOLS_DOTNET=(
    "IOHIDManagerRegisterInputValueCallback"
)

for bin in "${ALL_EXECS[@]}"; do
    rel="${bin#${MACOS_DIR}/}"
    name="$(basename "${bin}")"
    syms="$(nm -arch all -u "${bin}" 2>/dev/null || true)"
    bad_sym=0
    for sym in "${FORBIDDEN_SYMBOLS_ALL[@]}"; do
        if echo "${syms}" | grep -qw "${sym}\|_${sym}"; then
            fail "${rel}: forbidden symbol imported (${sym})"
            bad_sym=1
        fi
    done
    if [[ "${name}" != "MacSkuaPlayer" ]]; then
        for sym in "${FORBIDDEN_SYMBOLS_DOTNET[@]}"; do
            if echo "${syms}" | grep -qw "${sym}\|_${sym}"; then
                fail "${rel}: forbidden HID symbol imported (${sym})"
                bad_sym=1
            fi
        done
    fi
    if [[ "${bad_sym}" -eq 0 ]]; then
        pass "${rel}: zero forbidden spy/capture symbols (all slices)"
    fi
done

echo "--- [4/5] Metadata & Bundle Hygiene ---"
if [[ -f "${PLIST}" ]]; then
    if grep -Eiq "Co-Authored-By|Generated by|Claude|Gemini|Antigravity|OpenAI" "${PLIST}"; then
        fail "Info.plist contains disallowed attribution text"
    else
        pass "Info.plist metadata clean"
    fi
else
    fail "Missing Info.plist"
fi

ABS_APP_PATH="$(cd "$(dirname "${APP_DIR}")" && pwd)/$(basename "${APP_DIR}")"
if [[ "${ABS_APP_PATH}" != *"/AbyssalMacSkua/"* ]]; then
    leaked=0
    for dll in "${MACOS_DIR}/Skua.Core.dll" "${RUNTIME_ROOT}/arm64/Skua.Core.dll" "${RUNTIME_ROOT}/x64/Skua.Core.dll"; do
        if [[ -f "${dll}" ]] && grep -aq "AbyssalVirtualClock" "${dll}" 2>/dev/null; then
            leaked=1
        fi
    done
    if [[ "${leaked}" -eq 1 ]]; then
        fail "Abyssal-only VirtualClock leaked into Main MacSkua bundle (forbidden)"
    else
        pass "Main bundle clean of Abyssal-only test clock"
    fi
else
    pass "Abyssal staging isolation check active (VirtualClock locked to AbyssalMacSkua)"
fi

echo "--- [5/5] MacSkua x SKADI Assistant Separation, Plugins & Player Core ---"
SKADI_DIR="${ASSETS_ROOT}/Modules/SKADI"
SKADI_DLL="${SKADI_DIR}/MacSkua.Skadi.dll"
if [[ -f "${SKADI_DLL}" && -f "${SKADI_DIR}/LICENSE-SKADI" && -f "${SKADI_DIR}/COPYRIGHT-SKADI.md" ]]; then
    pass "Partner module Modules/SKADI/MacSkua.Skadi.dll + LICENSE-SKADI + COPYRIGHT-SKADI.md present"
else
    fail "Missing Modules/SKADI/MacSkua.Skadi.dll or SKADI license/copyright files"
fi

PLUGINS_DIR="${ASSETS_ROOT}/plugins"
if [[ -f "${PLUGINS_DIR}/Skua.Plugin.Cosmetics.dll" \
    && -f "${PLUGINS_DIR}/Skua.Plugin.DailyTracker.dll" \
    && -f "${PLUGINS_DIR}/Skua.Plugin.Omniscope.dll" ]]; then
    pass "Built-in client plugins bundled (Cosmetics, DailyTracker, Omniscope)"
else
    fail "Missing one or more built-in client plugins under ${PLUGINS_DIR}"
fi

if [[ -f "${SKADI_DLL}" ]] && grep -aq "LICENSE-SKADI" "${SKADI_DLL}" && grep -aq "WStratos1101/SKADI" "${SKADI_DLL}"; then
    pass "MacSkua.Skadi.dll carries proprietary LICENSE-SKADI & canonical repo metadata"
else
    fail "MacSkua.Skadi.dll missing proprietary copyright/license assembly metadata"
fi

host_clean=1
for host_dll in "${MACOS_DIR}/MacSkua.dll" "${RUNTIME_ROOT}/arm64/MacSkua.dll" "${RUNTIME_ROOT}/x64/MacSkua.dll"; do
    if [[ -f "${host_dll}" ]] && grep -aq "SkadiAuraSkillCatalog\|UltraSpeakerStrategy\|Skua\.App\.Avalonia\.Flash\.RawTcpFlashUtil" "${host_dll}" 2>/dev/null; then
        host_clean=0
    fi
done
if [[ "${host_clean}" -eq 1 ]]; then
    pass "MacSkua.dll (MIT host) is 100% free of proprietary SKADI implementation"
else
    fail "MacSkua.dll (MIT host) still embeds proprietary SKADI implementation"
fi

if [[ "${MACSKUA_ALLOW_LEGACY_MUGETSU:-0}" == "1" ]]; then
    pass "Mugetsu legacy override active (MACSKUA_ALLOW_LEGACY_MUGETSU=1)"
elif [[ "${IS_UNIVERSAL}" -eq 1 ]]; then
    tmp_audit_dir="$(mktemp -d)"
    trap 'rm -rf "${tmp_audit_dir}"' EXIT
    mugetsu_ok=1
    for slice in arm64 x86_64; do
        lipo -thin "${slice}" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" -output "${tmp_audit_dir}/player_${slice}" 2>/dev/null || mugetsu_ok=0
        if [[ ! -f "${tmp_audit_dir}/player_${slice}" ]] \
            || grep -aq "2\.0\.3-skua" "${tmp_audit_dir}/player_${slice}" 2>/dev/null \
            || ! grep -aq "3\.0\.0-skua" "${tmp_audit_dir}/player_${slice}" 2>/dev/null; then
            fail "MacSkuaPlayer (${slice} slice) is not Mugetsu 3.0.0-skua"
            mugetsu_ok=0
        fi
    done
    if [[ "${mugetsu_ok}" -eq 1 ]]; then
        pass "MacSkuaPlayer core verified on BOTH arm64 & x86_64 slices: Mugetsu 3.0.0-skua"
    fi
elif grep -aq "2\.0\.3-skua" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null || ! grep -aq "3\.0\.0-skua" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null; then
    fail "MacSkuaPlayer is not Mugetsu 3.0.0 (legacy 2.0.3 is locked unless MACSKUA_ALLOW_LEGACY_MUGETSU=1)"
else
    pass "MacSkuaPlayer core verified: Mugetsu 3.0.0-skua (legacy 2.0.3 locked)"
fi

echo "==> Audit summary: ${PASS} passed, ${FAIL} failed."
if [[ "${FAIL}" -gt 0 ]]; then
    exit 1
fi
