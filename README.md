<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao
  scope: MacSkua (MIT/GPL-3.0 open-source host) x SKADI Assistant (proprietary All Rights Reserved partner module)
-->

# MacSkua × SKADI Assistant v2.5.0

Skua for macOS — Apple Silicon (`arm64` + Metal IOSurface) & Intel (`x86_64`, untested)

> [Tiếng Việt](#tiếng-việt) | [English](#english) | [Hướng dẫn SKADI (SKADI Guide)](SKADI_GUIDE.md) | [Bản quyền & Giấy phép (Copyright)](COPYRIGHT.md)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

> [!NOTE]
> Hỗ trợ Apple Silicon (`arm64`) — Đã có bản Intel (`x86_64`, chưa kiểm thử)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Được kiểm thử đầy đủ và khuyên dùng (`MacSkua-2.5.0-macos-arm64.dmg`).
> - Intel (`x86_64`): Bản dựng riêng (`MacSkua-2.5.0-macos-x64.dmg` / `.zip`) chưa được test thực tế do nhóm không có máy Mac Intel. Vui lòng tự trải nghiệm và báo lỗi nếu gặp sự cố.

> [!IMPORTANT]
> Phân tách rõ hai thành phần: MacSkua × SKADI Assistant
>
> - MacSkua là dự án mã nguồn mở (MIT) port từ `auqw/skua` và `VibeSkua` sang macOS; riêng trình phát `MacSkuaPlayer` tuân theo giấy phép Ruffle (MIT/Apache-2.0) và `skua-mugetsu` (GPL-3.0).
> - SKADI Assistant là module đối tác độc lập, mã nguồn đóng (All Rights Reserved), do Wstratos và Nguyễn Gia Bảo sở hữu hoàn toàn ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)). Bản phát hành chính thức của MacSkua đóng gói sẵn `Modules/SKADI/MacSkua.Skadi.dll` và nạp động qua cầu nối mỏng MIT (`Skua.App.Avalonia/Bridges/Skadi/`).
> - Mã nguồn công khai của MacSkua không chứa mã nguồn độc quyền của SKADI. Giấy phép MIT/GPL-3.0 của MacSkua không áp dụng cho SKADI Assistant — xem chi tiết tại [LICENSE-SKADI](LICENSE-SKADI) và [COPYRIGHT.md](COPYRIGHT.md).

Lưu ý về nguồn gốc (Unofficial Fork): Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — nhóm sẽ tôn trọng và xử lý ngay.

---

### Có gì mới ở v2.5.0

#### 1. Kiến trúc 1 cửa sổ thật (Metal IOSurface) & Lõi Mugetsu 3.0.0-skua.1
- Chuyển hoàn toàn từ cơ chế 2 cửa sổ đè nhau sang 1 cửa sổ duy nhất bằng Metal IOSurface triple-buffer: không còn hiện tượng giật khung game khi bấm thanh công cụ, không lệch vị trí hoặc lộ nền đen khi mở hộp thoại / Mission Control.
- Nâng cấp lõi `MacSkuaPlayer` lên Mugetsu `3.0.0-skua.1` (Ruffle `0.8.0`) kèm cờ `no-sharp-snapshots` giúp icon aura hiển thị sắc nét, đã dọn sạch các block patch lặp trong `app.rs`.
- Chế độ Abyssal (Zero-Render) giữ mức tiêu thụ CPU của các tab ẩn ở khoảng 0.3–0.4%/tab, chủ động xả VRAM/heap để chạy nhiều tài khoản ổn định trên máy Mac 8 GB RAM.

#### 2. Chạy trực tiếp file `.gbot` (Grimoire)
- Tích hợp sẵn bộ parser và runner `.gbot` ngay trong MacSkua: mở và chạy trực tiếp các file bot Grimoire song song với kho script `.cs` của Skua.

