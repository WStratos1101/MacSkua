<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao
  scope: MacSkua (MIT/GPL-3.0 open-source host) x SKADI Assistant (proprietary All Rights Reserved partner module)
-->

<div align="center">

<p>
  <img src="Skua.Shared.Avalonia/Assets/SkuaClientShellImage.png" width="96" height="96" alt="MacSkua" />
  &nbsp;&nbsp;&nbsp;
  <img src="Skua.Shared.Avalonia/Assets/skadi-icon.png" width="96" height="96" alt="SKADI Assistant" />
</p>

<h1>MacSkua × SKADI Assistant</h1>

<p>Native macOS Universal AQW Client & Multi-Account Suite</p>

<p>
  Others force Windows bots through laggy Wine layers or VMs; MacSkua delivers a true native Metal + Raw-TCP Universal suite built for macOS and 8 GB RAM.
</p>

<p>
  MacSkua <code>v2.7.0</code> · SKADI <code>v2.8.5</code> · macOS 13+ · Universal Binary (<code>arm64</code> + <code>x86_64</code>) · <code>Mugetsu 3.0.0</code> core
</p>

<p>
  <img src="https://img.shields.io/badge/platform-macOS%20Universal%20(arm64%20%2B%20x64)-007ACC?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/macOS-13%2B-4CBB17?style=flat-square" alt="macOS 13+" />
  <img src="https://img.shields.io/badge/core-Mugetsu%203.0.0-E05D44?style=flat-square" alt="Mugetsu 3.0.0" />
  <img src="https://img.shields.io/badge/audit-24%2F24%20PASS-4CBB17?style=flat-square" alt="Audit 24/24 PASS" />
  <img src="https://img.shields.io/badge/MacSkua-v2.7.0%20MIT-2E8B57?style=flat-square" alt="MacSkua v2.7.0 MIT" />
  <img src="https://img.shields.io/badge/SKADI-v2.8.5%20All%20Rights%20Reserved-555555?style=flat-square" alt="SKADI v2.8.5 All Rights Reserved" />
</p>

<p>
  <a href="#tiếng-việt">Tiếng Việt</a> ·
  <a href="#english">Full English below</a> ·
  <a href="SKADI_GUIDE.md">SKADI Guide</a> ·
  <a href="COPYRIGHT.md">Copyright & Licenses</a>
</p>

<h3>⬇️ <a href="https://github.com/WStratos1101/MacSkua/releases/latest">Download Latest (Releases)</a> · <a href="https://github.com/WStratos1101/MacSkua/releases">All Releases</a></h3>

<p>
  Latest: <a href="https://github.com/WStratos1101/MacSkua/releases/tag/v2.7.0">MacSkua v2.7.0 × SKADI v2.8.5</a>. One Universal installer (<code>MacSkua-2.7.0-macos-universal.dmg</code> / <code>.zip</code>) for both Apple Silicon (<code>arm64</code>) and Intel (<code>x86_64</code>), or install via <code>brew install --cask WStratos1101/macskua/macskua</code>.
</p>

<p><em>Vietnamese guide first (<a href="#english">jump to Full English below</a>).</em></p>

</div>

---

<a id="tiếng-việt"></a>
## Tiếng Việt

Trước đây, người chơi AQW trên Mac muốn chạy bot gần như chỉ có cách dùng máy ảo hoặc lớp giả lập Wine vừa nặng, vừa giật và ngốn RAM. MacSkua × SKADI được xây dựng thuần cho macOS với Metal IOSurface, chế độ Abyssal Zero-Render và lõi SKADI Raw-TCP 0% GPU để treo nhiều tài khoản ổn định ngay trên máy Mac 8 GB RAM.

### Hỗ trợ phần cứng & Phân tách thành phần

