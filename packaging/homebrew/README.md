<!-- © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. -->

# Homebrew Tap for MacSkua

Kho cài đặt Homebrew chính thức cho [MacSkua](https://github.com/WStratos1101/MacSkua) — hỗ trợ cả Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`, đã kiểm thử) và Intel (`x86_64`, chưa kiểm thử thực tế).

---

## Tiếng Việt (copy-paste từng dòng)

### Bước 1 — Mở Terminal
Bấm `Cmd + Space` → gõ `Terminal` → bấm `Enter`.

### Bước 2 — Kiểm tra đã có Homebrew chưa
```bash
brew --version
```
- Nếu hiện `Homebrew 7.x.x` → bỏ qua Bước 3 và Bước 4, nhảy thẳng xuống Bước 5.
- Nếu hiện `command not found: brew` → làm tiếp Bước 3.

### Bước 3 — Cài Homebrew
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- Khi hỏi `Password:`, nhập mật khẩu mở máy Mac rồi bấm `Enter` (lúc gõ sẽ không hiện ký tự gì).
- Nếu hỏi `Press RETURN/ENTER to continue`, bấm `Enter`.

### Bước 4 — Kích hoạt lệnh `brew` (chọn đúng chip máy)
- Máy Apple Silicon (`M1 / M2 / M3 / M4`): chạy lần lượt 2 dòng sau:
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```
- Máy Intel (`Intel Core ...`): thường tự nhận sẵn; nếu vẫn báo `command not found`, chạy:
```bash
eval "$(/usr/local/bin/brew shellenv)"
```

### Bước 5 — Tin cậy kho cài đặt
```bash
brew trust wstratos1101/macskua
```
*(Bỏ qua nếu bản Homebrew cũ không có lệnh `trust`.)*

### Bước 6 — Cài MacSkua
Homebrew sẽ tự chọn đúng bản chip M (`arm64`) hoặc Intel (`x64`) và tự chạy `xattr -cr`:
```bash
brew install --cask WStratos1101/macskua/macskua
```

### Bước 7 — Mở ứng dụng
```bash
open /Applications/MacSkua.app
```

### Cập nhật / Gỡ cài đặt
```bash
brew upgrade --cask macskua
```
```bash
brew uninstall --cask macskua
```
Xóa cả dữ liệu cục bộ (`~/Library/Application Support/MacSkua`):
```bash
brew uninstall --cask --zap macskua
```

---

## English (copy-paste line by line)

1. Open Terminal (`Cmd + Space` → type `Terminal` → press `Enter`).
2. Check Homebrew:
```bash
brew --version
```
3. If not installed, install Homebrew (your password won't show while typing):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
4. Enable `brew` in your shell:
   - Apple Silicon (`M1 / M2 / M3 / M4`):
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```
   - Intel (`x86_64`, untested on real hardware): usually automatic; run if needed:
```bash
eval "$(/usr/local/bin/brew shellenv)"
```
5. Trust the tap (skip on older Homebrew without `trust`):
```bash
brew trust wstratos1101/macskua
```
6. Install MacSkua (auto-selects `arm64` or `x64` and clears Gatekeeper quarantine):
```bash
brew install --cask WStratos1101/macskua/macskua
```
7. Launch:
```bash
open /Applications/MacSkua.app
```
Upgrade / Uninstall:
```bash
brew upgrade --cask macskua
```
```bash
brew uninstall --cask macskua
```
