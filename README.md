<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao (NGB)
  scope: MacSkua macOS port (derivative MIT/GPL-3.0) and SKADI Assistant (original IP)
-->

# MacSkua v2.4.0

Skua for macOS — Apple Silicon (`arm64` + Metal) & Intel (`x86_64`, untested)

> [Tiếng Việt](#tiếng-việt) | [English](#english) | [Hướng dẫn SKADI (SKADI Guide)](SKADI_GUIDE.md)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

> [!NOTE]
> Hỗ trợ Apple Silicon (`arm64`) — Đã có bản Intel (`x86_64`, chưa kiểm thử)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Được kiểm thử đầy đủ và khuyên dùng (`MacSkua-2.4.0-macos-arm64.dmg`).
> - Intel (`x86_64`): Bản dựng riêng (`MacSkua-2.4.0-macos-x64.dmg` / `.zip`) chưa được test thực tế do nhóm không có máy Mac Intel. Vui lòng tự trải nghiệm và báo lỗi nếu gặp sự cố.

Lưu ý về nguồn gốc (Unofficial Fork): Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — nhóm sẽ tôn trọng và xử lý ngay.

---

### Có gì mới ở v2.4.0

#### 1. <img src="https://raw.githubusercontent.com/WStratos1101/MacSkua/main/Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI v2.4 — Danh mục Aura Skill thông minh & Ưu tiên Class
- Bộ nhận diện kỹ năng theo Aura (`SkadiAuraSkillCatalog`): Tự động chọn preset skill tối ưu theo từng class (như `Auto (Optimized)`, `CSS Max-Damage`, `CSS Standard`, `AI 22-Stack`, cùng các chế độ `Solo / Farm / Supp / Def / Atk / Dodge`), hỗ trợ tìm nhanh theo tên viết tắt class AQW và đồng bộ từ `AdvancedSkills.json`.
- Ưu tiên Class Override toàn cục: Khi bạn chỉ định class cho một slot trong SKADI, script `.cs` sẽ không tự ý ghi đè đổi sang class khác; tự lấy class từ Bank về Inventory nếu cần và áp dụng ngay preset skill tương ứng.
- Tự đồng bộ thông tin relogin cho các slot SKADI và cải thiện độ ổn định của chế độ Bot (.cs) và Assistant (Follow / Leech).
- Xem hướng dẫn sử dụng chi tiết tại [SKADI_GUIDE.md](SKADI_GUIDE.md).

#### 2. Trình phát Metal & Hiệu năng đa tài khoản
- Nâng cấp lõi `MacSkuaPlayer` giúp hình ảnh ổn định hơn, nhẹ RAM hơn trên máy Mac 8 GB.
- Giảm mạnh tải CPU nền khi mở nhiều tab nhờ tối ưu cách bot kiểm tra vật phẩm và trạng thái game.
- Chỉnh trực tiếp tùy chọn trình phát trong `Application Options → MacSkua Player` (chế độ hiệu năng, nội suy khung hình, giới hạn FPS, giới hạn bộ nhớ, hiện FPS).
- Sửa lỗi tự đăng nhập lại (Relogin) cho tài khoản Member khi server chạm giới hạn miễn phí.

#### 3. Tự cập nhật 1-click & Bảo mật tài khoản
- Tự cập nhật và quay lại bản cũ ngay trong menu `Options → Check for MacSkua Updates...` / `Rollback to Previous Version...` (tự sao lưu bản trước khi thay thế).
- Nâng cấp mã hóa mật khẩu cục bộ (tương thích ngược tài khoản cũ), hạn chế lộ thông tin đăng nhập qua tham số khởi chạy và đảm bảo lưu cài đặt an toàn.

---

### Hướng dẫn tải và cài đặt

#### Cách 1: Cài nhanh bằng Homebrew (khuyên dùng)

Tự động chọn đúng bản `arm64` (Apple Silicon) hoặc `x64` (Intel — chưa kiểm thử), cài `MacSkua.app` vào `/Applications` và gỡ sẵn cờ Gatekeeper (`xattr -cr`):

```bash
brew install --cask WStratos1101/macskua/macskua
```

*(Nếu Homebrew 7+ báo tap chưa được tin cậy, chạy `brew trust wstratos1101/macskua` một lần rồi chạy lại lệnh cài.)*

Cập nhật khi có bản mới:

```bash
brew upgrade --cask macskua
```

#### Cách 2: Tải thủ công từ GitHub Releases

| Bước | Máy Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Máy Intel (`x86_64` — chưa kiểm thử) |
| --- | --- | --- |
| 1. Kiểm tra chip máy | Bấm logo Apple góc trái trên → About This Mac. Dòng Chip ghi `Apple M1/M2/M3/M4`. | Bấm logo Apple góc trái trên → About This Mac. Dòng Processor ghi `Intel Core ...`. |
| 2. Kiểm tra macOS | Từ macOS 13.0 (Ventura) trở lên. Nếu thấp hơn, vào System Settings → General → Software Update để cập nhật. | Từ macOS 13.0 (Ventura) trở lên. |
| 3. Tải đúng file | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.4.0-macos-arm64.dmg` (khuyên dùng) hoặc `MacSkua-2.4.0-macos-arm64.zip`. | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.4.0-macos-x64.dmg` hoặc `MacSkua-2.4.0-macos-x64.zip`. |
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
   - Tắt hẳn mọi cửa sổ MacSkua cũ (`Cmd + Q`), xóa bản `MacSkua.app` cũ trong `Applications` trước khi kéo bản `v2.4.0` mới vào (hoặc dùng tính năng `Check for MacSkua Updates...` từ các bản v2.4.0 trở đi).
4. Cần giảm tải thêm khi mở nhiều hiệu ứng trong phòng đông người:
   - Bật `NoFX` hoặc `LagKiller` trên thanh công cụ, chỉnh `Performance Mode` / `Memory Limit` trong `Application Options → MacSkua Player`, hoặc bật `Abyssal` khi chạy nền xuyên đêm.
5. Crash bất thường:
   - Kiểm tra nhật ký lỗi cục bộ tại `~/Library/Application Support/MacSkua/crash_logs/` khi gửi báo lỗi.

---

### Ghi công (Credits)

Dự án này được xây dựng dựa trên công sức mã nguồn mở của cộng đồng:
- [auqw/skua](https://github.com/auqw/skua) — Framework Skua gốc, lõi tự động hóa và hệ sinh thái script cộng đồng.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) — Nền tảng chuyển đổi giao diện sang Avalonia đa nền tảng.
- [NinjaXz](https://github.com/NinjaXz) & các đóng góp viên VibeSkua — Dự án VibeSkua thượng nguồn (multi-tab, OMNISCOPE, Army Scheduler, Manager).
- [Ruffle](https://ruffle.rs/) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) — Trình giả lập Flash thuần Rust/Metal làm nền tảng cho `MacSkuaPlayer`.
- WStratos & Nguyễn Gia Bảo (NGB) — Thực hiện bản port macOS Apple Silicon (MacSkua), xây dựng SKADI Assistant và kiểm thử thực chiến toàn hệ thống.

---

### Bản quyền, Giấy phép & Miễn trừ trách nhiệm

- SKADI Assistant: Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo (`© 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.`).
- Phần còn lại của MacSkua là dự án phái sinh phát hành theo Giấy phép MIT của dự án thượng nguồn (`auqw/skua` và `VibeSkua`). Thành phần `MacSkuaPlayer` tuân theo giấy phép của Ruffle (MIT/Apache-2.0) và `skua-mugetsu` (GPL-3.0). WStratos và Nguyễn Gia Bảo không nhận bản quyền lên mã nguồn nền của các dự án thượng nguồn. Toàn bộ tài nguyên, dữ liệu và sở hữu trí tuệ của trò chơi thuộc về chủ sở hữu hợp pháp tương ứng.

Chỉ dùng cho mục đích học tập và cá nhân. Việc sử dụng phần mềm này có thể vi phạm Điều khoản Dịch vụ của trò chơi. Bạn tự chịu trách nhiệm với mọi rủi ro liên quan đến tài khoản. Phần mềm được cung cấp nguyên trạng (*"as is"*), không có bất kỳ bảo đảm nào.

---
---

<a id="english"></a>
## English

> [!NOTE]
> Apple Silicon (`arm64`) Primary — Intel (`x86_64`) Build Available (untested)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Fully tested and recommended (`MacSkua-2.4.0-macos-arm64.dmg`).
> - Intel (`x86_64`): A separate Intel build (`MacSkua-2.4.0-macos-x64.dmg` / `.zip`) is provided, untested on real hardware because the maintainers do not own an Intel Mac.

Unofficial Fork Disclaimer: This macOS port was created independently from the open-source (MIT) codebase and has not asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

---

### What's New in v2.4.0

#### 1. <img src="https://raw.githubusercontent.com/WStratos1101/MacSkua/main/Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI v2.4 — Aura-Aware Skill Presets & Class Override
- Aura-aware skill catalog (`SkadiAuraSkillCatalog`): Automatically selects optimized class rotations (`Auto (Optimized)`, `CSS Max-Damage`, `CSS Standard`, `AI 22-Stack`, plus `Solo / Farm / Supp / Def / Atk / Dodge`), supports AQW class abbreviation search, and discovers per-class modes from `AdvancedSkills.json`.
- Global Class Override priority: When a user picks a class override in SKADI, `.cs` scripts cannot overwrite it; SKADI automatically withdraws the class from Bank if needed, equips it, and applies the chosen skill preset.
- Automatic relogin credential and server sync for SKADI slots, plus smoother Bot (.cs) and Assistant (Follow / Leech) stability.
- See [SKADI_GUIDE.md](SKADI_GUIDE.md) for usage instructions.

#### 2. Native Metal Runtime & Multi-Account Performance
- Upgraded `MacSkuaPlayer` for steadier frame pacing and lower memory usage on 8 GB Macs.
- Noticeably lower background CPU across multiple tabs thanks to lighter item and state checks.
- Live player settings right inside `Application Options → MacSkua Player` (performance mode, frame interpolation, FPS limit, memory limit, show FPS).
- Fixed Member relogin when a target server reaches its free-player cap.

#### 3. 1-Click Self-Update & Account Security
- Update or roll back directly from `Options → Check for MacSkua Updates...` / `Rollback to Previous Version...` with automatic backup.
- Stronger local password encryption (backward-compatible with older accounts), safer credential passing at launch, and atomic settings saves.

---

### Download & Installation

#### Option 1: Install via Homebrew (recommended)

Automatically downloads the right build (`arm64` for Apple Silicon or `x64` for Intel — untested), installs `MacSkua.app` into `/Applications`, and clears the Gatekeeper quarantine attribute (`xattr -cr`):

```bash
brew install --cask WStratos1101/macskua/macskua
```

*(If Homebrew 7+ prompts that the tap is untrusted, run `brew trust wstratos1101/macskua` once and re-run the install command.)*

Upgrade to newer releases:

```bash
brew upgrade --cask macskua
```

#### Option 2: Manual download from GitHub Releases

| Step | Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Intel (`x86_64` — untested) |
| --- | --- | --- |
| 1. Check your chip | Apple menu → About This Mac → Chip: `Apple M1/M2/M3/M4`. | Apple menu → About This Mac → Processor: `Intel Core ...`. |
| 2. Check macOS | macOS 13.0 (Ventura) or newer. | macOS 13.0 (Ventura) or newer. |
| 3. Download | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.4.0-macos-arm64.dmg` (recommended) or `MacSkua-2.4.0-macos-arm64.zip`. | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.4.0-macos-x64.dmg` or `MacSkua-2.4.0-macos-x64.zip`. |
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
   - Quit all running MacSkua windows (`Cmd + Q`), remove the old `MacSkua.app` from `Applications`, then drag the new `v2.4.0` app in (or use `Check for MacSkua Updates...` from v2.4.0 onward).
4. Extra performance headroom in crowded rooms:
   - Use `NoFX` or `LagKiller` on the toolbar, adjust `Performance Mode` / `Memory Limit` in `Application Options → MacSkua Player`, or toggle `Abyssal` for overnight background sessions.
5. Unexpected crashes:
   - Check local crash logs at `~/Library/Application Support/MacSkua/crash_logs/` when reporting an issue.

---

### Credits

- [auqw/skua](https://github.com/auqw/skua) — Original Skua framework, core automation API, and community script ecosystem.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) — Cross-platform Avalonia UI foundation.
- [NinjaXz](https://github.com/NinjaXz) and VibeSkua contributors — Upstream VibeSkua workspace, OMNISCOPE, Army Scheduler, and Manager.
- [Ruffle](https://ruffle.rs/) and [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) — Native Rust/Metal Flash runtime powering `MacSkuaPlayer`.
- WStratos & Nguyen Gia Bao (NGB) — macOS Apple Silicon port (MacSkua), SKADI Assistant, and live testing.

---

### Copyright, License and Disclaimer

- SKADI Assistant: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
- The rest of MacSkua is a derivative project provided under the upstream MIT License (`auqw/skua` and `VibeSkua`). `MacSkuaPlayer` follows the licenses of Ruffle (MIT/Apache-2.0) and `skua-mugetsu` (GPL-3.0). WStratos and Nguyen Gia Bao do not claim copyright over the upstream codebase. Original game assets and intellectual property remain the property of their respective owners.

Educational and personal use only. Use of this software may violate the associated game's Terms of Service. You are responsible for all account risks. The project is provided "as is", without warranty.