#### 3. Tách module độc lập: MacSkua × <img src="https://raw.githubusercontent.com/WStratos1101/MacSkua/main/Skua.Shared.Avalonia/Assets/skadi-icon.png" width="20" height="20" alt="SKADI" align="absmiddle" /> SKADI Assistant
- SKADI Assistant được tách thành assembly độc lập `Modules/SKADI/MacSkua.Skadi.dll` (đi kèm `LICENSE-SKADI` và `COPYRIGHT-SKADI.md`), nạp động tại thời điểm chạy qua giao diện cầu nối MIT (`ISkadiContracts.cs` / `SkadiModuleLoader.cs`) và không liên kết với `MacSkuaPlayer` (GPL-3.0).
- Launcher Autopilot mới: Bật chế độ Auto ngay trên tab Launcher mà không cần file `.cs` — tự chọn boss HP cao nhất, chạy combo theo aura class, Anti-Counter thời gian thực, Smart Heal cho bản thân/đồng đội và tự nhường khi bạn chạy script `.cs`.
- Lõi Ultra Boss riêng trong SKADI (hiện hỗ trợ chiến thuật chuyên biệt cho Ultra Speaker): tự khóa các chế độ dễ xung đột (`CopyWalk`, `AlwaysGoto`, `PassiveAttack`) khi chạy preset Ultra.
- Hợp nhất tầng giao thức TCP/SmartFox gọn gàng hơn và đọc cell map trực tiếp từ SWF.
- Xem hướng dẫn sử dụng chi tiết tại [SKADI_GUIDE.md](SKADI_GUIDE.md).

#### 4. Plugin Cosmetics tích hợp sẵn (`Override Preview`)
- Đóng gói sẵn plugin `Skua.Plugin.Cosmetics.dll` trong `MacSkua.app` (tự động đồng bộ vào thư mục `plugins` khi mở app).
- Bổ sung tính năng Override Preview để ghi đè xem trước vật phẩm ngay trong Inventory kèm nút khôi phục nguyên trạng, hỗ trợ thư mục custom SWF cục bộ (`CustomCosmetics`).

#### 5. Độ ổn định đa tab & Bảo mật đóng gói
- Chuyển giao tiếp giữa các tab sang kết nối TCP loopback bền vững (`PersistentBackendClient`), giảm độ trễ và hạn chế rớt lệnh khi điều khiển nhiều tài khoản cùng lúc.
- Che thông tin nhạy cảm trong log (`CredentialRedactor`), ký Hardened Runtime cho toàn bộ binary trong bundle và kiểm định tự động trước phát hành (12/12 hạng mục PASS: 0 entitlement thừa trên `MacSkuaPlayer`, 0 API gián điệp/chụp màn hình).

---

### Hướng dẫn tải và cài đặt (cho người mới, chỉ cần copy-paste)

Cách này dùng được cho cả hai loại máy Mac: Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`, đã kiểm thử) và Intel (`x86_64`, chưa kiểm thử thực tế).

#### Cách 1: Cài bằng Homebrew (copy-paste từng dòng — khuyên dùng)

Bước 1 — Mở Terminal:
Bấm tổ hợp phím `Cmd + Space` → gõ `Terminal` → bấm `Enter`.

Bước 2 — Kiểm tra máy đã có Homebrew chưa (copy dòng dưới dán vào Terminal rồi bấm `Enter`):
```bash
brew --version
```
- Nếu hiện chữ dạng `Homebrew 7.x.x` → máy đã có sẵn, chuyển thẳng xuống Bước 5.
- Nếu hiện `command not found: brew` → làm tiếp Bước 3.

Bước 3 — Cài Homebrew (chờ vài phút cho máy tự tải):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- Khi thấy chữ `Password:`, nhập mật khẩu đăng nhập máy Mac của bạn rồi bấm `Enter`.
- Lưu ý: lúc gõ mật khẩu màn hình sẽ không hiện dấu chấm hay ký tự gì — cứ gõ đúng rồi bấm `Enter`.
- Nếu thấy hỏi `Press RETURN/ENTER to continue`, bấm `Enter`.

Bước 4 — Kích hoạt lệnh `brew` (chọn đúng loại chip máy của bạn; kiểm tra tại logo Apple góc trái trên → About This Mac):

- Máy Apple Silicon (chip `M1 / M2 / M3 / M4`): dán lần lượt 2 dòng sau (mỗi dòng bấm `Enter`):
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```