- Bản Universal duy nhất (`MacSkua-2.7.0-macos-universal.dmg` / `.zip`): Chạy chung cho cả Apple Silicon (`M1 / M2 / M3 / M4`, `arm64`) và Intel (`x86_64`). Trình khởi chạy mỏng tự chọn đúng kiến trúc runtime và nhánh `MacSkuaPlayer` tương ứng, kết hợp First-Run Setup Wizard kiểm tra phần cứng và cấu hình sẵn hồ sơ tối ưu.
- Phân tách rõ MacSkua × SKADI Assistant:
  - MacSkua là dự án mã nguồn mở (MIT) port từ `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua` và `Bonxie` sang macOS; riêng `MacSkuaPlayer` tuân theo Ruffle (MIT/Apache-2.0), Mugetsu 3.0 và `skua-mugetsu` (GPL-3.0).
  - SKADI Assistant là module đối tác độc lập, mã nguồn đóng (All Rights Reserved) do Wstratos và Nguyễn Gia Bảo sở hữu hoàn toàn ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)), đóng gói dưới dạng `Modules/SKADI/MacSkua.Skadi.dll` và nạp động qua cầu nối mỏng MIT (`Skua.App.Avalonia/Bridges/Skadi/`). Giấy phép MIT/GPL-3.0 của MacSkua không áp dụng cho SKADI (xem chi tiết tại [LICENSE-SKADI](LICENSE-SKADI) và [COPYRIGHT.md](COPYRIGHT.md)).

> Lưu ý về nguồn gốc (Unofficial Fork): Bản port macOS này được thực hiện tự phát từ mã nguồn mở (MIT) và chưa xin phép trước chủ dự án VibeSkua cũng như các tác giả của VibeSkua và Skua. Nếu tác giả gốc có yêu cầu chỉnh sửa hoặc gỡ bỏ, vui lòng mở Issue hoặc liên hệ trực tiếp để nhóm xử lý ngay.

---

### Nâng cấp & Lịch sử phiên bản

<details open>
<summary>Nâng cấp nổi bật ở v2.7.0 (nhấn để thu gọn / mở rộng)</summary>

| Hạng mục | Chi tiết nâng cấp |
| --- | --- |
| Bản Universal macOS (`arm64` + `x86_64`) & Setup Wizard | Gộp 1 bộ cài `MacSkua-2.7.0-macos-universal.dmg` duy nhất cho cả chip M và Intel với launcher `.NET 10` in-process và `MacSkuaPlayer` Universal (`lipo`). Trình Setup Wizard lần đầu tự kiểm tra kiến trúc chip, dung lượng đĩa và áp dụng đúng hồ sơ vận hành. |
| Official Mode (`Cmd+0`) & Phím tắt Touch Bar | Ra mắt chế độ Official Mode gọn gàng kiểu `Artix Game Launcher`. Bật `--open-url-mode allow` để mở link trực tiếp từ game và tự cân chỉnh viewport `Metal-IOSurface` chống thanh đen đáy. |
| <img src="Skua.Shared.Avalonia/Assets/skadi-icon.png" width="16" height="16" alt="SKADI" align="absmiddle" /> SKADI Assistant `v2.8.5` | Bổ sung thu gọn từng cánh (`◀`/`▶`) và Pop-out (`⧉`) / Re-dock (`⊟`) không đè lên màn hình game. Nâng cấp lõi Ultra Boss thực chiến (`UltraGramiel`, `ChampionDrakath` 2-man taunt, giữ chiến thuật 3-man taunt `UltraSpeaker`, tự động fallback DPS khi thiếu CAV, tự phục hồi Slot 5 sau reconnect), Smart Ultra Prep (rà Inventory & Bank, xác nhận mua Potion bằng Gold trực tiếp với khóa tuyệt đối 0 AC, rút Gold Voucher từ Bank trước) và QuestSync xả đủ lượt stack. Xem [SKADI_GUIDE.md](SKADI_GUIDE.md). |
| Plugin tích hợp & Kiểm định 24/24 | Cosmetics bổ sung `Apply to: Self | Target`, phủ tên/guild/màu tầng hiển thị an toàn và nút `Revert`. DailyTracker thêm đếm ngược Daily/Weekly Reset (EST) và lọc Ultra Weekly. Ký Hardened Runtime toàn bộ binary, đạt kiểm định phát hành `24/24 PASS`. |

</details>

<details>
<summary>So sánh các phiên bản trước (v2.0.0 đến v2.7.0)</summary>

