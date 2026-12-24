<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao (NGB)
  scope: MacSkua macOS port (derivative MIT/GPL-3.0) and SKADI Assistant (original IP)
-->

# MacSkua v2.3.0

Skua for macOS — Apple Silicon (`arm64` + Metal) & Intel (`x86_64`, untested)

> [Tiếng Việt](#tiếng-việt) | [English](#english) | [Hướng dẫn SKADI (SKADI Guide)](SKADI_GUIDE.md)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

> [!NOTE]
> Hỗ trợ Apple Silicon (`arm64`) — Đã có bản Intel (`x86_64`, chưa kiểm thử)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Được kiểm thử đầy đủ và khuyên dùng (`MacSkua-2.3.0-macos-arm64.dmg`).
> - Intel (`x86_64`): Bản dựng riêng (`MacSkua-2.3.0-macos-x64.dmg`) chưa được test thực tế do nhóm không có máy Mac Intel. Vui lòng tự trải nghiệm và báo lỗi nếu gặp sự cố.

Lưu ý về nguồn gốc (Unofficial Fork): Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — nhóm sẽ tôn trọng và xử lý ngay.

Lưu ý hệ Vibe Coding: Dự án này theo trường phái *AI-assisted workflows alongside manual engineering and testing* — nói nôm na cho dễ hiểu là AI chỉ phụ một tay, chứ phần engineering, sửa bug, tối ưu và test sấp mặt trên con Mac 8 GB RAM vẫn là Wstratos và NGB còng lưng ra làm (kèm cà phê và niềm tin *"build ra 0 error mà chưa nướng chín thanh RAM là ship"*). Nếu bạn mở source thấy đoạn nào hơi nghệ thuật trừu tượng, chúc mừng: đó là *mì Ý thủ công* chính hiệu.

---

### Có gì mới ở v2.3.0

#### 1. <img src="Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI v2.3 — Tách riêng chế độ Bot và Assistant
Phiên bản của SKADI nay đồng bộ trực tiếp theo MacSkua (`v2.3`), tái cấu trúc giao diện gọn gàng hơn và tách bạch hoàn toàn hai mục đích sử dụng độc lập thay vì gộp chung như trước:
- Chế độ Bot (.cs): Chạy kịch bản tự động `.cs` đồng loạt cùng thanh điều khiển chính (`Load All` / `Start All` / `Stop All`), tự đồng bộ cấu hình tùy chọn từ tab chính sang các tài khoản đồng hành.
- Chế độ Assistant (Mới): Dành cho lối chơi đi theo đội trưởng (Leader), hỗ trợ hai kiểu hoạt động là Follow (đi theo hỗ trợ chiến đấu) và Leech (đi theo ăn ké an toàn), kèm mục mở rộng `See more` ngay trên bảng chính và tùy chỉnh nhanh từng tài khoản.
- Chống xung đột và đăng nhập trùng: Hai chế độ tự động loại trừ nhau để không giành quyền điều khiển; danh sách chọn tài khoản tự ẩn các tài khoản đang mở trên cửa sổ chính.
- Xem hướng dẫn sử dụng chi tiết tại [SKADI_GUIDE.md](SKADI_GUIDE.md).

#### 2. Tối ưu hiển thị chất lượng cao & độ mượt thực chiến
- Giữ hình ảnh sắc nét (`HIGH`) và mượt 60 Hz ổn định hơn trên Apple Silicon, đủ sức chạy các nội dung nặng (kể cả đánh boss Ultra mà không bắt buộc bật LagKiller).
- Cải thiện độ phản hồi khi chuyển qua lại giữa các ứng dụng và giảm khựng hình khi vào phòng hoặc hồi sinh cùng nhiều người chơi.
- Tối ưu tiến trình nền giúp máy Mac 8 GB RAM duy trì mức CPU và bộ nhớ ổn định hơn khi chạy nhiều tài khoản.

#### 3. Cải thiện giao diện và độ ổn định cửa sổ macOS
- Thiết kế lại cửa sổ `Jump` gọn gàng hơn, phản hồi mở các công cụ phụ (`Jump`, `Auto`, menu chức năng) tức thì hơn.
- Khắc phục tình trạng đen nền khung game khi mở hoặc đóng các cửa sổ chức năng.
- Bấm `Manager` trên thanh công cụ sẽ tự đưa cửa sổ Manager lên trên cùng nếu đã mở sẵn.

---

### Hướng dẫn tải và cài đặt

| Bước | Máy Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Máy Intel (`x86_64` — chưa kiểm thử) |
| --- | --- | --- |
| 1. Kiểm tra chip máy | Bấm logo Apple góc trái trên → About This Mac. Dòng Chip ghi `Apple M1/M2/M3/M4`. | Bấm logo Apple góc trái trên → About This Mac. Dòng Processor ghi `Intel Core ...`. |
| 2. Kiểm tra macOS | Từ macOS 13.0 (Ventura) trở lên. Nếu thấp hơn, vào System Settings → General → Software Update để cập nhật. | Từ macOS 13.0 (Ventura) trở lên. |
| 3. Tải đúng file | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.3.0-macos-arm64.dmg` (khuyên dùng) hoặc `MacSkua-2.3.0-macos-arm64.zip`. | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.3.0-macos-x64.dmg`. |
| 4. Cài đặt app | Mở file `.dmg` (hoặc giải nén `.zip`), kéo icon `MacSkua` thả vào thư mục `Applications`. | Mở file `.dmg`, kéo icon `MacSkua` thả vào thư mục `Applications`. |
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
   - Tắt hẳn mọi cửa sổ MacSkua cũ (`Cmd + Q`), xóa bản `MacSkua.app` cũ trong `Applications` trước khi kéo bản `v2.3.0` mới vào.
4. Cần giảm tải thêm khi mở nhiều hiệu ứng trong phòng đông người:
   - Bật `NoFX` hoặc `LagKiller` trên thanh công cụ, hoặc tắt bớt hiệu ứng trong phần `Advanced Options` của game; khi chạy nền xuyên đêm nên bật `Abyssal`.
5. Crash bất thường:
   - Kiểm tra nhật ký lỗi cục bộ tại `~/Library/Application Support/MacSkua/crash_logs/` khi gửi báo lỗi.

---

### Ghi công (Credits)

Dự án này được xây dựng dựa trên công sức mã nguồn mở của cộng đồng:
- [auqw/skua](https://github.com/auqw/skua) — Framework Skua gốc, lõi tự động hóa và hệ sinh thái script cộng đồng.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) — Nền tảng chuyển đổi giao diện sang Avalonia đa nền tảng.
- [NinjaXz](https://github.com/NinjaXz) & các đóng góp viên VibeSkua — Dự án VibeSkua thượng nguồn (multi-tab, OMNISCOPE, Army Scheduler, Manager).
- [Ruffle](https://ruffle.rs/) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) — Trình giả lập Flash thuần Rust/Metal làm nền tảng cho `MacSkuaPlayer`.
- WStratos & Nguyễn Gia Bảo (NGB) — Thực hiện bản port macOS Apple Silicon (MacSkua), xây dựng SKADI Assistant và đồng hành kiểm thử thực chiến toàn hệ thống.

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
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Fully tested and recommended (`MacSkua-2.3.0-macos-arm64.dmg`).
> - Intel (`x86_64`): A separate Intel build (`MacSkua-2.3.0-macos-x64.dmg`) is provided, untested on real hardware because the maintainers do not own an Intel Mac.

Unofficial Fork Disclaimer: This macOS port was created independently from the open-source (MIT) codebase and has not asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

Note: This project runs on *AI-assisted workflows alongside manual engineering and testing* — meaning AI only lends a hand while Wstratos and NGB are still the ones breaking their backs doing the real engineering, debugging, optimization, and testing on 8 GB of RAM (powered by caffeine and the sacred doctrine of *"if it compiles with 0 errors and doesn't turn 8 GB of RAM into a toaster, ship it"*). If you peek into the source and find anything mildly chaotic, it's not a bug — it's artisanal spaghetti.

---

### What's New in v2.3.0

#### 1. <img src="Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI v2.3 — Separate Bot and Assistant Modes
SKADI versioning now tracks MacSkua (`v2.3`), introducing a cleaner layout that splits companion automation into two distinct, mutually exclusive modes:
- Bot (.cs) mode: Runs `.cs` scripts in sync with the main toolbar (`Load All` / `Start All` / `Stop All`) and automatically shares script option selections from the primary launcher tab.
- Assistant mode (New): Dedicated leader-following mode with two styles — Follow (active combat support) and Leech (safe passive follow) — plus an inline `See more` panel for extra options and per-account quick settings.
- Conflict and duplicate-login protection: Modes never fight over control, and accounts already active on the main launcher are automatically excluded from the SKADI picker.
- See [SKADI_GUIDE.md](SKADI_GUIDE.md) for usage instructions.

#### 2. High-Quality Visuals & Smooth Combat Performance
- Improved high-quality (`HIGH`) rendering smoothness and 60 Hz display pacing on Apple Silicon, capable of handling demanding encounters (including Ultra bosses without requiring LagKiller).
- Eliminated focus-switching hitches and improved room-entry / respawn responsiveness with multiple players visible.
- Refined background resource handling to keep CPU and RAM steady on 8 GB Macs.

#### 3. macOS UI Polish & Window Stability
- Redesigned `Jump` window for a cleaner, compact layout with instant opening across tool windows (`Jump`, `Auto`, and menus).
- Fixed black viewport background issues when opening or closing tool windows.
- Clicking `Manager` now brings an already-open Manager window straight to the front.

---

### Download & Installation

| Step | Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Intel (`x86_64` — untested) |
| --- | --- | --- |
| 1. Check your chip | Apple menu → About This Mac → Chip: `Apple M1/M2/M3/M4`. | Apple menu → About This Mac → Processor: `Intel Core ...`. |
| 2. Check macOS | macOS 13.0 (Ventura) or newer. | macOS 13.0 (Ventura) or newer. |
| 3. Download | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.3.0-macos-arm64.dmg` (recommended) or `MacSkua-2.3.0-macos-arm64.zip`. | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.3.0-macos-x64.dmg`. |
| 4. Install | Open the `.dmg` (or unzip `.zip`) and drag `MacSkua` into `Applications`. | Open the `.dmg` and drag `MacSkua` into `Applications`. |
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
   - Quit all running MacSkua windows (`Cmd + Q`), remove the old `MacSkua.app` from `Applications`, then drag the new `v2.3.0` app in.
4. Extra performance headroom in crowded rooms:
   - Use `NoFX` or `LagKiller` on the toolbar, trim animations in AQW's `Advanced Options`, or toggle `Abyssal` for overnight background sessions.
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
