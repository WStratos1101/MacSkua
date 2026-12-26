<!-- © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. -->

# Homebrew Tap for MacSkua

Official Homebrew tap for [MacSkua](https://github.com/WStratos1101/MacSkua) (`arm64` Apple Silicon & `x86_64` Intel — Intel build is untested on real hardware).

## Install

```bash
brew tap WStratos1101/macskua
brew install --cask macskua
```

Or in a single command:

```bash
brew install --cask WStratos1101/macskua/macskua
```

*(If Homebrew 7+ prompts that the tap is untrusted, run `brew trust wstratos1101/macskua` once and re-run the install command.)*

Homebrew automatically selects `MacSkua-<version>-macos-arm64.dmg` on Apple Silicon Macs or `MacSkua-<version>-macos-x64.dmg` on Intel Macs, installs `MacSkua.app` into `/Applications`, and clears the Gatekeeper quarantine attribute (`xattr -cr`).

## Upgrade

```bash
brew upgrade --cask macskua
```

## Uninstall

```bash
brew uninstall --cask macskua
```

To also remove local app data (`~/Library/Application Support/MacSkua`):

```bash
brew uninstall --cask --zap macskua
```