- Máy Intel (dòng Processor ghi `Intel Core ...`): thường đã tự nhận sẵn, không cần làm gì thêm (hoặc dán dòng dưới nếu vẫn báo `command not found`):
```bash
eval "$(/usr/local/bin/brew shellenv)"
```

Bước 5 — Cấp quyền tin cậy cho kho cài đặt MacSkua:
```bash
brew trust wstratos1101/macskua
```
*(Nếu Homebrew báo không có lệnh `trust` vì bạn dùng bản Homebrew cũ hơn 7.x, bỏ qua bước này và làm tiếp Bước 6.)*

Bước 6 — Cài MacSkua (Homebrew tự chọn đúng bản chip M hoặc Intel và tự bỏ chặn Gatekeeper):
```bash
brew install --cask WStratos1101/macskua/macskua
```

Bước 7 — Mở ứng dụng:
```bash
open /Applications/MacSkua.app
```
Từ các lần sau, bạn mở MacSkua bình thường từ Launchpad hoặc Spotlight.

Cập nhật MacSkua khi có bản mới (copy 1 dòng này vào Terminal):
```bash
brew upgrade --cask macskua
```

Gỡ cài đặt (nếu cần):
```bash
brew uninstall --cask macskua
```

---

#### Cách 2: Không dùng Homebrew (tải thủ công từ GitHub Releases)

| Bước | Máy Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Máy Intel (`x86_64` — chưa kiểm thử) |
| --- | --- | --- |
| 1. Kiểm tra chip máy | Bấm logo Apple góc trái trên → About This Mac. Dòng Chip ghi `Apple M1/M2/M3/M4`. | Bấm logo Apple góc trái trên → About This Mac. Dòng Processor ghi `Intel Core ...`. |
| 2. Kiểm tra macOS | Từ macOS 13.0 (Ventura) trở lên. Nếu thấp hơn, vào System Settings → General → Software Update để cập nhật. | Từ macOS 13.0 (Ventura) trở lên. |
| 3. Tải đúng file | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.5.0-macos-arm64.dmg` (khuyên dùng) hoặc `MacSkua-2.5.0-macos-arm64.zip`. | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.5.0-macos-x64.dmg` hoặc `MacSkua-2.5.0-macos-x64.zip`. |
| 4. Cài đặt app | Mở file `.dmg` (hoặc giải nén `.zip`), kéo icon `MacSkua` thả vào thư mục `Applications`. | Mở file `.dmg` (hoặc giải nén `.zip`), kéo icon `MacSkua` thả vào thư mục `Applications`. |
| 5. Bỏ chặn lần đầu | Mở Terminal (`Cmd + Space`, gõ `Terminal` rồi Enter), dán lệnh sau và bấm Enter:<br>`xattr -cr /Applications/MacSkua.app` | Mở Terminal, dán lệnh sau và bấm Enter:<br>`xattr -cr /Applications/MacSkua.app` |
| 6. Mở ứng dụng | Mở MacSkua từ Launchpad / Spotlight, hoặc chạy `open /Applications/MacSkua.app` trong Terminal. | Mở MacSkua từ Launchpad / Spotlight, hoặc chạy `open /Applications/MacSkua.app`. |

> Dữ liệu người dùng (tài khoản, cấu hình, script, crash logs) được lưu trữ hoàn toàn nội bộ trên máy tại `~/Library/Application Support/MacSkua`, không tải lên máy chủ chung và không thu thập dữ liệu người dùng.

