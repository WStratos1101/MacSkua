<!-- © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. -->

# Homebrew Tap for MacSkua

Kho cài đặt Homebrew chính thức cho [MacSkua](https://github.com/WStratos1101/MacSkua) — hỗ trợ cả Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`, đã kiểm thử) và Intel (`x86_64`, chưa kiểm thử thực tế).

> [Tiếng Việt](#tiếng-việt) | [English](#english)

---

<a id="tiếng-việt"></a>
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
Kiểm tra tại logo Apple góc trái trên → About This Mac.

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
Cập nhật khi có bản mới:
```bash
brew upgrade --cask macskua
```
Gỡ cài đặt:
```bash
brew uninstall --cask macskua
```
Xóa cả dữ liệu cục bộ (`~/Library/Application Support/MacSkua`):
```bash
brew uninstall --cask --zap macskua
```

---

<a id="english"></a>
## English (copy-paste line by line)

Official Homebrew tap for [MacSkua](https://github.com/WStratos1101/MacSkua) — supports both Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`, tested) and Intel (`x86_64`, untested on real hardware).

### Step 1 — Open Terminal
Press `Cmd + Space` → type `Terminal` → press `Enter`.

### Step 2 — Check if Homebrew is already installed
```bash
brew --version
```
- If it prints `Homebrew 7.x.x` → skip Steps 3 and 4, go straight to Step 5.
- If it prints `command not found: brew` → continue to Step 3.

### Step 3 — Install Homebrew
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- When prompted for `Password:`, type your Mac login password and press `Enter` (nothing will appear on screen while typing — this is normal).
- If prompted `Press RETURN/ENTER to continue`, press `Enter`.

### Step 4 — Enable the `brew` command (pick your chip)
Check your chip via the Apple menu (top-left) → About This Mac.

- Apple Silicon (`M1 / M2 / M3 / M4`): paste these 2 lines one by one (press `Enter` after each):
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```

- Intel (`Intel Core ...`): usually works automatically; run this only if `brew` still says `command not found`:
```bash
eval "$(/usr/local/bin/brew shellenv)"
```

### Step 5 — Trust the tap
```bash
brew trust wstratos1101/macskua
```
*(Skip this step if your Homebrew version does not have the `trust` command.)*

### Step 6 — Install MacSkua
Homebrew automatically downloads the right Apple Silicon (`arm64`) or Intel (`x64`) build and runs `xattr -cr` for you:
```bash
brew install --cask WStratos1101/macskua/macskua
```

### Step 7 — Launch the app
```bash
open /Applications/MacSkua.app
```

### Upgrade / Uninstall
Upgrade to the latest release:
```bash
brew upgrade --cask macskua
```
Uninstall:
```bash
brew uninstall --cask macskua
```
Remove local app data as well (`~/Library/Application Support/MacSkua`):
```bash
brew uninstall --cask --zap macskua
```
