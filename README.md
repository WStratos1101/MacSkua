<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao (NGB)
  scope: MacSkua macOS port (derivative MIT/GPL-3.0) and SKADI Assistant (original IP)
-->

# MacSkua

Skua but for Universal Mac User

> [Tiếng Việt](#tiếng-việt) | [English](#english)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

MacSkua (v2.2.0) là bản port macOS thuần (100% native Apple Silicon `arm64` + Metal, kèm bản dựng Intel `x86_64` chưa kiểm thử) của bộ công cụ client đa tài khoản và tự động hóa AdventureQuest Worlds dựa trên nền tảng Skua và VibeSkua, nay tích hợp thêm SKADI Assistant.

Toàn bộ hệ sinh thái được gộp gọn trong một ứng dụng macOS duy nhất (`MacSkua.app`): client đa tab giao diện phẳng chuẩn macOS, trình phát game thuần Metal (`MacSkuaPlayer`), SKADI Assistant (đồng hành tối đa 7 tài khoản siêu nhẹ không tốn GPU), trình quản lý Manager tích hợp (Accounts, Army Queue, Task Scheduler, Script Repo), công cụ chẩn đoán và plugin. Không cần cài thêm `.NET`, CleanFlash, Wine, Rosetta 2 hay Artix Game Launcher.

> [!NOTE]
> Hỗ trợ Apple Silicon (`arm64`) — Đã có bản Intel (`x86_64`, chưa kiểm thử)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Được kiểm thử đầy đủ và khuyên dùng (`MacSkua-2.2.0-macos-arm64.dmg`).
> - Intel (`x86_64`): Hiện đã đóng gói thêm bản riêng (`MacSkua-2.2.0-macos-x64.dmg`). Tuy nhiên, bản Intel chưa được test thực tế do tác giả không có máy Mac Intel. Vui lòng tự trải nghiệm và phản hồi lỗi nếu gặp sự cố.

Lưu ý về nguồn gốc (Unofficial Fork): Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — nhóm sẽ tôn trọng và xử lý ngay.

Lưu ý hệ Vibe Coding: Dự án này theo trường phái *AI-assisted workflows alongside manual engineering and testing* — nói nôm na cho dễ hiểu là AI chỉ phụ một tay, chứ phần engineering, sửa bug, tối ưu và test sấp mặt trên con Mac 8 GB RAM vẫn là Wstratos và NGB còng lưng ra làm (kèm cà phê và niềm tin *"build ra 0 error mà chưa nướng chín thanh RAM là ship"*). Nếu bạn mở source thấy đoạn nào hơi nghệ thuật trừu tượng, chúc mừng: đó là *mì Ý thủ công* chính hiệu.

---

### Tính năng chính (v2.2.0)

#### 1. <img src="Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI Assistant — "Đồng lòng" như Skadi & Seaborn (Mới ở v2.2.0)
Lấy cảm hứng từ Skadi và tộc Seaborn trong Arknights — nơi cả một quần thể không còn tách rời mà vận hành *đồng lòng* theo cùng một ý chí — SKADI Assistant cho phép bạn chỉ cần mở 1 tab game chính để quan sát, trong khi tối đa 7 tài khoản còn lại đồng hành mượt mà phía sau mà không cần render đồ họa:
- 0% GPU, tối ưu cực mạnh cho Mac 8 GB RAM: Giảm rõ rệt nhiệt độ máy, tiếng quạt và áp lực bộ nhớ khi treo đội hình nhiều tài khoản.
- Đồng bộ trực tiếp với hệ thống Skua: Chạy thẳng các script `.cs` quen thuộc cùng nút Load All / Start All / Stop All trên thanh công cụ chính; tương thích đầy đủ với các đội hình farm và boss Ultra.
- Bảng điều khiển gọn gàng: Mở nhanh từ biểu tượng Skadi trên thanh công cụ (`Cmd+Shift+R`) để theo dõi trạng thái đội hình, HP, map, chế độ Follow và log hợp nhất.

#### 2. Trình phát game thuần Metal (`MacSkuaPlayer`)
- 100% Native Apple Silicon (`arm64` + Metal): Chạy trực tiếp, nhẹ gọn, không cần Rosetta 2, Wine hay PepperFlash.
- Mượt mặc định (Smooth Mode): Cân bằng độ phân giải Retina, hiển thị đầy đủ icon Aura/Skill trong game và bật sẵn NoFX để giảm tải khi đánh boss đông người.
- Gắn cửa sổ chuẩn macOS: Khung game bám đúng vị trí bên trong cửa sổ chính và giữ đúng lớp hiển thị khi thao tác thanh công cụ hay chuyển ứng dụng.

#### 3. Hệ thống Abyssal & Tối ưu 8 GB RAM
- Abyssal Mode: Lấy cảm hứng từ Headless nhưng tối ưu sâu hơn cho macOS — cắt hoàn toàn tải đồ họa GPU khi chạy nền mà vẫn giữ toàn bộ bot và script hoạt động ổn định xuyên đêm.
- Tối ưu tài nguyên thông minh: Tự động cân bằng bộ nhớ, dọn tài nguyên đồ họa không dùng và điều chỉnh hiệu năng theo từng tab đang mở hay đang ẩn, giúp máy Mac 8 GB RAM chạy êm và mát hơn hẳn.
- Mở nhiều tab chống nghẽn: Tự động giãn nhịp khi mở cả đội từ Manager, tránh giật đứng máy.

#### 4. Điều khiển đa tài khoản & Hệ sinh thái Skua
- Một ứng dụng duy nhất (`MacSkua.app`): Mở Manager ngay từ thanh công cụ (`Cmd+Shift+M`) để quản lý tài khoản, nhóm, Army Queue, Task Scheduler và Script Repo.
- Thanh điều khiển Army: Start All, Stop All, Load All, SKADI, Abyssal, LagKiller, NoFX, Hide Players và Same Room (giữ cả đội luôn vào đúng cùng một phòng).
- Tương thích hệ sinh thái Skua: Đồng bộ trực tiếp `auqw/Scripts` và `CoreBots.cs`, đi kèm OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker, Logs, Console, Packet Tools, thông báo Discord và ghi crash log tự động vào `~/Library/Application Support/MacSkua/crash_logs/`.

---

### Hướng dẫn chi tiết

| Bước | Máy Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Máy Intel (`x86_64` — chưa kiểm thử) |
| --- | --- | --- |
| 1. Kiểm tra chip máy | Bấm logo Apple góc trái trên → About This Mac. Dòng Chip ghi `Apple M1/M2/M3/M4`. | Bấm logo Apple góc trái trên → About This Mac. Dòng Processor ghi `Intel Core ...`. |
| 2. Kiểm tra macOS | Dòng macOS phải từ 13.0 (Ventura) trở lên. Nếu thấp hơn, vào System Settings → General → Software Update để cập nhật. | Dòng macOS phải từ 13.0 (Ventura) trở lên. Nếu thấp hơn, cập nhật macOS trước khi cài. |
| 3. Tải đúng file | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.2.0-macos-arm64.dmg` (khuyên dùng) hoặc `MacSkua-2.2.0-macos-arm64.zip`. | Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.2.0-macos-x64.dmg`. |
| 4. Cài đặt app | Mở file `.dmg` (hoặc giải nén `.zip`), kéo icon `MacSkua` thả vào thư mục `Applications`. | Mở file `.dmg`, kéo icon `MacSkua` thả vào thư mục `Applications`. |
| 5. Bỏ chặn lần đầu | Mở ứng dụng Terminal (bấm `Cmd + Space`, gõ `Terminal` rồi Enter), dán lệnh này và bấm Enter (không hiện chữ gì là đã thành công):<br>`xattr -cr /Applications/MacSkua.app` | Mở ứng dụng Terminal (bấm `Cmd + Space`, gõ `Terminal` rồi Enter), dán lệnh này và bấm Enter (không hiện chữ gì là đã thành công):<br>`xattr -cr /Applications/MacSkua.app` |
| 6. Mở ứng dụng | Mở MacSkua từ Launchpad / Spotlight, hoặc gõ `open /Applications/MacSkua.app` trong Terminal. | Mở MacSkua từ Launchpad / Spotlight, hoặc gõ `open /Applications/MacSkua.app` trong Terminal. |
| 7. Nếu vẫn bị chặn | Vào System Settings → Privacy & Security → kéo xuống cuối bấm Open Anyway. Nếu vẫn báo lỗi hỏng file, chạy:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` | Vào System Settings → Privacy & Security → kéo xuống cuối bấm Open Anyway. Nếu vẫn báo lỗi hỏng file, chạy:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` |

> Dữ liệu người dùng (tài khoản, cấu hình, script, crash logs) được lưu trữ hoàn toàn nội bộ trên máy tại `~/Library/Application Support/MacSkua`, không tải lên máy chủ chung và không thu thập dữ liệu người dùng.

#### Khắc phục lỗi bị chặn bởi Gatekeeper trên macOS Sequoia (15+)
Vì MacSkua là dự án cộng đồng miễn phí chưa đóng phí Apple Developer, macOS Sequoia sẽ hiện cảnh báo `"MacSkua" chưa được mở` kèm 2 nút `Chuyển vào Thùng rác` / `Xong` (Apple đã bỏ cách chuột phải -> Mở). Đây là cơ chế Gatekeeper bình thường, không phải lỗi hỏng file.

Cách mở:
1. Ở bảng cảnh báo, bấm `Xong` (không bấm `Chuyển vào Thùng rác`).
2. Mở `Cài đặt hệ thống` (`System Settings`) -> `Quyền riêng tư & Bảo mật` (`Privacy & Security`).
3. Kéo xuống mục `Bảo mật` (`Security`), tìm dòng báo `"MacSkua" đã bị chặn...` và bấm `Vẫn mở` (`Open Anyway`), sau đó xác nhận bằng mật khẩu máy Mac / Touch ID.
4. Nếu không thấy nút `Vẫn mở`, mở `Terminal` và chạy:

```bash
sudo xattr -rd com.apple.quarantine /Applications/MacSkua.app
open /Applications/MacSkua.app
```

---

### Build từ mã nguồn

#### Yêu cầu
- Máy Mac Apple Silicon (`arm64`) chạy macOS 13 trở lên.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- File nhị phân `MacSkuaPlayer/MacSkuaPlayer` (`arm64` native).

#### Đóng gói `MacSkua.app`, `.zip` và `.dmg`
Chạy từ thư mục gốc của kho mã nguồn:

```bash
./build-macos.sh          # Build MacSkua.app self-contained
./build-macos.sh --dmg    # Build MacSkua.app + .dmg
./build-macos.sh --all    # Build MacSkua.app + .zip + .dmg
```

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

- **SKADI Assistant:** Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo (`© 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.`).
- Phần còn lại của MacSkua là dự án phái sinh phát hành theo Giấy phép MIT của dự án thượng nguồn (`auqw/skua` và `VibeSkua`). Thành phần `MacSkuaPlayer` tuân theo giấy phép của Ruffle (MIT/Apache-2.0) và `skua-mugetsu` (GPL-3.0). WStratos và Nguyễn Gia Bảo không nhận bản quyền lên mã nguồn nền của các dự án thượng nguồn. Toàn bộ tài nguyên, dữ liệu và sở hữu trí tuệ của trò chơi (cũng như hình tượng Skadi / Seaborn từ Arknights chỉ được nhắc đến như nguồn cảm hứng đặt tên) thuộc về chủ sở hữu hợp pháp tương ứng.

Chỉ dùng cho mục đích học tập và cá nhân. Việc sử dụng phần mềm này có thể vi phạm Điều khoản Dịch vụ của trò chơi. Bạn tự chịu trách nhiệm với mọi rủi ro liên quan đến tài khoản. Phần mềm được cung cấp nguyên trạng (*"as is"*), không có bất kỳ bảo đảm nào.

---
---

<a id="english"></a>
## English

MacSkua (v2.2.0) is a 100% native macOS Apple Silicon (`arm64` + Metal) multi-account AdventureQuest Worlds client and automation toolkit (with an untested Intel `x86_64` build) built on the Skua and VibeSkua foundations, now featuring SKADI Assistant.

Everything ships inside a single self-contained macOS application (`MacSkua.app`): a flat macOS-native tabbed desktop client, a native Metal Flash runtime (`MacSkuaPlayer`), SKADI Assistant (up to 7 ultra-lightweight 0% GPU companion accounts), an integrated Manager (Accounts, Army Queue, Task Scheduler, Script Repo), diagnostics, and plugins. Zero external dependencies — no `.NET`, CleanFlash, Wine, Rosetta 2, or Artix Game Launcher required.

> [!NOTE]
> Apple Silicon (`arm64`) Primary — Intel (`x86_64`) Build Available (untested)
>
> - Apple Silicon (M1 / M2 / M3 / M4 — `arm64`): Fully tested and recommended (`MacSkua-2.2.0-macos-arm64.dmg`).
> - Intel (`x86_64`): A separate Intel build (`MacSkua-2.2.0-macos-x64.dmg`) is provided. However, it is untested on real hardware because the maintainers do not own an Intel Mac. Please report any issues if you test it.

Unofficial Fork Disclaimer: This macOS port was created independently from the open-source (MIT) codebase and has not asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

Note: This project runs on *AI-assisted workflows alongside manual engineering and testing* — meaning AI only lends a hand while Wstratos and NGB are still the ones breaking their backs doing the real engineering, debugging, optimization, and testing on 8 GB of RAM (powered by caffeine and the sacred doctrine of *"if it compiles with 0 errors and doesn't turn 8 GB of RAM into a toaster, ship it"*). If you peek into the source and find anything mildly chaotic, it's not a bug — it's artisanal spaghetti.

---

### Features (v2.2.0)

#### 1. <img src="Skua.App.Avalonia/Assets/skadi-icon.png" width="22" height="22" alt="SKADI" align="absmiddle" /> SKADI Assistant — One Will, Like Skadi & the Seaborn (New in v2.2.0)
Inspired by Skadi and the Seaborn from Arknights — where every individual moves in complete unison under one shared will — SKADI Assistant lets you keep a single visible game tab while up to 7 companion accounts run seamlessly in the background without rendering graphics:
- 0% GPU, Built for 8 GB Macs: Noticeably cuts heat, fan noise, and RAM pressure during multi-account sessions.
- Native Skua Integration: Runs your existing `.cs` scripts directly alongside Load All / Start All / Stop All on the main toolbar, ready for both standard farming and Ultra boss parties.
- Streamlined Companion Panel: Launch from the Skadi icon on the toolbar (`Cmd+Shift+R`) for live squad status, HP, map tracking, Follow mode, and unified squad logs.

#### 2. Native Metal Player (`MacSkuaPlayer`)
- 100% Native Apple Silicon (`arm64` + Metal): Runs natively without Rosetta 2, Wine, Flash plugins, or Artix Game Launcher.
- Smooth Defaults: Balanced Retina scaling, crisp in-game Aura/Skill icons on Metal, and NoFX enabled by default for crowded fights.
- Native macOS Window Docking: Keeps the game viewport cleanly aligned inside the host window with proper z-order across toolbars and app switching.

#### 3. Abyssal System & 8 GB RAM Tuning
- Abyssal Mode: Inspired by Headless and tailored for macOS — cuts GPU rendering load to near zero while keeping bots and scripts running smoothly overnight.
- Smart Resource Management: Automatically reclaims memory, clears unused graphics caches, and adapts performance between active and background tabs to keep 8 GB Macs cool and quiet.
- Staggered Multi-Tab Launches: Automatically paces batch account launches from Manager to prevent system freezes.

#### 4. Unified Multi-Account & Skua Ecosystem
- Single macOS App (`MacSkua.app`): Launch the integrated Manager directly from the toolbar or `Cmd+Shift+M` (Accounts, Groups, Army Queue, Task Scheduler, Script Repo).
- Army Toolbar: Start All, Stop All, Load All, SKADI, Abyssal, LagKiller, NoFX, Hide Players, and Same Room (keeps your entire squad locked to the same room).
- Full Skua Compatibility: Syncs directly with `auqw/Scripts` and `CoreBots.cs`, bundled with OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker, Logs, Console, Packet Tools, Discord notifications, and automatic crash logging to `~/Library/Application Support/MacSkua/crash_logs/`.

---

### Installation Guide

| Step | Apple Silicon (M1 / M2 / M3 / M4 — `arm64`) | Intel (`x86_64` — untested) |
| --- | --- | --- |
| 1. Check your chip | Click the Apple menu → About This Mac. Look for Chip: `Apple M1/M2/M3/M4`. | Click the Apple menu → About This Mac. Look for Processor: `Intel Core ...`. |
| 2. Check macOS version | Must be macOS 13.0 (Ventura) or newer. If older, update via System Settings → General → Software Update. | Must be macOS 13.0 (Ventura) or newer. If older, update macOS before installing. |
| 3. Download the right file | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.2.0-macos-arm64.dmg` (recommended) or `MacSkua-2.2.0-macos-arm64.zip`. | Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.2.0-macos-x64.dmg`. |
| 4. Install the app | Open the `.dmg` (or unzip `.zip`) and drag `MacSkua` into `Applications`. | Open the `.dmg` and drag `MacSkua` into `Applications`. |
| 5. Allow first launch | Open Terminal (`Cmd + Space`, type `Terminal`, press Enter), paste this command and press Enter (no output means success):<br>`xattr -cr /Applications/MacSkua.app` | Open Terminal (`Cmd + Space`, type `Terminal`, press Enter), paste this command and press Enter (no output means success):<br>`xattr -cr /Applications/MacSkua.app` |
| 6. Open the app | Launch MacSkua from Launchpad / Spotlight, or run `open /Applications/MacSkua.app` in Terminal. | Launch MacSkua from Launchpad / Spotlight, or run `open /Applications/MacSkua.app` in Terminal. |
| 7. If still blocked | Open System Settings → Privacy & Security → scroll down and click Open Anyway. If it says "damaged", run:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` | Open System Settings → Privacy & Security → scroll down and click Open Anyway. If it says "damaged", run:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` |

> User data (accounts, settings, scripts, crash logs) is stored strictly locally on your Mac at `~/Library/Application Support/MacSkua` — nothing is uploaded to any shared server and no user data is collected.

#### Troubleshooting: Blocked by Gatekeeper on macOS Sequoia (15+)
Because MacSkua is a free community port without a paid Apple Developer notarization certificate, macOS Sequoia displays `"MacSkua" Not Opened` with only `Move to Trash` / `Done` (Apple removed the right-click -> Open bypass). This is standard Gatekeeper behavior, not a damaged app.

How to open:
1. Click `Done` on the warning dialog (do not click `Move to Trash`).
2. Open `System Settings` -> `Privacy & Security`.
3. Scroll down to `Security`, find the message that `"MacSkua" was blocked`, and click `Open Anyway`, then confirm with your Mac password or Touch ID.
4. If `Open Anyway` does not appear, open `Terminal` and run:

```bash
sudo xattr -rd com.apple.quarantine /Applications/MacSkua.app
open /Applications/MacSkua.app
```

---

### Building from source

#### Requirements
- Apple Silicon Mac (`arm64`) running macOS 13+.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Native `arm64` `MacSkuaPlayer/MacSkuaPlayer` binary.

#### Automated macOS packaging
Run from the repository root:

```bash
./build-macos.sh          # Build self-contained MacSkua.app
./build-macos.sh --dmg    # Build MacSkua.app + .dmg
./build-macos.sh --all    # Build MacSkua.app + .zip + .dmg
```

---

### Credits

MacSkua builds upon the open-source work of:
- [auqw/skua](https://github.com/auqw/skua) for the original Skua framework, core botting API, and community script ecosystem.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) for the cross-platform Avalonia UI port foundation.
- [NinjaXz](https://github.com/NinjaXz) and the VibeSkua contributors for the upstream VibeSkua project (multi-tab workspace, OMNISCOPE, Army Scheduler, Manager).
- [Ruffle](https://ruffle.rs/) and [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) for the native Rust/Metal Flash runtime powering `MacSkuaPlayer`.
- WStratos & Nguyen Gia Bao (NGB) for the native macOS Apple Silicon port (MacSkua), SKADI Assistant, and full live testing.

---

### Copyright, License and Disclaimer

- **SKADI Assistant:** © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
- The rest of MacSkua is a derivative project provided under the upstream MIT License (`auqw/skua` and `VibeSkua`). `MacSkuaPlayer` follows the licenses of Ruffle (MIT/Apache-2.0) and `skua-mugetsu` (GPL-3.0). WStratos and Nguyen Gia Bao do not claim copyright over the upstream codebase. Original game assets, data, and intellectual property (as well as Skadi / Seaborn from Arknights, referenced solely as naming inspiration) remain the property of their respective owners.

Educational and personal use only. Use of this software may violate the associated game's Terms of Service. You are responsible for understanding and accepting the risks of using it, including possible account actions. The project is provided "as is", without warranty.