---

### Xử lý sự cố (Troubleshooting)

1. Bị chặn mở app bởi Gatekeeper trên macOS Sequoia (15+):
   - Vì MacSkua là dự án cộng đồng chưa ký chứng chỉ trả phí của Apple, macOS sẽ báo `"MacSkua" chưa được mở` kèm nút `Chuyển vào Thùng rác` / `Xong`.
   - Bấm `Xong` → mở `System Settings` → `Privacy & Security` → kéo xuống mục `Security` bấm `Open Anyway` và xác nhận mật khẩu / Touch ID.
   - Nếu không thấy nút `Open Anyway`, chạy trong Terminal:
   ```bash
   sudo xattr -rd com.apple.quarantine /Applications/MacSkua.app
   open /Applications/MacSkua.app
   ```
2. Báo lỗi `"MacSkua" is damaged and can't be opened`:
   - Chạy lệnh sau trong Terminal để xóa cờ tải về và ký lại cục bộ:
   ```bash
   xattr -cr /Applications/MacSkua.app
   codesign --force --deep --sign - /Applications/MacSkua.app
   ```
3. Mở bản mới nhưng thấy giao diện cũ hoặc chạy song song 2 bản:
   - Tắt hẳn mọi cửa sổ MacSkua cũ (`Cmd + Q`), xóa bản `MacSkua.app` cũ trong `Applications` trước khi kéo bản `v2.5.0` mới vào (hoặc dùng `brew upgrade --cask macskua` / `Options → Check for MacSkua Updates...`).
4. Cần giảm tải thêm khi treo nhiều tài khoản:
   - Bật `NoFX` hoặc `LagKiller` trên thanh công cụ, chỉnh `Performance Mode` / `Memory Limit` trong `Application Options → MacSkua Player`, hoặc bật `Abyssal` khi chạy nền xuyên đêm.
5. Crash bất thường:
   - Kiểm tra nhật ký lỗi cục bộ tại `~/Library/Application Support/MacSkua/crash_logs/` khi gửi báo lỗi.

---

### Ghi công (Credits)

