# MacSkua

> **[Tiếng Việt](#tiếng-việt)** | **[English](#english)**

---

<a id="tiếng-việt"></a>
## Tiếng Việt

**MacSkua** là bản port macOS thuần (**native Apple Silicon / `arm64` + Metal**) của bộ công cụ client đa tài khoản và tự động hóa AdventureQuest Worlds dựa trên nền tảng **Skua** và **VibeSkua**.

MacSkua gộp toàn bộ **client đa tab (Avalonia 12 / .NET 10)**, **trình phát game thuần Metal (`MacSkuaPlayer` xây trên Ruffle)**, **Manager tích hợp** (Quản lý tài khoản, Army Queue, Task Scheduler, Script Repo), công cụ script, chẩn đoán và plugin vào **một ứng dụng duy nhất (`MacSkua.app`)**.

> [!IMPORTANT]
> **CHỈ HỖ TRỢ APPLE SILICON (M1 / M2 / M3 / M4 — `arm64`)**
>
> **MacSkua KHÔNG chạy trên máy Mac chip Intel (`x86_64`).** Tác giả **không có ý định và không có kế hoạch** hỗ trợ Mac Intel (cũng không có máy Intel để build và kiểm thử). Vui lòng không mở issue yêu cầu bản Intel.

**Lưu ý về nguồn gốc (Unofficial Fork):** Bản port macOS này được thực hiện tự phát dựa trên mã nguồn mở (MIT) và **chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua**. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — mình sẽ tôn trọng và xử lý ngay.

**Lưu ý hệ Vibe Coding:** Dự án này được **Vibe Coded** đúng nghĩa — xây bằng AI hỗ trợ, quán tính thuần túy, cà phê, và triết lý kỹ thuật bất hủ *"build ra 0 error trên Apple Silicon mà chưa nướng chín thanh 8 GB RAM là ship"*. Nếu bạn lỡ đọc source và thấy vài đoạn code hơi... nghệ thuật trừu tượng, xin chúc mừng: đó không phải bug, đó là *mì Ý thủ công* được giữ thăng bằng bằng niềm tin và vibes. 😎

---

### Điểm nổi bật

#### 1. Trình phát game thuần Metal (`MacSkuaPlayer`)
- **100% Native Apple Silicon (`arm64` + Metal):** Chạy trực tiếp bằng `MacSkuaPlayer` (xây dựng từ Ruffle / `skua-mugetsu`), **không cần Rosetta 2**, **không cần Wine**, **không cần Flash plugin** hay Artix Game Launcher.
- **Tối ưu cho máy Mac 8 GB RAM:**
  - Phân luồng Apple Silicon QoS: tab đang hiển thị ưu tiên nhân hiệu năng (**P-cores**), tab chạy nền / Headless tự hạ xuống nhân tiết kiệm điện (**E-cores**).
  - Tự động giảm FPS/chất lượng đồ họa cho các tab ẩn (6 FPS) và chế độ Headless (1 FPS), đồng thời giải phóng bộ nhớ đồ họa (`cacheAsBitmap`) không còn dùng sau 30 giây.
  - Gắn cửa sổ game trực tiếp vào cửa sổ chính qua Cocoa (`NSWindow`), giữ đúng thứ tự lớp hiển thị (không đè lên các ứng dụng khác).

#### 2. Không gian làm việc đa tài khoản (Unified App)
- **Một ứng dụng duy nhất (`MacSkua.app`):** Không tách rời nhiều app; bấm nút **Manager** (hoặc `Cmd+Shift+M`) ngay trên thanh công cụ để mở Quản lý tài khoản, Army Queue, Task Scheduler và Script Repo.
- **Điều khiển Army đồng bộ:** Start/Stop/Load script hàng loạt, bật tắt Headless, Lag Killer, Disable FX, Hide Players cho toàn đội chỉ với một lần bấm.
- **Army Queue & Task Scheduler:** Hoạt động đồng bộ trên macOS, tự theo dõi tiến trình và tài khoản đang đăng nhập của từng tab.

#### 3. Tương thích hệ sinh thái Script cộng đồng Skua
- Tương thích trực tiếp kho script cộng đồng **`auqw/Scripts`** và `CoreBots.cs` — tự động xử lý các kiểm tra nền tảng Windows lúc biên dịch script trên macOS để không cần sửa tay script cộng đồng.
- **Script Watchdog & Scheduler:** Hỗ trợ hàng đợi script, lưu playlist, cấu hình riêng cho từng script, tạm dừng/tiếp tục, phím tắt tùy chỉnh, chụp màn hình gửi Discord webhook (`screencapture`) và âm báo (`afplay`).

#### 4. OMNISCOPE, Plugins & Chẩn đoán
- **OMNISCOPE:** Theo dõi trực tiếp thông tin nhân vật, bản đồ, phòng, quái, kỹ năng, quest, túi đồ và sự kiện game theo thời gian thực.
- **Plugins tích hợp:** ButlerV5, Cosmetics, Daily Tracker và bộ công cụ chẩn đoán (Logs, Console, Packet Sniffer/Spammer).
- **Điều khiển từ xa (HTTP Remote Control):** Hỗ trợ cổng mặc định `8088` cho ứng dụng điều khiển tương thích trong mạng nội bộ.

---

### Cài đặt (macOS Apple Silicon)

Tải gói phát hành dựng sẵn tại trang **Releases**:

1. Tải file **`MacSkua-macos-arm64.zip`** và giải nén.
2. Kéo **`MacSkua.app`** vào thư mục **`/Applications`**.
3. Lần đầu mở, nếu macOS Gatekeeper báo *"cannot be opened because the developer cannot be verified"*, mở Terminal và chạy 1 lệnh:
   ```bash
   xattr -cr /Applications/MacSkua.app
   ```
4. Mở **MacSkua** từ Launchpad hoặc Spotlight. Không cần cài thêm `.NET 10`, Node.js, Rosetta 2 hay Flash Player.

> Dữ liệu người dùng (tài khoản, cấu hình, script) được lưu tại `~/Library/Application Support/MacSkua`.

---

### Build từ mã nguồn

#### Yêu cầu
- Máy Mac **Apple Silicon (`arm64`)** chạy macOS 13 trở lên.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- File nhị phân `MacSkuaPlayer/MacSkuaPlayer` (`arm64` native).

#### Đóng gói nhanh `MacSkua.app`
Chạy từ thư mục gốc của kho mã nguồn:

```bash
./build-macos.sh
```

Để tự động đóng gói kèm file nén `.zip` cho GitHub Releases:

```bash
./build-macos.sh --zip
```

#### Build thủ công bằng .NET CLI

```bash
dotnet build Skua.App.Avalonia/Skua.App.Avalonia.csproj -c Release -m:1
dotnet build Skua.Manager.Avalonia/Skua.Manager.Avalonia.csproj -c Release -m:1
```

---

### Cấu trúc dự án

| Thư mục | Vai trò |
| --- | --- |
| `Skua.App.Avalonia/` | Client desktop chính (Avalonia 12 + cầu nối macOS Metal host). |
| `Skua.Manager.Avalonia/` | Trình quản lý tài khoản, Army Queue, Task Scheduler và Script Repo. |
| `Skua.Core/`, `Skua.Core.Interfaces/`, `Skua.Core.Models/`, `Skua.Core.Utils/` | Dịch vụ lõi, API bot, mô hình dữ liệu và tiện ích dùng chung. |
| `Skua.Shared.Avalonia/` | Thành phần giao diện Avalonia dùng chung. |
| `Skua.Plugin.*` | Các plugin mở rộng (OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker). |
| `Skua.AS3/` | Mã nguồn ActionScript 3 của cầu nối game (`skua.swf`). |
| `build-macos.sh` | Script tự động publish self-contained `osx-arm64` và đóng gói `MacSkua.app`. |

---

### Ghi công (Credits)

Dự án này được xây dựng dựa trên công sức mã nguồn mở của cộng đồng:
- **[auqw/skua](https://github.com/auqw/skua)** — Framework Skua gốc, lõi tự động hóa và hệ sinh thái script cộng đồng.
- **[ArrowDev123/Skua](https://github.com/ArrowDev123/Skua)** — Nền tảng chuyển đổi giao diện sang Avalonia đa nền tảng.
- **[NinjaXz](https://github.com/NinjaXz) & các đóng góp viên VibeSkua** — Dự án VibeSkua thượng nguồn (multi-tab, OMNISCOPE, Army Scheduler, Manager).
- **[Ruffle](https://ruffle.rs/) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu)** — Trình giả lập Flash thuần Rust/Metal làm nền tảng cho `MacSkuaPlayer`.
- **Wstratos & Nguyễn Gia Bảo** — Ghi công thực hiện bản port macOS Apple Silicon (**MacSkua**).

---

### Giấy phép & Miễn trừ trách nhiệm

**MacSkua** là dự án phái sinh phát hành theo **Giấy phép MIT** của dự án thượng nguồn (`auqw/skua` và `VibeSkua`). Thành phần `MacSkuaPlayer` tuân theo giấy phép của Ruffle (MIT/Apache-2.0) và `skua-mugetsu` (GPL-3.0). Wstratos và Nguyễn Gia Bảo chỉ ghi công đóng góp bản port macOS, không đánh bản quyền sở hữu lên mã nguồn nền của các dự án gốc. Toàn bộ tài nguyên, dữ liệu và sở hữu trí tuệ của trò chơi thuộc về chủ sở hữu hợp pháp của chúng.

**Chỉ dùng cho mục đích học tập và cá nhân.** Việc sử dụng phần mềm này có thể vi phạm Điều khoản Dịch vụ của trò chơi. Bạn tự chịu trách nhiệm với mọi rủi ro liên quan đến tài khoản. Phần mềm được cung cấp nguyên trạng (*"as is"*), không có bất kỳ bảo đảm nào.

---
---

<a id="english"></a>
## English

**MacSkua** is a native **macOS Apple Silicon (`arm64` + Metal)** multi-account AdventureQuest Worlds client and automation toolkit built on the **Skua** and **VibeSkua** foundations.

MacSkua combines a **unified tabbed Avalonia 12 / .NET 10 desktop client**, a **native Metal Flash runtime (`MacSkuaPlayer`, built on Ruffle)**, an **integrated Manager** (Accounts, Army Queue, Task Scheduler, Script Repo), scripting tools, diagnostics, and plugins into a **single macOS application bundle (`MacSkua.app`)**.

> [!IMPORTANT]
> **APPLE SILICON ONLY (M1 / M2 / M3 / M4 — `arm64`)**
>
> **MacSkua does NOT run on Intel Macs (`x86_64`).** There is **no plan or intention** to support Intel Macs, and the maintainers do not own Intel hardware to build or test on. Please do not open issues requesting Intel (`x86_64`) support.

**Unofficial Fork Disclaimer:** This macOS port was created independently from the open-source (MIT) codebase and **has NOT asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua**. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

**Note:** This project is proudly **Vibe Coded** — built through AI-assisted development, pure momentum, caffeine, and the sacred engineering doctrine of *"if it compiles with 0 errors on Apple Silicon and doesn't turn 8 GB of RAM into a toaster, ship it."* If you peek into the source and find anything mildly chaotic, it's not a bug — it's artisanal spaghetti held together by vibes and prayers. 😎

---

### Highlights

#### 1. Native Metal Player (`MacSkuaPlayer`)
- **100% Native Apple Silicon (`arm64` + Metal):** Powered by `MacSkuaPlayer` (built on Ruffle / `skua-mugetsu`) — **no Rosetta 2**, **no Wine**, **no Flash plugin**, and no Artix Game Launcher required.
- **Optimized for 8 GB Unified Memory Macs:**
  - Apple Silicon QoS scheduling: the active visible tab stays on **P-cores**, while hidden and headless tabs step down to **E-cores**.
  - Automatic frame-rate and quality throttling for background tabs (6 FPS) and Headless mode (1 FPS), plus automatic eviction of unseen `cacheAsBitmap` surfaces after 30 seconds.
  - Native Cocoa (`NSWindow`) window docking with proper z-order relative to the host window (never forces `AlwaysOnTop` over other apps).

#### 2. Unified Multi-Client Workspace
- **Single macOS App (`MacSkua.app`):** Open the integrated **Manager** directly from the top toolbar or with `Cmd+Shift+M` (Accounts, Army Queue, Task Scheduler, Script Repo).
- **Army Controls:** Start, stop, and batch-load scripts across all open tabs, and toggle Headless, Lag Killer, Disable FX, or Hide Players for the entire army.
- **Army Queue & Task Scheduler:** Coordinated multi-account execution and active session tracking tailored for macOS tabs.

#### 3. Skua Community Script Compatibility
- Directly compatible with the **`auqw/Scripts`** community repository and `CoreBots.cs`, with an automatic macOS compile-time compatibility layer for Windows OS checks.
- **Automation & Tooling:** Script Watchdog, Script Scheduler with saved playlists, pause/resume, custom hotkeys, native macOS screenshots for Discord webhooks (`screencapture`), and native alert tones (`afplay`).

#### 4. OMNISCOPE, Plugins & Diagnostics
- **OMNISCOPE:** Real-time game intelligence and inspection (player, map, room, monsters, skills, quests, inventory, events, and SWF inspection).
- **Included Plugins:** ButlerV5, Cosmetics, Daily Tracker, plus built-in Logs, Console, and Packet diagnostics.
- **HTTP Remote Control:** Optional embedded remote-control service on port `8088` for trusted local networks.

---

### Installation (macOS Apple Silicon)

Download the pre-built release from the **Releases** page:

1. Download and extract **`MacSkua-macos-arm64.zip`**.
2. Drag **`MacSkua.app`** into **`/Applications`**.
3. On first launch, if macOS Gatekeeper reports *"cannot be opened because the developer cannot be verified"*, run once in Terminal:
   ```bash
   xattr -cr /Applications/MacSkua.app
   ```
4. Launch **MacSkua** from Launchpad or Spotlight. No `.NET 10`, Node.js, Rosetta 2, or Flash plugin installation is needed.

> User data (accounts, settings, scripts) is stored in `~/Library/Application Support/MacSkua`.

---

### Building from source

#### Requirements
- **Apple Silicon Mac (`arm64`)** running macOS 13+.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Native `arm64` `MacSkuaPlayer/MacSkuaPlayer` binary.

#### Automated macOS app bundle build
Run from the repository root:

```bash
./build-macos.sh
```

To also package a distributable `.zip` for GitHub Releases:

```bash
./build-macos.sh --zip
```

#### Manual .NET build

```bash
dotnet build Skua.App.Avalonia/Skua.App.Avalonia.csproj -c Release -m:1
dotnet build Skua.Manager.Avalonia/Skua.Manager.Avalonia.csproj -c Release -m:1
```

---

### Project layout

| Directory | Purpose |
| --- | --- |
| `Skua.App.Avalonia/` | Main desktop client (Avalonia 12 + native macOS Metal host bridge). |
| `Skua.Manager.Avalonia/` | Integrated Account, Army Queue, Task Scheduler, and Script Repo Manager. |
| `Skua.Core/`, `Skua.Core.Interfaces/`, `Skua.Core.Models/`, `Skua.Core.Utils/` | Core services, botting APIs, models, and shared utilities. |
| `Skua.Shared.Avalonia/` | Shared Avalonia UI components and assets. |
| `Skua.Plugin.*` | Optional client plugins (OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker). |
| `Skua.AS3/` | ActionScript 3 game-client bridge sources (`skua.swf`). |
| `build-macos.sh` | Self-contained `osx-arm64` publish and `MacSkua.app` packaging script. |

---

### Credits

MacSkua builds upon the open-source work of:
- **[auqw/skua](https://github.com/auqw/skua)** for the original Skua framework, core botting API, and community script ecosystem.
- **[ArrowDev123/Skua](https://github.com/ArrowDev123/Skua)** for the cross-platform Avalonia UI port foundation.
- **[NinjaXz](https://github.com/NinjaXz) and the VibeSkua contributors** for the upstream VibeSkua project (multi-tab workspace, OMNISCOPE, Army Scheduler, Manager).
- **[Ruffle](https://ruffle.rs/) and [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu)** for the native Rust/Metal Flash runtime powering `MacSkuaPlayer`.
- **Wstratos & Nguyen Gia Bao** for the native macOS Apple Silicon port (**MacSkua**).

---

### License and disclaimer

**MacSkua** is a derivative project provided under the upstream **MIT License** (`auqw/skua` and `VibeSkua`). `MacSkuaPlayer` follows the licenses of Ruffle (MIT/Apache-2.0) and `skua-mugetsu` (GPL-3.0). Wstratos and Nguyen Gia Bao are credited solely as macOS port contributors and do not claim copyright over the upstream codebase. Original game assets, data, and intellectual property remain the property of their respective owners.

**Educational and personal use only.** Use of this software may violate the associated game's Terms of Service. You are responsible for understanding and accepting the risks of using it, including possible account actions. The project is provided "as is", without warranty.
