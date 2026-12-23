# MacSkua

**Skua but for Universal Mac User**

> **[Tiếng Việt](#tiếng-việt)** | **[English](#english)**

---

<a id="tiếng-việt"></a>
## Tiếng Việt

**MacSkua (v2.1.0)** là bản port macOS thuần (**100% native Apple Silicon `arm64` + Metal**, kèm bản dựng Intel `x86_64` chưa kiểm thử) của bộ công cụ client đa tài khoản và tự động hóa AdventureQuest Worlds dựa trên nền tảng **Skua** và **VibeSkua**.

Toàn bộ hệ sinh thái được gộp gọn trong **một ứng dụng macOS duy nhất (`MacSkua.app`)**: client đa tab giao diện phẳng chuẩn macOS (Avalonia 12 / .NET 10 self-contained), trình phát game thuần Metal (`MacSkuaPlayer` xây trên Ruffle), trình quản lý **Manager** tích hợp (Accounts, Army Queue, Task Scheduler, Script Repo), công cụ chẩn đoán và plugin. **Không cần cài thêm `.NET`, CleanFlash, Wine, Rosetta 2 hay Artix Game Launcher.**

> [!NOTE]
> **Hỗ trợ Apple Silicon (`arm64`) — Đã có bản Intel (`x86_64`, CHƯA KIỂM THỬ)**
>
> - **Apple Silicon (M1 / M2 / M3 / M4 — `arm64`):** Được kiểm thử đầy đủ và khuyên dùng (`MacSkua-2.1.0-macos-arm64.dmg`).
> - **Intel (`x86_64`):** Hiện đã đóng gói thêm bản riêng (`MacSkua-2.1.0-macos-x64.dmg`). Tuy nhiên, bản Intel **CHƯA ĐƯỢC TEST thực tế** do tác giả không có máy Mac Intel. Vui lòng tự trải nghiệm và phản hồi lỗi nếu gặp sự cố.

**Lưu ý về nguồn gốc (Unofficial Fork):** Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và **chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua**. Nếu tác giả gốc của Skua hoặc VibeSkua có bất kỳ yêu cầu chỉnh sửa hoặc muốn gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp — mình sẽ tôn trọng và xử lý ngay.

**Lưu ý hệ Vibe Coding:** Dự án này theo trường phái *AI-assisted workflows alongside manual engineering and testing* — nói nôm na cho dễ hiểu là **AI chỉ phụ một tay, chứ phần engineering, sửa bug, tối ưu và test sấp mặt trên con Mac 8 GB RAM vẫn là Wstratos còng lưng ra làm** (kèm cà phê và niềm tin *"build ra 0 error mà chưa nướng chín thanh RAM là ship"*). Nếu bạn mở source thấy đoạn nào hơi nghệ thuật trừu tượng, chúc mừng: đó là *mì Ý thủ công* chính hiệu. 😎

---

### Tính năng chính (v2.1.0)

#### 1. Trình phát game thuần Metal (`MacSkuaPlayer`)
- **100% Native Apple Silicon (`arm64` + Metal):** Chạy trực tiếp bằng `MacSkuaPlayer` (Ruffle + Metal), nhẹ gọn, không cần Rosetta 2, Wine hay PepperFlash.
- **Mượt mặc định (Smooth Mode):** Cân bằng độ phân giải Retina (`balanced`), tắt `sharp-snapshots` để hiển thị đầy đủ icon Aura/Skill trong game, bật sẵn **NoFX** để giảm tải GPU/CPU khi đánh boss đông người.
- **Gắn cửa sổ chuẩn Cocoa (`NSWindow`):** Khung game bám đúng vị trí bên trong cửa sổ chính và giữ đúng lớp hiển thị khi thao tác thanh công cụ hay chuyển ứng dụng.

#### 2. Hệ thống **Abyssal** (thay thế hoàn toàn Headless) & Tối ưu 8 GB RAM
- **Abyssal Mode — True Zero-Render (`#1`):** Bỏ qua hẳn bước vẽ đồ họa `wgpu`/Metal và `present` bên trong `MacSkuaPlayer` khi bật **Abyssal** (hoặc khi tab ẩn), đẩy tải GPU về **~0%** trong khi AS3 VM, socket và toàn bộ script Skua vẫn chạy mượt không gián đoạn.
- **Siết bộ nhớ `.NET` chủ động (`#2`):** Bật `System.GC.ConserveMemory=9` cho cả host lẫn các tab con và chủ động gọi `GC.Collect` khi vào **Abyssal**, ép runtime trả RAM thừa về macOS sớm hơn khi treo nhiều acc xuyên đêm.
- **Dọn cache đồ họa chủ động:** Tự động xả `cacheAsBitmap` không dùng sau **30 giây** khi hiển thị; khi ở chế độ **Abyssal** hoặc tab ẩn, rút xuống **10 giây** và xả thêm `tessellation_cache` + `layer_cache` mỗi **60 giây**.
- **Mở nhiều tab chống nghẽn:** Tự động giãn cách **1.8 giây** giữa mỗi tab khi mở cả đội từ Manager, tránh bật đồng loạt 4 tab gây đứng máy.
- **FPS & Apple Silicon QoS thích ứng:**
  - Tab đang hiển thị: **30 FPS** (nhân hiệu năng **P-cores**).
  - Tab ẩn đang chạy script: giữ **24 FPS** (P-cores, chất lượng `LOW`) để không hụt nhịp taunt/heal/WalkTo ở các boss Ultra.
  - Tab ẩn đang idle / login: tự hạ xuống **10 FPS** (nhân tiết kiệm điện **E-cores**).
  - Chế độ **Abyssal**: **0% GPU render**, 1 FPS tick nền trên **E-cores**.

#### 3. Điều khiển đa tài khoản & Army đồng bộ
- **Một ứng dụng duy nhất (`MacSkua.app`):** Mở **Manager** ngay từ thanh công cụ (hoặc `Cmd+Shift+M`) để quản lý tài khoản, nhóm, Army Queue, Task Scheduler và Script Repo.
- **Thanh điều khiển Army:** Start All, Stop All, Load All, **Abyssal**, LagKiller, NoFX, Hide Players và **Same Room** (khóa cứng số phòng chung ở `ScriptMap.JoinPacket`, đảm bảo cả đội luôn vào đúng cùng một phòng dù script gọi `-1e9` hay số phòng khác).
- **Scheduler nâng cấp:** Hỗ trợ chỉnh riêng từng **Script Options** ngay trên hàng đợi Scheduler trước khi chạy, đồng bộ lệnh chạy/dừng cho toàn bộ tab.

#### 4. Giao diện phẳng gọn chuẩn macOS & Hệ sinh thái Skua
- **Giao diện macOS thuần:** Cửa sổ Manager dùng thanh tiêu đề gốc của macOS, thanh tab gọn gàng, loại bỏ các lớp card lồng nhau, badge màu mè và hiệu ứng glow dư thừa.
- **Đồng bộ trực tiếp `auqw/Scripts`:** Tương thích thẳng với kho script cộng đồng Skua và `CoreBots.cs`, tự động bỏ qua các kiểm tra Windows khi biên dịch script trên macOS.
- **Công cụ & Plugin đi kèm:** OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker, Logs, Console, Packet Sniffer/Spammer, chụp màn hình gốc macOS (`screencapture`) cho Discord webhook, âm báo (`afplay`), và ghi crash log tự động vào `~/Library/Application Support/MacSkua/crash_logs/`.

---

### Hướng dẫn chi tiết

| Bước | Máy Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`) | Máy Intel (`x86_64` — chưa kiểm thử) |
| --- | --- | --- |
| **1. Kiểm tra chip máy** | Bấm logo **Apple** góc trái trên → **About This Mac**. Dòng **Chip** ghi `Apple M1/M2/M3/M4`. | Bấm logo **Apple** góc trái trên → **About This Mac**. Dòng **Processor** ghi `Intel Core ...`. |
| **2. Kiểm tra macOS** | Dòng **macOS** phải từ **13.0 (Ventura)** trở lên. Nếu thấp hơn, vào **System Settings → General → Software Update** để cập nhật. | Dòng **macOS** phải từ **13.0 (Ventura)** trở lên. Nếu thấp hơn, cập nhật macOS trước khi cài. |
| **3. Tải đúng file** | Vào **[Releases](https://github.com/WStratos1101/MacSkua/releases/latest)** tải **`MacSkua-2.1.0-macos-arm64.dmg`** (khuyên dùng) hoặc **`MacSkua-2.1.0-macos-arm64.zip`**. | Vào **[Releases](https://github.com/WStratos1101/MacSkua/releases/latest)** tải **`MacSkua-2.1.0-macos-x64.dmg`**. |
| **4. Cài đặt app** | Mở file `.dmg` (hoặc giải nén `.zip`), **kéo icon `MacSkua`** thả vào thư mục **`Applications`**. | Mở file `.dmg`, **kéo icon `MacSkua`** thả vào thư mục **`Applications`**. |
| **5. Bỏ chặn lần đầu** | Mở ứng dụng **Terminal** (bấm `Cmd + Space`, gõ `Terminal` rồi Enter), dán lệnh này và bấm Enter (không hiện chữ gì là đã thành công):<br>`xattr -cr /Applications/MacSkua.app` | Mở ứng dụng **Terminal** (bấm `Cmd + Space`, gõ `Terminal` rồi Enter), dán lệnh này và bấm Enter (không hiện chữ gì là đã thành công):<br>`xattr -cr /Applications/MacSkua.app` |
| **6. Mở ứng dụng** | Mở **MacSkua** từ Launchpad / Spotlight, hoặc gõ `open /Applications/MacSkua.app` trong Terminal. | Mở **MacSkua** từ Launchpad / Spotlight, hoặc gõ `open /Applications/MacSkua.app` trong Terminal. |
| **7. Nếu vẫn bị chặn** | Vào **System Settings → Privacy & Security** → kéo xuống cuối bấm **Open Anyway**. Nếu vẫn báo lỗi hỏng file, chạy:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` | Vào **System Settings → Privacy & Security** → kéo xuống cuối bấm **Open Anyway**. Nếu vẫn báo lỗi hỏng file, chạy:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` |

> Dữ liệu người dùng (tài khoản, cấu hình, script, crash logs) được lưu tại `~/Library/Application Support/MacSkua`.

---

### Build từ mã nguồn

#### Yêu cầu
- Máy Mac **Apple Silicon (`arm64`)** chạy macOS 13 trở lên.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- File nhị phân `MacSkuaPlayer/MacSkuaPlayer` (`arm64` native).

#### Đóng gói `MacSkua.app`, `.zip` và `.dmg`
Chạy từ thư mục gốc của kho mã nguồn:

```bash
./build-macos.sh          # Build MacSkua.app self-contained
./build-macos.sh --dmg    # Build MacSkua.app + .dmg
./build-macos.sh --all    # Build MacSkua.app + .zip + .dmg
```

#### Build nhanh bằng .NET CLI

```bash
dotnet build Skua.App.Avalonia/Skua.App.Avalonia.csproj -c Release -m:1
dotnet build Skua.Manager.Avalonia/Skua.Manager.Avalonia.csproj -c Release -m:1
```

---

### Cấu trúc dự án

| Thư mục | Vai trò |
| --- | --- |
| `Skua.App.Avalonia/` | Client desktop chính (Avalonia 12, `MacTabbedHostWindow`, cầu nối Metal host & `Assets/skua.swf`). |
| `Skua.Manager.Avalonia/` | Trình quản lý tài khoản, Army Queue, Task Scheduler và Script Repo tích hợp. |
| `Skua.Core/`, `Skua.Core.Interfaces/`, `Skua.Core.Models/`, `Skua.Core.Utils/` | Dịch vụ lõi, API bot (bao gồm khóa room `ScriptMap.JoinPacket`), mô hình dữ liệu và tiện ích. |
| `Skua.Shared.Avalonia/` | Thành phần giao diện, theme và view dùng chung (About, Scheduler, Script Repo). |
| `Skua.Plugin.*` | Các plugin mở rộng (OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker). |
| `Skua.AS3/` | Mã nguồn ActionScript 3 của cầu nối game (`skua.swf`). |
| `build-macos.sh` | Script tự động publish self-contained `osx-arm64` và đóng gói `.app` / `.zip` / `.dmg`. |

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

**MacSkua (v2.1.0)** is a **100% native macOS Apple Silicon (`arm64` + Metal)** multi-account AdventureQuest Worlds client and automation toolkit (with an untested Intel `x86_64` build) built on the **Skua** and **VibeSkua** foundations.

Everything ships inside a **single self-contained macOS application (`MacSkua.app`)**: a flat macOS-native tabbed desktop client (Avalonia 12 / .NET 10), a native Metal Flash runtime (`MacSkuaPlayer`, built on Ruffle), an integrated **Manager** (Accounts, Army Queue, Task Scheduler, Script Repo), diagnostics, and plugins. **Zero external dependencies — no `.NET`, CleanFlash, Wine, Rosetta 2, or Artix Game Launcher required.**

> [!NOTE]
> **Apple Silicon (`arm64`) Primary — Intel (`x86_64`) Build Available (UNTESTED)**
>
> - **Apple Silicon (M1 / M2 / M3 / M4 — `arm64`):** Fully tested and recommended (`MacSkua-2.1.0-macos-arm64.dmg`).
> - **Intel (`x86_64`):** A separate Intel build (`MacSkua-2.1.0-macos-x64.dmg`) is now provided. However, it is **UNTESTED on real hardware** because the maintainers do not own an Intel Mac. Please report any issues if you test it.

**Unofficial Fork Disclaimer:** This macOS port was created independently from the open-source (MIT) codebase and **has NOT asked for prior permission from the owner of VibeSkua or the original authors of VibeSkua and Skua**. If any upstream maintainer of Skua or VibeSkua has concerns or requests changes/takedown, please open an issue or reach out and it will be addressed promptly.

**Note:** This project runs on *AI-assisted workflows alongside manual engineering and testing* — meaning AI only lends a hand while **Wstratos** is still the one breaking their back doing the real engineering, debugging, optimization, and testing on 8 GB of RAM (powered by caffeine and the sacred doctrine of *"if it compiles with 0 errors and doesn't turn 8 GB of RAM into a toaster, ship it"*). If you peek into the source and find anything mildly chaotic, it's not a bug — it's artisanal spaghetti. 😎

---

### Features (v2.1.0)

#### 1. Native Metal Player (`MacSkuaPlayer`)
- **100% Native Apple Silicon (`arm64` + Metal):** Powered by `MacSkuaPlayer` (Ruffle + Metal) — no Rosetta 2, no Wine, no Flash plugin, and no Artix Game Launcher.
- **Smooth Defaults:** Balanced Retina scaling (`balanced`), `no-sharp-snapshots` enabled so in-game Aura/Skill icons render properly on Metal, and **NoFX** enabled by default to reduce GPU/CPU load.
- **Native Cocoa Docking (`NSWindow`):** Keeps the game viewport docked inside the host window with proper z-order when interacting with toolbars, menus, or switching apps.

#### 2. **Abyssal** System (Replaces Headless) & 8 GB RAM Tuning
- **Abyssal Mode — True Zero-Render (`#1`):** Completely skips `wgpu`/Metal rendering and swapchain presentation inside `MacSkuaPlayer` whenever **Abyssal** mode is enabled (or a tab is hidden), dropping GPU usage to **~0%** while the AS3 VM, sockets, and Skua scripts keep running uninterrupted.
- **Aggressive `.NET` Memory Conservation (`#2`):** Enables `System.GC.ConserveMemory=9` across host and tab processes and triggers an optimized Gen2 GC when entering **Abyssal** mode to return unused RAM to macOS faster during overnight multi-account runs.
- **Proactive Graphics Cache Eviction:** Evicts unseen `cacheAsBitmap` surfaces after **30 seconds** while visible; in **Abyssal** mode or hidden tabs, lowers the threshold to **10 seconds** and trims `tessellation_cache` + `layer_cache` every **60 seconds**.
- **Staggered Multi-Tab Launches:** Automatically spaces batch account launches by **1.8 seconds** so opening a 4-account army never spikes RAM/CPU all at once.
- **Adaptive FPS & Apple Silicon QoS:**
  - Active visible tab: **30 FPS** on **P-cores**.
  - Hidden tab running a script: **24 FPS** on **P-cores** (`LOW` quality) so Ultra boss taunt/heal/WalkTo timing stays responsive.
  - Hidden idle / login tab: steps down to **10 FPS** on **E-cores**.
  - **Abyssal** mode: **0% GPU render**, 1 FPS background tick on **E-cores**.

#### 3. Unified Multi-Account & Army Controls
- **Single macOS App (`MacSkua.app`):** Launch the integrated **Manager** directly from the toolbar or `Cmd+Shift+M` (Accounts, Groups, Army Queue, Task Scheduler, Script Repo).
- **Army Toolbar:** Start All, Stop All, Load All, **Abyssal**, LagKiller, NoFX, Hide Players, and **Same Room** (locks every `ScriptMap.JoinPacket` call across all tabs to one shared room number, even when scripts request `-1e9` or different room numbers).
- **Enhanced Scheduler:** Configure per-script **Options** directly in the Scheduler queue and broadcast start/stop across all open tabs.

#### 4. Clean macOS UI & Skua Script Ecosystem
- **Flat macOS-Oriented Interface:** Native macOS window chrome for both Client and Manager, streamlined tab bar, and reduced nested cards, badges, and hover glows.
- **Direct `auqw/Scripts` Sync:** Works out of the box with the Skua community script repository and `CoreBots.cs`, with automatic macOS compile-time compatibility for Windows OS checks.
- **Built-in Plugins & Diagnostics:** OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker, Logs, Console, Packet diagnostics, native macOS screenshots (`screencapture`) for Discord webhooks, native alert tones (`afplay`), and automatic crash logging to `~/Library/Application Support/MacSkua/crash_logs/`.

---

### Hướng dẫn chi tiết

| Step | Apple Silicon (`M1 / M2 / M3 / M4` — `arm64`) | Intel (`x86_64` — untested) |
| --- | --- | --- |
| **1. Check your chip** | Click the **Apple** menu → **About This Mac**. Look for **Chip**: `Apple M1/M2/M3/M4`. | Click the **Apple** menu → **About This Mac**. Look for **Processor**: `Intel Core ...`. |
| **2. Check macOS version** | Must be **macOS 13.0 (Ventura)** or newer. If older, update via **System Settings → General → Software Update**. | Must be **macOS 13.0 (Ventura)** or newer. If older, update macOS before installing. |
| **3. Download the right file** | Open **[Releases](https://github.com/WStratos1101/MacSkua/releases/latest)** and download **`MacSkua-2.1.0-macos-arm64.dmg`** (recommended) or **`MacSkua-2.1.0-macos-arm64.zip`**. | Open **[Releases](https://github.com/WStratos1101/MacSkua/releases/latest)** and download **`MacSkua-2.1.0-macos-x64.dmg`**. |
| **4. Install the app** | Open the `.dmg` (or unzip `.zip`) and **drag `MacSkua`** into **`Applications`**. | Open the `.dmg` and **drag `MacSkua`** into **`Applications`**. |
| **5. Allow first launch** | Open **Terminal** (`Cmd + Space`, type `Terminal`, press Enter), paste this command and press Enter (no output means success):<br>`xattr -cr /Applications/MacSkua.app` | Open **Terminal** (`Cmd + Space`, type `Terminal`, press Enter), paste this command and press Enter (no output means success):<br>`xattr -cr /Applications/MacSkua.app` |
| **6. Open the app** | Launch **MacSkua** from Launchpad / Spotlight, or run `open /Applications/MacSkua.app` in Terminal. | Launch **MacSkua** from Launchpad / Spotlight, or run `open /Applications/MacSkua.app` in Terminal. |
| **7. If still blocked** | Open **System Settings → Privacy & Security** → scroll down and click **Open Anyway**. If it says "damaged", run:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` | Open **System Settings → Privacy & Security** → scroll down and click **Open Anyway**. If it says "damaged", run:<br>`codesign --force --deep --sign - /Applications/MacSkua.app` |

> User data (accounts, settings, scripts, crash logs) is stored in `~/Library/Application Support/MacSkua`.

---

### Building from source

#### Requirements
- **Apple Silicon Mac (`arm64`)** running macOS 13+.
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Native `arm64` `MacSkuaPlayer/MacSkuaPlayer` binary.

#### Automated macOS packaging
Run from the repository root:

```bash
./build-macos.sh          # Build self-contained MacSkua.app
./build-macos.sh --dmg    # Build MacSkua.app + .dmg
./build-macos.sh --all    # Build MacSkua.app + .zip + .dmg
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
| `Skua.App.Avalonia/` | Main desktop client (Avalonia 12, `MacTabbedHostWindow`, native Metal host bridge, `Assets/skua.swf`). |
| `Skua.Manager.Avalonia/` | Integrated Account, Army Queue, Task Scheduler, and Script Repo Manager. |
| `Skua.Core/`, `Skua.Core.Interfaces/`, `Skua.Core.Models/`, `Skua.Core.Utils/` | Core services, botting APIs (including `ScriptMap.JoinPacket` room lock), models, and utilities. |
| `Skua.Shared.Avalonia/` | Shared Avalonia UI components, styles, and views (About, Scheduler, Script Repo). |
| `Skua.Plugin.*` | Included plugins (OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker). |
| `Skua.AS3/` | ActionScript 3 game-client bridge sources (`skua.swf`). |
| `build-macos.sh` | Self-contained `osx-arm64` publish and `.app` / `.zip` / `.dmg` packaging script. |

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