Dự án này được xây dựng dựa trên công sức mã nguồn mở của cộng đồng:
- [auqw/skua](https://github.com/auqw/skua) — Framework Skua gốc, lõi tự động hóa và hệ sinh thái script cộng đồng.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) — Nền tảng chuyển đổi giao diện sang Avalonia đa nền tảng.
- [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua) — Dự án VibeSkua thượng nguồn (multi-tab, OMNISCOPE, Army Scheduler, Manager).
- [Ruffle](https://ruffle.rs/) & [mugetsu](https://github.com/mugetsu-aqw/mugetsu) / [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) — Trình giả lập Flash thuần Rust/Metal làm nền tảng cho `MacSkuaPlayer`.
- Wstratos & Nguyễn Gia Bảo — Thực hiện bản port macOS (MacSkua), kiến trúc Metal IOSurface 1 cửa sổ, tích hợp `.gbot`, phát triển SKADI Assistant và kiểm thử thực chiến toàn hệ thống.

---

### Bản quyền, Giấy phép & Miễn trừ trách nhiệm

| Thành phần | Quyền sở hữu / Dự án gốc | Giấy phép |
| --- | --- | --- |
| SKADI Assistant (`Modules/SKADI/MacSkua.Skadi.dll`) | Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)) | Độc quyền — All Rights Reserved ([LICENSE-SKADI](LICENSE-SKADI)) |
| MacSkua host, UI Avalonia & cầu nối MIT (`Bridges/Skadi/`) | `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua`, bản port macOS bởi Wstratos & Nguyễn Gia Bảo | MIT ([LICENSE](LICENSE)) |
| `MacSkuaPlayer` (lõi Ruffle + tích hợp Skua) | [Ruffle](https://github.com/ruffle-rs/ruffle) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | MIT/Apache-2.0 & GPL-3.0 |

Wstratos và Nguyễn Gia Bảo không nhận bản quyền lên mã nguồn nền của các dự án thượng nguồn. Toàn bộ tài nguyên, dữ liệu và sở hữu trí tuệ của trò chơi thuộc về Artix Entertainment, LLC.

Chỉ dùng cho mục đích học tập và cá nhân. Việc sử dụng phần mềm này có thể vi phạm Điều khoản Dịch vụ của trò chơi. Bạn tự chịu trách nhiệm với mọi rủi ro liên quan đến tài khoản. Phần mềm được cung cấp nguyên trạng (*"as is"*), không có bất kỳ bảo đảm nào.

---
---

<a id="english"></a>
## English

> [!NOTE]
> Apple Silicon (`arm64`) Primary — Intel (`x86_64`) Build Available (untested)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Fully tested and recommended (`MacSkua-2.5.0-macos-arm64.dmg`).
> - Intel (`x86_64`): A separate Intel build (`MacSkua-2.5.0-macos-x64.dmg` / `.zip`) is provided, untested on real hardware because the maintainers do not own an Intel Mac.

> [!IMPORTANT]
> Module Separation: MacSkua × SKADI Assistant
>
> - MacSkua is an open-source (MIT) macOS port built on `auqw/skua` and `VibeSkua`; its `MacSkuaPlayer` core follows Ruffle (MIT/Apache-2.0) and `skua-mugetsu` (GPL-3.0).
> - SKADI Assistant is an independent proprietary partner module (All Rights Reserved) owned exclusively by Wstratos & Nguyen Gia Bao ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)). Official MacSkua releases bundle `Modules/SKADI/MacSkua.Skadi.dll` dynamically through a thin MIT bridge (`Skua.App.Avalonia/Bridges/Skadi/`).
> - The public MacSkua source tree contains no proprietary SKADI implementation. MacSkua's MIT/GPL-3.0 licenses do not cover SKADI Assistant — see [LICENSE-SKADI](LICENSE-SKADI) and [COPYRIGHT.md](COPYRIGHT.md).

Unofficial Fork Disclaimer: This macOS port was created independently from the open-source (MIT) codebase and has not asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

---

### What's New in v2.5.0

#### 1. True Single-Window Architecture (Metal IOSurface) & Mugetsu 3.0.0-skua.1 Core
- Replaced the legacy 2-window overlay with a true single-window Metal IOSurface triple-buffer pipeline: no more viewport flicker on toolbar clicks, window drift, or black backdrop flashes during dialogs and Mission Control.
- Upgraded `MacSkuaPlayer` to Mugetsu `3.0.0-skua.1` (Ruffle `0.8.0`) with `no-sharp-snapshots` for crisp aura icons and cleaned duplicate patch blocks in `app.rs`.
- Abyssal Mode (Zero-Render) keeps hidden tabs around 0.3–0.4% CPU per tab with proactive VRAM/heap cleanup for smooth multi-account sessions on 8 GB Macs.

#### 2. Native `.gbot` (Grimoire) Script Runner
- Built-in `.gbot` parser and runner directly inside MacSkua, letting you run Grimoire `.gbot` scripts alongside Skua `.cs` scripts in the same client.

