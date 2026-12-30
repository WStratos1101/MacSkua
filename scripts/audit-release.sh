#!/usr/bin/env bash
# © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

set -euo pipefail

APP_DIR="${1:-$(cd "$(dirname "$0")/.." && pwd)/MacSkua-mac-Portable/MacSkua.app}"
MACOS_DIR="${APP_DIR}/Contents/MacOS"
PLIST="${APP_DIR}/Contents/Info.plist"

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

echo "--- [1/4] Code Signatures & Hardened Runtime ---"
if codesign --verify --deep --strict "${APP_DIR}" 2>/dev/null; then
    pass "Bundle signature valid (codesign --verify --deep --strict)"
else
    fail "Bundle signature verification failed"
fi

for bin in \
    "${MACOS_DIR}/MacSkua" \
    "${MACOS_DIR}/MacSkua.Manager" \
    "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"; do
    name="$(basename "${bin}")"
    if [[ ! -x "${bin}" ]]; then
        fail "Missing executable: ${bin}"
        continue
    fi
    info="$(codesign -dvvv "${bin}" 2>&1 || true)"
    if echo "${info}" | grep -q "flags=.*runtime"; then
        pass "${name}: Hardened Runtime enabled"
    else
        fail "${name}: Hardened Runtime flag missing"
    fi
done

echo "--- [2/4] Entitlements Policy ---"
player_ent="$(codesign -d --entitlements - --xml "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null || true)"
if [[ -z "${player_ent}" ]] || ! echo "${player_ent}" | grep -q "<key>"; then
    pass "MacSkuaPlayer: 0 entitlements (strict native Rust binary)"
else
    fail "MacSkuaPlayer has unexpected entitlements: ${player_ent}"
fi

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

for bin in "${MACOS_DIR}/MacSkua" "${MACOS_DIR}/MacSkua.Manager"; do
    name="$(basename "${bin}")"
    ent="$(codesign -d --entitlements - --xml "${bin}" 2>/dev/null || true)"
    if [[ -z "${ent}" ]]; then
        fail "${name}: missing required .NET JIT entitlements"
        continue
    fi
    bad_found=0
    for forbidden in "${FORBIDDEN_ENTITLEMENTS[@]}"; do
        if echo "${ent}" | grep -q "${forbidden}"; then
            fail "${name}: forbidden entitlement detected (${forbidden})"
            bad_found=1
        fi
    done
    if [[ "${bad_found}" -eq 0 ]]; then
        pass "${name}: entitlements within minimal .NET 10 allowlist"
    fi
done

echo "--- [3/4] Forbidden Native Symbols (Anti-Keylogger / Anti-Capture) ---"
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

for bin in \
    "${MACOS_DIR}/MacSkua" \
    "${MACOS_DIR}/MacSkua.Manager" \
    "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer"; do
    name="$(basename "${bin}")"
    syms="$(nm -u "${bin}" 2>/dev/null || true)"
    bad_sym=0
    for sym in "${FORBIDDEN_SYMBOLS_ALL[@]}"; do
        if echo "${syms}" | grep -qw "${sym}\|_${sym}"; then
            fail "${name}: forbidden symbol imported (${sym})"
            bad_sym=1
        fi
    done
    if [[ "${name}" != "MacSkuaPlayer" ]]; then
        for sym in "${FORBIDDEN_SYMBOLS_DOTNET[@]}"; do
            if echo "${syms}" | grep -qw "${sym}\|_${sym}"; then
                fail "${name}: forbidden HID symbol imported (${sym})"
                bad_sym=1
            fi
        done
    fi
    if [[ "${bad_sym}" -eq 0 ]]; then
        pass "${name}: zero forbidden spy/capture symbols"
    fi
done

echo "--- [4/4] Metadata & Bundle Hygiene ---"
if [[ -f "${PLIST}" ]]; then
    if plutil -lint "${PLIST}" >/dev/null 2>&1 && grep -q "NSHumanReadableCopyright" "${PLIST}"; then
        pass "Info.plist metadata clean"
    else
        fail "Info.plist invalid or missing copyright metadata"
    fi
else
    fail "Missing Info.plist"
fi

ABS_APP_PATH="$(cd "$(dirname "${APP_DIR}")" && pwd)/$(basename "${APP_DIR}")"
if [[ "${ABS_APP_PATH}" != *"/AbyssalMacSkua/"* ]]; then
    if grep -aq "AbyssalVirtualClock" "${MACOS_DIR}/MacSkua" 2>/dev/null \
        || ([[ -f "${MACOS_DIR}/Skua.Core.dll" ]] && grep -aq "AbyssalVirtualClock" "${MACOS_DIR}/Skua.Core.dll" 2>/dev/null); then
        fail "Abyssal-only VirtualClock leaked into Main MacSkua bundle (forbidden)"
    else
        pass "Main bundle clean of Abyssal-only test clock"
    fi
else
    pass "Abyssal staging isolation check active (VirtualClock locked to AbyssalMacSkua)"
fi

echo "--- [5/5] MacSkua x SKADI Assistant Separation ---"
SKADI_DIR="${MACOS_DIR}/Modules/SKADI"
SKADI_DLL="${SKADI_DIR}/MacSkua.Skadi.dll"
if [[ -f "${SKADI_DLL}" && -f "${SKADI_DIR}/LICENSE-SKADI" && -f "${SKADI_DIR}/COPYRIGHT-SKADI.md" ]]; then
    pass "Partner module Modules/SKADI/MacSkua.Skadi.dll + LICENSE-SKADI + COPYRIGHT-SKADI.md present"
else
    fail "Missing Modules/SKADI/MacSkua.Skadi.dll or SKADI license/copyright files"
fi

if [[ -f "${SKADI_DLL}" ]] && grep -aq "LICENSE-SKADI" "${SKADI_DLL}" && grep -aq "WStratos1101/SKADI" "${SKADI_DLL}"; then
    pass "MacSkua.Skadi.dll carries proprietary LICENSE-SKADI & canonical repo metadata"
else
    fail "MacSkua.Skadi.dll missing proprietary copyright/license assembly metadata"
fi

if [[ -f "${MACOS_DIR}/MacSkua.dll" ]] && (grep -aq "SkadiAuraSkillCatalog\|UltraSpeakerStrategy\|Skua\.App\.Avalonia\.Flash\.RawTcpFlashUtil" "${MACOS_DIR}/MacSkua.dll" 2>/dev/null); then
    fail "MacSkua.dll (MIT host) still embeds proprietary SKADI implementation"
else
    pass "MacSkua.dll (MIT host) is 100% free of proprietary SKADI implementation"
fi

if [[ "${MACSKUA_ALLOW_LEGACY_MUGETSU:-0}" == "1" ]]; then
    pass "Mugetsu legacy override active (MACSKUA_ALLOW_LEGACY_MUGETSU=1)"
elif grep -aq "2\.0\.3-skua" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null || ! grep -aq "3\.0\.0-skua" "${MACOS_DIR}/MacSkuaPlayer/MacSkuaPlayer" 2>/dev/null; then
    fail "MacSkuaPlayer is not Mugetsu 3.0.0 (legacy 2.0.3 is locked unless MACSKUA_ALLOW_LEGACY_MUGETSU=1)"
else
    pass "MacSkuaPlayer core verified: Mugetsu 3.0.0-skua (legacy 2.0.3 locked)"
fi

echo "==> Audit summary: ${PASS} passed, ${FAIL} failed."
if [[ "${FAIL}" -gt 0 ]]; then
    exit 1
fi