| Phiên bản | Điểm thay đổi chính |
| --- | --- |
| `v2.7.0` | Bản Universal (`arm64` + `x86_64`) kèm First-Run Setup Wizard, Official Mode (`Cmd+0`), SKADI `v2.8.5` (thu gọn cánh, Pop-out, Ultra Boss & Smart Gold Prep 0 AC), Cosmetics Self/Target/Revert, DailyTracker EST countdown, kiểm định 24/24 PASS. |
| `v2.6.0` | Biên dịch Roslyn ngoài tiến trình (`--compile-worker`), `getListIfChanged` delta-stamp, SKADI `v2.7.0` chuẩn hóa 10 nhóm Quest, `SquadMonitor` HostPlugin, chống App Nap, `Save All Logs`, Update Snooze, sửa tự phục hồi Player restart, vá ABI Intel Sequoia (`_objc_msgSend_stret`), kiểm định 16/16 + mô phỏng 100h PASS. |
| `v2.5.0` | Kiến trúc 1 cửa sổ Metal IOSurface, lõi Mugetsu `3.0.0-skua.1`, chạy trực tiếp `.gbot`, tách module SKADI cập nhật độc lập trên thanh công cụ, Launcher Autopilot, lõi Ultra Boss, Cosmetics `Override Preview`, `PersistentBackendClient`, kiểm định 16/16 PASS. |
| `v2.4.0` | Nâng cấp runtime Ruffle `0.8.0` Metal, SKADI `v2.4` (bộ nhận diện kỹ năng theo Aura, tự đồng bộ quest theo Leader), trình cập nhật 1 chạm, phát hành kho Homebrew Cask và tách giấy phép `LICENSE-SKADI`. |
| `v2.3.0` | SKADI `v2.3` tách riêng 2 chế độ `Bot (.cs)` và `Assistant` để tránh xung đột, tối ưu chất lượng dựng hình Metal và sửa lỗi mở lại cửa sổ `MacSkua.Manager` trên macOS. |
| `v2.2.0` | Tích hợp SKADI Assistant lần đầu (chạy tối đa 7 tài khoản Raw-TCP 0% GPU cạnh cửa sổ chính), làm mới hộp thoại `AboutView` và cập nhật banner đăng nhập. |
| `v2.1.0` | Ra mắt chế độ Abyssal Zero-Render thay cho Headless (khắc phục lỗi busy-spin 88% CPU ở tab ẩn), bật `GCConserveMemory=9`, ký ad-hoc khi build và bổ sung bản thử nghiệm Intel `x64`. |
| `v2.0.0` | Bản phát hành native Apple Silicon (`arm64` + Metal) đầu tiên: hợp nhất client đa tab Avalonia 12 / `.NET 10` và Manager, khóa Same Room, giao diện phẳng theo chuẩn macOS. |

</details>

---

### Hướng dẫn tải và cài đặt (cho người mới, chỉ cần copy-paste)

Dùng chung một bản Universal cho cả Apple Silicon (`M1 / M2 / M3 / M4`, `arm64`) và Intel (`x86_64`) trên macOS 13 (Ventura) trở lên.

#### Cách 1: Cài bằng Homebrew (copy-paste từng dòng, khuyên dùng)

1. Mở Terminal: bấm `Cmd + Space` → gõ `Terminal` → bấm `Enter`.
2. Kiểm tra máy đã có Homebrew chưa (dán dòng dưới rồi bấm `Enter`):
```bash
brew --version
```
- Nếu hiện số phiên bản Homebrew → máy đã có sẵn, nhảy thẳng xuống Bước 5.
- Nếu hiện `command not found: brew` → làm tiếp Bước 3.

3. Cài Homebrew (chờ vài phút cho máy tự tải):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- Khi thấy `Password:`, nhập mật khẩu đăng nhập máy Mac rồi bấm `Enter` (màn hình sẽ không hiện dấu chấm hay ký tự khi gõ, cứ gõ đúng rồi Enter).
- Nếu hỏi `Press RETURN/ENTER to continue`, bấm `Enter`.