#### 3. Standalone Module Architecture: MacSkua × <img src="https://raw.githubusercontent.com/WStratos1101/MacSkua/main/Skua.Shared.Avalonia/Assets/skadi-icon.png" width="20" height="20" alt="SKADI" align="absmiddle" /> SKADI Assistant
- SKADI Assistant is now packaged as a separate assembly (`Modules/SKADI/MacSkua.Skadi.dll` with `LICENSE-SKADI` and `COPYRIGHT-SKADI.md`), loaded dynamically at runtime via the thin MIT bridge (`ISkadiContracts.cs` / `SkadiModuleLoader.cs`) with no linkage into `MacSkuaPlayer` (GPL-3.0).
- New Launcher Autopilot: Toggle Auto directly on the Metal Launcher tab without a `.cs` script — auto-targets highest-MaxHP bosses, runs aura-aware class rotations, real-time Anti-Counter, Smart Heal, and yields automatically when a `.cs` script starts.
- Dedicated SKADI Ultra Boss core (currently featuring Ultra Speaker strategy), automatically locking conflicting routines (`CopyWalk`, `AlwaysGoto`, `PassiveAttack`) when Ultra preset is active.
- Consolidated TCP/SmartFox protocol layer and direct SWF map cell discovery.
- See [SKADI_GUIDE.md](SKADI_GUIDE.md) for usage instructions.

#### 4. Bundled Cosmetics Plugin (`Override Preview`)
- `Skua.Plugin.Cosmetics.dll` is now bundled inside `MacSkua.app` and automatically synced to your `plugins` directory on launch.
- Adds client-side Override Preview inside Inventory with one-click restore, plus local custom SWF override support (`CustomCosmetics`).

#### 5. Multi-Tab Reliability & Release Hardening
- Persistent loopback TCP IPC (`PersistentBackendClient`) reduces polling overhead and prevents dropped commands across multiple tabs.
- Credential redaction in logs (`CredentialRedactor`), Hardened Runtime signing across all bundle binaries, and automated release security audits (12/12 PASS: zero extra entitlements on `MacSkuaPlayer`, zero screen-capture or keylogger symbols).

---

### Download & Installation (beginner-friendly, copy-paste line by line)

Works for both Mac architectures: Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`, tested) and Intel (`x86_64`, untested on real hardware).

#### Option 1: Install via Homebrew (recommended)

Step 1 — Open Terminal:
Press `Cmd + Space` → type `Terminal` → press `Enter`.

Step 2 — Check if Homebrew is already installed (paste this line and press `Enter`):
```bash
brew --version
```
- If it prints something like `Homebrew 7.x.x` → skip straight to Step 5.
- If it says `command not found: brew` → continue to Step 3.

Step 3 — Install Homebrew (wait a few minutes for it to finish):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- When prompted for `Password:`, type your Mac login password and press `Enter`.
- Note: nothing appears on screen while typing your password — this is normal.
- If prompted `Press RETURN/ENTER to continue`, press `Enter`.

Step 4 — Enable the `brew` command (pick your chip; check via Apple menu → About This Mac):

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

Step 5 — Trust the MacSkua tap:
```bash
brew trust wstratos1101/macskua
```
*(If an older Homebrew version reports `unknown command: trust`, skip this step and go to Step 6.)*

Step 6 — Install MacSkua (automatically downloads the right M-series or Intel build and clears Gatekeeper quarantine):
```bash
brew install --cask WStratos1101/macskua/macskua
```

Step 7 — Launch MacSkua:
```bash
open /Applications/MacSkua.app
```
Afterwards, launch MacSkua anytime from Launchpad or Spotlight.

Upgrade when a new release comes out:
```bash
brew upgrade --cask macskua
```

Uninstall (if needed):
```bash
brew uninstall --cask macskua
```

---

#### Option 2: Manual download from GitHub Releases (no Homebrew required)

| Step | Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Intel (`x86_64` — untested) |
| --- | --- | --- |
| 1. Check your chip | Apple menu → About This Mac → Chip: `Apple M1/M2/M3/M4`. | Apple menu → About This Mac → Processor: `Intel Core ...`. |
| 2. Check macOS | macOS 13.0 (Ventura) or newer. | macOS 13.0 (Ventura) or newer. |
| 3. Download | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.5.0-macos-arm64.dmg` (recommended) or `MacSkua-2.5.0-macos-arm64.zip`. | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.5.0-macos-x64.dmg` or `MacSkua-2.5.0-macos-x64.zip`. |
| 4. Install | Open the `.dmg` (or unzip `.zip`) and drag `MacSkua` into `Applications`. | Open the `.dmg` (or unzip `.zip`) and drag `MacSkua` into `Applications`. |
| 5. First launch | Open Terminal (`Cmd + Space`, type `Terminal`, Enter) and run:<br>`xattr -cr /Applications/MacSkua.app` | Open Terminal and run:<br>`xattr -cr /Applications/MacSkua.app` |
| 6. Launch | Open MacSkua from Launchpad / Spotlight, or run `open /Applications/MacSkua.app`. | Open MacSkua from Launchpad / Spotlight, or run `open /Applications/MacSkua.app`. |

> User data (accounts, settings, scripts, crash logs) is stored strictly locally on your Mac at `~/Library/Application Support/MacSkua` — nothing is uploaded to any shared server and no user data is collected.

---

### Troubleshooting

1. Blocked by Gatekeeper on macOS Sequoia (15+):
   - Click `Done` (do not click `Move to Trash`) → open `System Settings` → `Privacy & Security` → scroll to `Security` and click `Open Anyway`, then confirm with your password / Touch ID.
   - If `Open Anyway` does not appear, run in Terminal:
   ```bash
   sudo xattr -rd com.apple.quarantine /Applications/MacSkua.app
   open /Applications/MacSkua.app
   ```
2. `"MacSkua" is damaged and can't be opened`:
   ```bash
   xattr -cr /Applications/MacSkua.app
   codesign --force --deep --sign - /Applications/MacSkua.app
   ```