4. Kích hoạt lệnh `brew` (kiểm tra chip tại logo Apple góc trái trên → About This Mac):

- Máy Apple Silicon (`M1 / M2 / M3 / M4`), dán lần lượt 2 dòng sau:
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```

- Máy Intel (`Intel Core ...`), thường tự nhận sẵn; chỉ dán dòng dưới nếu vẫn báo `command not found`:
```bash
eval "$(/usr/local/bin/brew shellenv)"
```

5. Cấp quyền tin cậy cho kho cài đặt MacSkua:
```bash
brew trust wstratos1101/macskua
```
*(Nếu phiên bản Homebrew báo không có lệnh `trust`, bỏ qua bước này và làm tiếp Bước 6.)*

6. Cài MacSkua (tự cài bản Universal và tự bỏ chặn Gatekeeper):
```bash
brew install --cask WStratos1101/macskua/macskua
```

7. Mở ứng dụng:
```bash
open /Applications/MacSkua.app
```
Lần mở đầu tiên sẽ hiện Setup Wizard để xác nhận chip (Apple Silicon hoặc Intel) và tối ưu cấu hình. Từ các lần sau, mở MacSkua bình thường từ Launchpad hoặc Spotlight.

Cập nhật khi có bản mới hoặc gỡ cài đặt:
```bash
brew upgrade --cask macskua
```
```bash
brew uninstall --cask macskua
```

#### Cách 2: Không dùng Homebrew (tải thủ công từ GitHub Releases)

1. Yêu cầu hệ thống: macOS 13.0 (Ventura) trở lên, dùng chung cho cả máy Apple Silicon (`M1 / M2 / M3 / M4`) và Intel (`x86_64`).
2. Vào [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) tải `MacSkua-2.7.0-macos-universal.dmg` (khuyên dùng) hoặc `.zip`.
3. Mở `.dmg` (hoặc giải nén `.zip`), kéo `MacSkua` thả vào `Applications`.
4. Bỏ chặn Gatekeeper lần đầu trong Terminal (`Cmd + Space` → `Terminal`):
```bash
xattr -cr /Applications/MacSkua.app
```
5. Mở MacSkua từ Launchpad / Spotlight, hoặc chạy `open /Applications/MacSkua.app` và hoàn tất Setup Wizard.

> Quyền riêng tư: Toàn bộ dữ liệu người dùng (tài khoản, cấu hình, script, crash logs) lưu cục bộ tại `~/Library/Application Support/MacSkua`, không tải lên máy chủ chung và không thu thập dữ liệu.

---

### Xử lý sự cố (Troubleshooting)

<details open>
<summary>Các lỗi thường gặp và cách xử lý nhanh</summary>

1. Bị chặn mở app bởi Gatekeeper trên macOS Sequoia (15+):
   - MacSkua là dự án cộng đồng chưa ký chứng chỉ trả phí của Apple nên macOS báo `"MacSkua" chưa được mở`.
   - Bấm `Xong` (không bấm `Chuyển vào Thùng rác`) → mở `System Settings` → `Privacy & Security` → kéo xuống `Security` bấm `Open Anyway` và xác nhận mật khẩu / Touch ID.
   - Nếu không thấy `Open Anyway`, chạy trong Terminal:
   ```bash
   sudo xattr -rd com.apple.quarantine /Applications/MacSkua.app
   open /Applications/MacSkua.app
   ```
2. Báo lỗi `"MacSkua" is damaged and can't be opened`:
   ```bash
   xattr -cr /Applications/MacSkua.app
   codesign --force --deep --sign - /Applications/MacSkua.app
   ```
3. Mở bản mới nhưng thấy giao diện cũ hoặc chạy song song 2 bản:
   - Tắt hẳn mọi cửa sổ cũ (`Cmd + Q`), xóa bản `MacSkua.app` cũ trong `Applications` trước khi kéo bản mới vào (hoặc dùng `brew upgrade --cask macskua` hoặc nút cập nhật trên thanh công cụ).
4. Muốn giảm tải thêm khi treo nhiều tài khoản trên máy 8 GB RAM:
   - Bật `NoFX` hoặc `LagKiller`, chỉnh `Performance Mode` / `Memory Limit` trong `Application Options → MacSkua Player`, hoặc bật `Abyssal` khi treo nền xuyên đêm.
5. Crash bất thường:
   - Gửi kèm nhật ký lỗi cục bộ tại `~/Library/Application Support/MacSkua/crash_logs/` khi mở Issue.

</details>

---

### Ghi công (Credits)

- [auqw/skua](https://github.com/auqw/skua): Framework Skua gốc, lõi tự động hóa và hệ sinh thái script cộng đồng.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua): Nền tảng chuyển đổi giao diện sang Avalonia đa nền tảng.
- [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua): Dự án VibeSkua thượng nguồn (multi-tab, OMNISCOPE, Army Scheduler, Manager).
- [retr0gr4d3/Bonxie](https://github.com/retr0gr4d3/Bonxie): Bản fork Ruffle/Linux của VibeSkua làm nền tảng tích hợp bridge `MacSkuaPlayer` và một số kiểm thử/tiện ích dùng chung trong MacSkua.
- [Ruffle](https://ruffle.rs/) & [mugetsu](https://github.com/mugetsu-aqw/mugetsu) / [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu): Trình giả lập Flash thuần Rust/Metal làm nền tảng cho `MacSkuaPlayer`.
- Wstratos & Nguyễn Gia Bảo: Thực hiện bản port macOS (MacSkua), kiến trúc Universal Metal IOSurface 1 cửa sổ, tích hợp `.gbot`, phát triển SKADI Assistant và kiểm thử thực chiến toàn hệ thống.

### Bản quyền, Giấy phép & Miễn trừ trách nhiệm

| Thành phần | Quyền sở hữu / Dự án gốc | Giấy phép |
| --- | --- | --- |
| SKADI Assistant (`Modules/SKADI/MacSkua.Skadi.dll`) | Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)) | Độc quyền, All Rights Reserved ([LICENSE-SKADI](LICENSE-SKADI)) |
| MacSkua host, UI Avalonia & cầu nối MIT (`Bridges/Skadi/`) | `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua`, `Bonxie`, bản port macOS bởi Wstratos & Nguyễn Gia Bảo | MIT ([LICENSE](LICENSE)) |
| `MacSkuaPlayer` (lõi Ruffle + Mugetsu 3.0 + tích hợp Skua) | [Ruffle](https://github.com/ruffle-rs/ruffle), [Mugetsu 3.0](https://github.com/mugetsu-aqw/mugetsu) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | MIT/Apache-2.0 & GPL-3.0 |

Wstratos và Nguyễn Gia Bảo không nhận bản quyền lên mã nguồn nền của các dự án thượng nguồn. Toàn bộ tài nguyên, dữ liệu và sở hữu trí tuệ của trò chơi thuộc về Artix Entertainment, LLC.

Chỉ dùng cho mục đích học tập và cá nhân. Việc sử dụng phần mềm này có thể vi phạm Điều khoản Dịch vụ của trò chơi. Bạn tự chịu trách nhiệm với mọi rủi ro liên quan đến tài khoản. Phần mềm được cung cấp nguyên trạng (*"as is"*), không có bất kỳ bảo đảm nào.

---
---

<a id="english"></a>
## English

Until now, running AQW bots on macOS meant wrestling with virtual machines or laggy Wine translation layers that drained CPU and RAM. MacSkua × SKADI is built natively for macOS with single-window Metal IOSurface rendering, Abyssal Zero-Render, and a 0% GPU Raw-TCP companion engine so multi-account farming stays smooth even on an 8 GB Mac.

### Hardware Support & Module Separation

- Single Universal Package (`MacSkua-2.7.0-macos-universal.dmg` / `.zip`): Runs natively on both Apple Silicon (`M1 / M2 / M3 / M4`, `arm64`) and Intel (`x86_64`). A thin in-process `.NET 10` Universal launcher selects the matching runtime slice and `MacSkuaPlayer` architecture automatically, paired with a First-Run Setup Wizard that verifies your hardware and applies the right profile.
- Clear separation between MacSkua × SKADI Assistant:
  - MacSkua is an open-source (MIT) macOS port built on `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua`, and `Bonxie`; `MacSkuaPlayer` follows Ruffle (MIT/Apache-2.0), Mugetsu 3.0, and `skua-mugetsu` (GPL-3.0).
  - SKADI Assistant is an independent proprietary partner module (All Rights Reserved) owned exclusively by Wstratos & Nguyen Gia Bao ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)), bundled as `Modules/SKADI/MacSkua.Skadi.dll` and dynamically loaded via a thin MIT bridge (`Skua.App.Avalonia/Bridges/Skadi/`). MacSkua's MIT/GPL-3.0 licenses do not cover SKADI (see [LICENSE-SKADI](LICENSE-SKADI) and [COPYRIGHT.md](COPYRIGHT.md)).