3. Seeing the old UI after updating:
   - Quit all running MacSkua windows (`Cmd + Q`), remove the old `MacSkua.app` from `Applications`, then drag the new `v2.5.0` app in (or use `brew upgrade --cask macskua` / `Options → Check for MacSkua Updates...`).
4. Extra performance headroom for multi-account sessions:
   - Use `NoFX` or `LagKiller` on the toolbar, adjust `Performance Mode` / `Memory Limit` in `Application Options → MacSkua Player`, or toggle `Abyssal` for overnight background sessions.
5. Unexpected crashes:
   - Check local crash logs at `~/Library/Application Support/MacSkua/crash_logs/` when reporting an issue.

---

### Credits

- [auqw/skua](https://github.com/auqw/skua) — Original Skua framework, core automation API, and community script ecosystem.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) — Cross-platform Avalonia UI foundation.
- [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua) — Upstream VibeSkua workspace, OMNISCOPE, Army Scheduler, and Manager.
- [Ruffle](https://ruffle.rs/) and [mugetsu](https://github.com/mugetsu-aqw/mugetsu) / [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) — Native Rust/Metal Flash runtime powering `MacSkuaPlayer`.
- Wstratos & Nguyen Gia Bao — macOS port (MacSkua), single-window Metal IOSurface architecture, `.gbot` integration, SKADI Assistant, and live testing.

---

### Copyright, License and Disclaimer

| Component | Ownership / Upstream Project | License |
| --- | --- | --- |
| SKADI Assistant (`Modules/SKADI/MacSkua.Skadi.dll`) | © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)) | Proprietary — All Rights Reserved ([LICENSE-SKADI](LICENSE-SKADI)) |
| MacSkua host, Avalonia UI & MIT bridge (`Bridges/Skadi/`) | `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua`, macOS port by Wstratos & Nguyen Gia Bao | MIT ([LICENSE](LICENSE)) |
| `MacSkuaPlayer` (Ruffle core + Skua integration) | [Ruffle](https://github.com/ruffle-rs/ruffle) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | MIT/Apache-2.0 & GPL-3.0 |

Wstratos and Nguyen Gia Bao do not claim copyright over the upstream codebase. Original game assets and intellectual property belong to Artix Entertainment, LLC.

Educational and personal use only. Use of this software may violate the associated game's Terms of Service. You are responsible for all account risks. The project is provided "as is", without warranty.