> Unofficial Fork Disclaimer: This macOS port was created independently from the open-source (MIT) codebase without prior permission from the owner or original authors of VibeSkua and Skua. If any upstream maintainer has concerns or requests changes or takedown, please open an issue or reach out and it will be addressed promptly.

---

### Upgrades & Version History

<details open>
<summary>Key upgrades in v2.7.0 (click to collapse / expand)</summary>

| Area | Details |
| --- | --- |
| Universal macOS App (`arm64` + `x86_64`) & Setup Wizard | Unified `MacSkua-2.7.0-macos-universal.dmg` supporting both Apple Silicon and Intel via an in-process `.NET 10` Universal launcher and `lipo`-merged `MacSkuaPlayer`. First-Run Setup Wizard validates hardware architecture, free disk space, and optimal runtime profile. |
| Official Mode (`Cmd+0`) & Touch Bar Shortcuts | Adds clean Official Mode styled like `Artix Game Launcher`. Enables `--open-url-mode allow` for in-game links and self-healing `Metal-IOSurface` viewport alignment. |
| <img src="Skua.Shared.Avalonia/Assets/skadi-icon.png" width="16" height="16" alt="SKADI" align="absmiddle" /> SKADI Assistant `v2.8.5` | Adds independent wing collapse (`◀`/`▶`) and Pop-out (`⧉`) / Re-dock (`⊟`) without overlapping the game viewport. Upgrades the Ultra Boss engine (`UltraGramiel`, 2-man `ChampionDrakath`, preserved 3-man `UltraSpeaker`, automatic DPS fallback when CAV is missing, reconnect Slot 5 recovery), Smart Ultra Prep (Inventory & Bank scan, confirmed Gold-only potion purchase with strict 0-AC guard, Bank Gold Voucher withdrawal), and multi-stack QuestSync. See [SKADI_GUIDE.md](SKADI_GUIDE.md). |
| Built-in Plugins & 24/24 Release Audit | Cosmetics adds `Apply to: Self | Target`, display-layer name/guild/color overrides, and `Revert`. DailyTracker adds Daily/Weekly Reset (EST) countdowns and Ultra Weekly filtering. Full Hardened Runtime signing passes `24/24` release audit checks. |

</details>

<details>
<summary>Previous versions comparison (v2.0.0 to v2.7.0)</summary>

| Version | Highlights |
| --- | --- |
| `v2.7.0` | Universal macOS package (`arm64` + `x86_64`) with First-Run Setup Wizard, Official Mode (`Cmd+0`), SKADI `v2.8.5` (wing collapse, Pop-out, Ultra Boss & Smart Gold Prep 0 AC), Cosmetics Self/Target/Revert, DailyTracker EST countdowns, 24/24 audit PASS. |
| `v2.6.0` | Out-of-process Roslyn `--compile-worker`, `getListIfChanged` delta-stamping, SKADI `v2.7.0` (10 quest categories hardened), `SquadMonitor` HostPlugin, App Nap guard, `Save All Logs`, Update Snooze, Player restart recovery, Intel Sequoia `_objc_msgSend_stret` fix, 16/16 audit & 100h sim PASS. |
| `v2.5.0` | True single-window Metal IOSurface architecture, Mugetsu `3.0.0-skua.1`, native `.gbot` runner, standalone SKADI with independent toolbar updates, Launcher Autopilot, Ultra Boss core, Cosmetics `Override Preview`, `PersistentBackendClient`, 16/16 PASS audit. |
| `v2.4.0` | Ruffle `0.8.0` Metal runtime, SKADI `v2.4` (Aura-aware skill catalog, automatic Leader Quest Sync), 1-click updater, Homebrew Cask tap, and split `LICENSE-SKADI`. |
| `v2.3.0` | SKADI `v2.3` separating `Bot (.cs)` and `Assistant` modes to prevent conflicts, high-quality Metal rendering optimizations, and macOS `MacSkua.Manager` reopen fix. |
| `v2.2.0` | Initial SKADI Assistant integration (up to 7 Raw-TCP 0% GPU companion accounts alongside the main window), refreshed `AboutView`, and updated login banner. |
| `v2.1.0` | Introduced Abyssal Zero-Render mode replacing Headless (fixing 88% CPU hidden-tab busy-spin), enabled `GCConserveMemory=9`, ad-hoc build signing, and experimental Intel `x64` build. |
| `v2.0.0` | First official native Apple Silicon (`arm64` + Metal) release: unified multi-tab Avalonia 12 / `.NET 10` client and Manager, Same Room lock, and flat macOS UI layout. |

</details>

---

### Download & Installation (beginner-friendly, copy-paste line by line)

One Universal package works for both Apple Silicon (`M1 / M2 / M3 / M4`, `arm64`) and Intel (`x86_64`) Macs on macOS 13.0 (Ventura) or newer.

#### Option 1: Install via Homebrew (recommended)

1. Open Terminal: press `Cmd + Space` → type `Terminal` → press `Enter`.
2. Check if Homebrew is installed (paste and press `Enter`):
```bash
brew --version
```
- If it prints a Homebrew version → skip straight to Step 5.
- If it says `command not found: brew` → continue to Step 3.

3. Install Homebrew (wait a few minutes to finish):
```bash
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```
- When prompted for `Password:`, type your Mac login password and press `Enter` (nothing appears on screen while typing, which is normal).
- If prompted `Press RETURN/ENTER to continue`, press `Enter`.

4. Enable the `brew` command (check Apple menu → About This Mac):

- Apple Silicon (`M1 / M2 / M3 / M4`), paste these 2 lines one by one:
```bash
echo 'eval "$(/opt/homebrew/bin/brew shellenv)"' >> ~/.zprofile
```
```bash
eval "$(/opt/homebrew/bin/brew shellenv)"
```

- Intel (`Intel Core ...`), usually works automatically; run only if `brew` says `command not found`:
```bash
eval "$(/usr/local/bin/brew shellenv)"
```

5. Trust the MacSkua tap:
```bash
brew trust wstratos1101/macskua
```
*(If an older Homebrew version reports `unknown command: trust`, skip this step and go to Step 6.)*

6. Install MacSkua (installs the Universal build and clears Gatekeeper quarantine):
```bash
brew install --cask WStratos1101/macskua/macskua
```

7. Launch MacSkua:
```bash
open /Applications/MacSkua.app
```
On first launch, complete the Setup Wizard to confirm your chip profile. Afterwards, launch MacSkua anytime from Launchpad or Spotlight.

Upgrade or uninstall:
```bash
brew upgrade --cask macskua
```
```bash
brew uninstall --cask macskua
```

#### Option 2: Manual download from GitHub Releases (no Homebrew required)

1. System requirement: macOS 13.0 (Ventura) or newer on Apple Silicon (`arm64`) or Intel (`x86_64`).
2. Open [Releases](https://github.com/WStratos1101/MacSkua/releases/latest) and download `MacSkua-2.7.0-macos-universal.dmg` (recommended) or `.zip`.
3. Open `.dmg` (or unzip `.zip`) and drag `MacSkua` into `Applications`.
4. Clear Gatekeeper quarantine on first launch in Terminal (`Cmd + Space` → `Terminal`):
```bash
xattr -cr /Applications/MacSkua.app
```
5. Open from Launchpad / Spotlight, or run `open /Applications/MacSkua.app` and complete the Setup Wizard.

> Privacy: All user data (accounts, settings, scripts, crash logs) is stored strictly locally at `~/Library/Application Support/MacSkua`. Nothing is uploaded to any shared server and no user data is collected.

---

### Troubleshooting

<details open>
<summary>Common issues & quick fixes</summary>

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
   - Quit all running MacSkua windows (`Cmd + Q`), remove the old `MacSkua.app` from `Applications`, then drag the new `v2.7.0` app in (or use `brew upgrade --cask macskua` or the toolbar updater).
4. Extra performance headroom on 8 GB Macs:
   - Use `NoFX` or `LagKiller`, adjust `Performance Mode` / `Memory Limit` in `Application Options → MacSkua Player`, or toggle `Abyssal` for overnight background sessions.
5. Unexpected crashes:
   - Check local crash logs at `~/Library/Application Support/MacSkua/crash_logs/` when reporting an issue.

</details>

---

### Credits

- [auqw/skua](https://github.com/auqw/skua): Original Skua framework, core automation API, and community script ecosystem.
- [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua): Cross-platform Avalonia UI foundation.
- [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua): Upstream VibeSkua workspace, OMNISCOPE, Army Scheduler, and Manager.
- [retr0gr4d3/Bonxie](https://github.com/retr0gr4d3/Bonxie): Ruffle/Linux fork of VibeSkua underlying the `MacSkuaPlayer` bridge integration and shared utilities/tests in MacSkua.
- [Ruffle](https://ruffle.rs/) and [mugetsu](https://github.com/mugetsu-aqw/mugetsu) / [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu): Native Rust/Metal Flash runtime powering `MacSkuaPlayer`.
- Wstratos & Nguyen Gia Bao: macOS port (MacSkua), single-window Universal Metal IOSurface architecture, `.gbot` integration, SKADI Assistant, and live testing.

### Copyright, License and Disclaimer

| Component | Ownership / Upstream Project | License |
| --- | --- | --- |
| SKADI Assistant (`Modules/SKADI/MacSkua.Skadi.dll`) | © 2026 Wstratos & Nguyen Gia Bao. All rights reserved. ([WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)) | Proprietary, All Rights Reserved ([LICENSE-SKADI](LICENSE-SKADI)) |
| MacSkua host, Avalonia UI & MIT bridge (`Bridges/Skadi/`) | `auqw/skua`, `ArrowDev123/Skua`, `VibeSkua`, `Bonxie`, macOS port by Wstratos & Nguyen Gia Bao | MIT ([LICENSE](LICENSE)) |
| `MacSkuaPlayer` (Ruffle + Mugetsu 3.0 + Skua integration) | [Ruffle](https://github.com/ruffle-rs/ruffle), [Mugetsu 3.0](https://github.com/mugetsu-aqw/mugetsu) & [skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | MIT/Apache-2.0 & GPL-3.0 |

Wstratos and Nguyen Gia Bao do not claim copyright over the upstream codebase. Original game assets and intellectual property belong to Artix Entertainment, LLC.

Educational and personal use only. Use of this software may violate the associated game's Terms of Service. You are responsible for all account risks. The project is provided "as is", without warranty.

---

<div align="center">

<p>
  <a href="SKADI_GUIDE.md">SKADI Guide</a> ·
  <a href="COPYRIGHT.md">Copyright & Licenses</a> ·
  <a href="LICENSE">MIT License (MacSkua)</a> ·
  <a href="LICENSE-SKADI">Proprietary License (SKADI)</a>
</p>

<p>MacSkua: MIT License · MacSkuaPlayer: MIT/Apache-2.0 &amp; GPL-3.0</p>

<p>SKADI Assistant: © 2026 Wstratos &amp; Nguyen Gia Bao. All rights reserved.</p>

<p>
  ⬇️ <a href="https://github.com/WStratos1101/MacSkua/releases/latest">Download Latest</a> ·
  <a href="https://github.com/WStratos1101/MacSkua/releases">All Releases</a>
</p>

</div>
