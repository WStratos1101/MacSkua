<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao
  scope: SKADI Assistant v2.8.7 Step-by-Step User Guide (original IP)
-->

# Hướng dẫn sử dụng SKADI Assistant v2.8.7

> [Tiếng Việt](#tiếng-việt) | [English](#english)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

SKADI Assistant là mô-đun đối tác độc lập đi kèm sẵn trong các bản phát hành chính thức của MacSkua (`MacSkua v2.7.1 × SKADI v2.8.7`). SKADI chạy song song tối đa 7 tài khoản đồng hành qua Raw-TCP ở mức 0% GPU ngay cạnh cửa sổ chính của MacSkua, tối ưu cho máy 8 GB RAM.

### Bước 1 — Mở SKADI & điều khiển Dock trên thanh công cụ

<p>
  <img src="docs/images/skadi/step-01-toolbar-dock.png" width="760" alt="Thanh công cụ SKADI và các nút điều khiển Dock" />
</p>

1. Bấm nút `SKADI` trên thanh công cụ (hoặc nhấn `Cmd + Shift + R`) để mở/ẩn 2 cánh điều khiển hai bên cửa sổ game:
   - **Cánh trái:** Cài đặt chế độ (`Bot` / `Assistant`), máy chủ, Leader, Ultra Boss, Class & Skill, tùy chọn chiến đấu/nhặt đồ và bảng tiến độ `BOT PROGRESS`.
   - **Cánh phải:** Danh sách tối đa 7 tài khoản (`SQUAD`) ở trên và khung `Console` theo dõi log ở dưới.
2. Dùng các nút ngay cạnh nút `SKADI` để điều chỉnh nhanh không gian chơi:
   - `◀` / `▶`: Thu gọn hoặc mở lại riêng từng cánh trái / cánh phải.
   - `⧉` / `⊟`: Tách SKADI thành cửa sổ nổi (`Pop-out`) hoặc gắn lại hai bên màn hình game (`Re-dock`).
3. Các nút thao tác nhanh chung của MacSkua trên cùng thanh công cụ: `Start All`, `Stop All`, `Load All`, `Abyssal`, `LagKiller`, `NoFX`, `Hide`, `Same Room`.

---

### Bước 2 — Thêm tài khoản vào đội hình (`SQUAD`)

<p>
  <img src="docs/images/skadi/step-02-add-account.png" width="320" alt="Hộp chọn thêm tài khoản vào SKADI" />
</p>

1. Ở góc trên bên phải bảng `SQUAD`, bấm `+ Add` để mở thanh chọn tài khoản.
2. Chọn tài khoản đã lưu từ `Manager` trong danh sách thả xuống rồi bấm `Add`.
   - Bấm biểu tượng người có cây bút ở ngoài cùng bên phải nếu muốn nhập tay `username` / `password`.
   - Tài khoản đang đăng nhập ở tab chính của MacSkua sẽ tự ẩn để tránh đăng nhập trùng.
   - Danh sách đội hình tự động lưu cho các lần mở sau.

---

### Bước 3 — Xem trạng thái đội hình & chỉnh từng tài khoản (`...`)

<p>
  <img src="docs/images/skadi/step-03-squad-roles.png" width="310" alt="Danh sách 4 tài khoản SKADI kèm badge vai trò" />
  &nbsp;&nbsp;
  <img src="docs/images/skadi/step-04-slot-menu.png" width="300" alt="Menu nhanh cho từng tài khoản trong SKADI" />
</p>

1. Mỗi dòng tài khoản hiển thị số thứ tự (`01`–`07`), tên tài khoản, badge vai trò (`LR` / `AP` / `LOO` / `DPS`), map, thanh HP, nút chạy/dừng riêng (`▶` / `■`) và nút menu `...`.
2. **Màu thanh dọc bên trái từng dòng** cho biết trạng thái tức thì:
   - **Xanh lá:** Đang chạy kịch bản `Bot (.cs/.gbot)`.
   - **Xanh dương:** Đã đăng nhập Online và đang chờ lệnh.
   - **Tím:** Đang hoạt động ở chế độ `Assistant` (`Follow` / `Leech` / `Ultra`).
3. Bấm `...` (hoặc chuột phải) lên một tài khoản để mở menu nhanh:
   - `Role`: Đặt vai trò chung (`Auto` / `DPS` / `Heal` / `Leech`).
   - `Ultra Role`: Gán cố định vai trò Ultra (`Auto` / `LR` / `AP` / `LOO` / `DPS`).
   - `Equip Class` / `Skill Set`: Ghi đè class và bộ skill riêng cho tài khoản đó.
   - `Goto Leader now`: Cho tài khoản di chuyển ngay sang chỗ Leader.
   - `View slot log`: Lọc khung `Console` chỉ xem log của riêng tài khoản này.
   - `Remove from squad`: Gỡ tài khoản khỏi đội hình.

---

### Bước 4 — Chạy chung kịch bản ở chế độ `Bot (.cs/.gbot)`

<p>
  <img src="docs/images/skadi/step-05-bot-mode.png" width="280" alt="Cánh trái SKADI chế độ Bot và bảng BOT PROGRESS" />
</p>

1. Ở mục `MODE`, chọn `Bot (.cs/.gbot)`.
2. Chọn `Server` (để mặc định `Auto (Launcher)` để tự bám theo server của tab chính, hoặc bấm `↻` để làm mới danh sách server).
3. Bấm `Load Script` để chọn file `.cs` (Skua) hoặc `.gbot` (Grimoire).
4. Nếu script `.cs` có tùy chọn cấu hình, bấm `Opt` để thiết lập dùng chung cho cả đội.
5. *(Tùy chọn)* Cố định `Class` / `Skill` ở mục `CLASS & SKILL` nếu muốn ghi đè.
6. Bấm `Start All` (góc trên cánh trái) hoặc `Run` để chạy đồng loạt. Bấm `Disconnect` khi muốn ngắt kết nối toàn đội.
7. Theo dõi tiến độ trực tiếp ở mục `BOT PROGRESS`: số acc `RUN` / `IDLE` / `ALERT`, thời gian chạy (`Uptime`), số lần chết (`Deaths`), rớt mạng (`DC`) và mục tiêu hiện tại (`Target`).

---

### Bước 5 — Chạy chế độ `Assistant` (`Follow` / `Leech`)

<p>
  <img src="docs/images/skadi/step-06-assistant-follow.png" width="560" alt="Cánh trái SKADI chế độ Assistant Follow và các tùy chọn" />
</p>

1. Ở mục `MODE`, chọn `Assistant`.
2. Chọn `Server` và `Leader` (chọn tên tài khoản đang mở ở tab chính; bấm nút bên cạnh để làm mới danh sách Leader).
3. Chọn `Follow` (đi theo hỗ trợ đánh quái, hồi máu, dùng skill) hoặc `Leech` (đi theo an toàn, hạn chế đánh).
4. Tùy chỉnh các mục bên dưới theo nhu cầu:
   - `CLASS & SKILL`: Cố định class và bộ skill ưu tiên (hỗ trợ tìm nhanh).
   - `FOLLOW & COMBAT`:
     - `Copy Walk`: Di chuyển theo vị trí của Leader.
     - `Anti-Cnt`: Tự tạm dừng đánh khi quái phản đòn.
     - `Passive`: Hạn chế tự động tấn công.
     - `SmartHeal` & thanh trượt `Heal`: Tự hồi máu khi HP tụt dưới ngưỡng đã chọn.
     - `AlwaysGoto`: Tự bám theo khi bị tách map/phòng với Leader.
     - `LeaderChat`: Nhận lệnh điều khiển qua khung chat của Leader.
     - `Relogin`: Tự đăng nhập lại nếu mất kết nối.
     - `CBO Class` / `Auto Class` / `Boost Gear`: Tự động chọn class và trang bị boost.
     - `Park`: Vị trí đứng chờ khi không theo sát Leader (`Stay` / `Whitemap` / `House`).
   - `LOOT & QUEST`:
     - `Quest Sync (.acc / .turnin)`: Tự nhận và trả quest theo Leader (hỗ trợ tự xả nhiều lượt stack).
     - `AC Drops` / `All Drops`: Tự nhặt đồ AC hoặc toàn bộ vật phẩm rơi.
     - `Drop Whitelist` / `Drop Blacklist`: Lọc vật phẩm muốn nhặt hoặc bỏ qua (ngăn cách bằng dấu phẩy).
5. Bấm `Start All` để khởi chạy.

---

### Bước 6 — Đánh Boss tự động với `Assistant → Ultra` & chế độ `ALL`

<p>
  <img src="docs/images/skadi/step-07-ultra-all.png" width="560" alt="Cánh trái SKADI chế độ Assistant Ultra và danh sách chọn Boss ALL" />
</p>

1. Ở mục `MODE`, chọn `Assistant` → chọn thẻ `Ultra`.
2. Chọn `Leader`:
   - Để `(None)` (hoặc chọn 1 acc thuộc chính đội SKADI) để chạy đội hình 4 acc thuần SKADI trong phòng riêng (`Room`, mặc định `9999`).
   - Hoặc chọn tài khoản đang mở trên tab chính nếu bạn tự cầm 1 vai.
3. Chọn `Boss`:
   - Chọn **`ALL`** để SKADI tự quét cả 4 Daily Ultra và 7 Weekly Ultra trên toàn đội hình, tự lọc ra những boss còn thiếu quest và đánh nối tiếp theo thứ tự **Daily → Weekly**. Khi hoàn tất hết, hộp thoại xác nhận sẽ hỏi bạn có muốn đánh lặp lại 7 Weekly hay dừng an toàn.
   - Hoặc chọn riêng 1 trong 11 Ultra Boss cụ thể.
4. Giữ `Role = Auto` (tự chia 4 vai `LR` / `AP` / `LOO` / `DPS`), bật `Auto Quest (Weekly)` và `Auto Boost & Enhance`, sau đó bấm `Start All`.

#### Cơ chế tự động chuẩn bị trước trận ở `v2.8.7`
- **Smart Ultra Prep & Khóa cứng `0 AC`:** Tự rà Inventory và Bank để rút, trang bị Class, đồ Boost và Potion có sẵn (tự enhance thường/Awe, bảo vệ Forge đang gắn). Khi thiếu Potion hoặc Forge đã mở khóa và tài khoản có trên `30,000,000 Gold`, SKADI hiện **một hộp thoại xác nhận chung** (tự bỏ qua nếu AFK): mua thẳng Potion bằng Gold tại Shop `2036` (rút `Gold Voucher` từ Bank trước, khóa cứng **0 AC**, mỗi lượt boss chỉ uống tối đa 1 lần).
- **Tự restock `Scroll of Enrage` (SoE) (`v2.8.7`):** Tự kiểm tra & nạp vào Slot 5 (tự trang bị lại nếu mất sau reconnect). Khi thiếu scroll, tự rút `Scroll of Enrage`, `Zealous Ink`, `Arcane Quill`, `Gold Voucher 500k` từ Bank trước (`0 Gold`); nếu vẫn thiếu và `Gold > 30,000,000`, tự qua `/spellcraft` (Shop `693`) mua đúng số voucher thiếu bằng Gold (**0 AC**) để nạp nhanh lên `>= 120` cuộn. Chống lặp vô hạn và tự tách quest Spellcraft khỏi `QuestSync` khi đang chạy Ultra.
- **Tự thay thế DPS khi thiếu `Chaos Avenger` (CAV):** Ở các boss cần DPS tank (`UltraDage`, `ChampionDrakath`, `UltraTyndarius`), nếu thiếu CAV, SKADI tự chuyển theo thứ tự `Verus DoomKnight → King's Echo → Void Highlord → Legion Revenant` (bỏ qua VHL ở `UltraDage` do `Noxious Decay`).

#### Danh sách 11 Boss Ultra được hỗ trợ

| Boss Ultra | Nhiệm vụ | Sơ lược chiến thuật của SKADI |
| --- | --- | --- |
| `UltraEzrajal` | Daily (`8152`) | Dồn sát thương boss và tự ngừng đánh ngay khi gặp `Counter Attack`. |
| `UltraWarden` | Daily (`8153`) | LOO và LR luân phiên taunt ổn định để giảm sát thương boss. |
| `UltraEngineer` | Daily (`8154`) | Ưu tiên hạ `Defense Drone` và `Attack Drone` trước, tự ngừng khi boss phản đòn. |
| `UltraTyndarius` (Ultra Avatar Tyndarius) | Daily (`8245`) | LR và DPS ưu tiên phá `Ultra Fire Orb` và luân phiên taunt bảo vệ đội hình. |
| `ChampionDrakath` | Weekly (`8300`) | AP và DPS giữ taunt 2 người liên tục qua các mốc máu nguy hiểm (Phase 1 & Phase 2). |
| `UltraDrago` (King Drago) | Weekly (`8397`) | Chia cặp taunt độc lập, ưu tiên dọn `Executioner Dene` và `Bowmaster Algie`. |
| `UltraDage` (Dage the Dark Lord) | Weekly (`8547`) | Tự chạy vào vùng rune an toàn, khóa hồi máu khi dính `Noxious Decay`, ưu tiên DPS `Chaos Avenger` (hoặc fallback). |
| `UltraNulgath` (Nulgath the Archfiend) | Weekly (`8692`) | Đồng bộ taunt theo `Abyss!`, DPS+LR hạ `Overfiend Blade`, AP+LOO giữ debuff Nulgath. |
| `UltraDarkon` (Darkon the Conductor) | Weekly (`8746`) | LR và AP luân phiên taunt; LOO tự tiết chế hồi máu ở giai đoạn giữa trận. |
| `UltraSpeaker` (The First Speaker) | Weekly (`9173`) | Khóa chuẩn bảng 3-taunt (LR, AP, LOO) kết hợp DPS, tự ra/vào vùng an toàn và reset gọn khi wipe. |
| `UltraGramiel` (Gramiel the Graceful) | Weekly (`10301`) | Phá cân bằng 2 `Grace Crystal`, 4 vai luân phiên taunt có bọc lót khi đồng đội gục. |

---

### Bước 7 — Theo dõi `Console`, `Squad Monitor` & cập nhật SKADI

<p>
  <img src="docs/images/skadi/step-08-console.png" width="320" alt="Khung Console theo dõi log và thanh trạng thái SKADI" />
</p>

1. Khung `Console` ở góc dưới cánh phải mặc định gộp log toàn đội (`All`):
   - Bấm vào tên 1 tài khoản trong `SQUAD` để chỉ xem log của acc đó; bấm lại `All` để hiện gộp cả đội.
   - Bấm biểu tượng **thư mục** để mở log lưu cục bộ (`~/Library/Application Support/MacSkua/raw_tcp_logs/`).
   - Bấm biểu tượng **thùng rác** để xóa nhanh màn hình log hiện tại.
   - Thanh trạng thái dưới cùng báo nhanh chế độ đang chạy và server mục tiêu.
2. Mở `Squad Monitor` trong MacSkua để xem bảng tổng quan của cả tab chính lẫn đội SKADI (map/cell, HP, số lần chết, rớt mạng).
3. Khi có bản SKADI mới, bấm thông báo ở góc phải thanh trạng thái MacSkua hoặc chọn `Check for SKADI Updates...` để cập nhật 1 chạm. SKADI `v2.8.6+` tích hợp sẵn các nâng cấp bảo mật toàn diện.

---
---

<a id="english"></a>
## English

SKADI Assistant is an independent partner module bundled inside official MacSkua releases (`MacSkua v2.7.1 × SKADI v2.8.7`). It runs up to 7 companion accounts over Raw-TCP at 0% GPU right beside the main MacSkua window, engineered for 8 GB RAM Macs.

### Step 1 — Open SKADI & Use Toolbar Dock Controls

<p>
  <img src="docs/images/skadi/step-01-toolbar-dock.png" width="760" alt="SKADI toolbar button and dock controls" />
</p>

1. Click `SKADI` on the toolbar (or press `Cmd + Shift + R`) to toggle the two side panels around the game viewport:
   - **Left Wing:** Mode switcher (`Bot` / `Assistant`), server, Leader, Ultra Boss settings, Class & Skill, combat/loot options, and `BOT PROGRESS`.
   - **Right Wing:** Up to 7 companion accounts (`SQUAD`) on top and the live `Console` log panel below.
2. Use the buttons right next to `SKADI` to customize your workspace:
   - `◀` / `▶`: Collapse or expand the left or right wing independently.
   - `⧉` / `⊟`: Detach SKADI into a floating window (`Pop-out`) or dock it back (`Re-dock`).
3. Global MacSkua controls sit on the same bar: `Start All`, `Stop All`, `Load All`, `Abyssal`, `LagKiller`, `NoFX`, `Hide`, `Same Room`.

---

### Step 2 — Add Accounts to Your Squad (`SQUAD`)

<p>
  <img src="docs/images/skadi/step-02-add-account.png" width="320" alt="Adding an account to the SKADI squad" />
</p>

1. Click `+ Add` at the top right of the `SQUAD` panel to open the account picker.
2. Select a saved account from `Manager` in the dropdown and click `Add`.
   - Click the user-edit icon on the far right to type credentials manually.
   - Accounts currently open in main MacSkua tabs are hidden automatically to prevent duplicate logins.
   - Your squad roster is saved across restarts.

---

### Step 3 — Check Squad Status & Per-Account Quick Menu (`...`)

<p>
  <img src="docs/images/skadi/step-03-squad-roles.png" width="310" alt="Four SKADI squad slots with role badges" />
  &nbsp;&nbsp;
  <img src="docs/images/skadi/step-04-slot-menu.png" width="300" alt="Per-account quick menu in SKADI" />
</p>

1. Each row shows the slot index (`01`–`07`), account label, role badge (`LR` / `AP` / `LOO` / `DPS`), map, HP bar, individual Play/Stop button (`▶` / `■`), and the `...` menu button.
2. **Left vertical status bar colors:**
   - **Green:** Running a `Bot (.cs/.gbot)` script.
   - **Blue:** Online and idle.
   - **Purple:** Active in `Assistant` mode (`Follow` / `Leech` / `Ultra`).
3. Click `...` (or right-click) any slot for quick per-account actions:
   - `Role`: Assign general role (`Auto` / `DPS` / `Heal` / `Leech`).
   - `Ultra Role`: Pin an Ultra role (`Auto` / `LR` / `AP` / `LOO` / `DPS`).
   - `Equip Class` / `Skill Set`: Override class and skill preset for that account.
   - `Goto Leader now`: Immediately jump to the Leader.
   - `View slot log`: Filter the `Console` to show only this account.
   - `Remove from squad`: Remove the slot from the roster.

---

### Step 4 — Run a Shared Script in `Bot (.cs/.gbot)` Mode

<p>
  <img src="docs/images/skadi/step-05-bot-mode.png" width="280" alt="SKADI Bot mode panel and BOT PROGRESS tracker" />
</p>

1. Under `MODE`, select `Bot (.cs/.gbot)`.
2. Choose a `Server` (keep `Auto (Launcher)` to follow the active tab's server, or click `↻` to refresh).
3. Click `Load Script` to pick a `.cs` (Skua) or `.gbot` (Grimoire) script.
4. For `.cs` scripts with options, click `Opt` to configure shared settings once for the entire squad.
5. *(Optional)* Pin a `Class` or `Skill` preset under `CLASS & SKILL`.
6. Click `Start All` (top left) or `Run` to launch the squad. Click `Disconnect` to stop and disconnect all slots.
7. Monitor live progress under `BOT PROGRESS`: `RUN` / `IDLE` / `ALERT` counters, `Uptime`, `Deaths`, `DC`, and active `Target`.

---

### Step 5 — Companion Play in `Assistant` Mode (`Follow` / `Leech`)

<p>
  <img src="docs/images/skadi/step-06-assistant-follow.png" width="560" alt="SKADI Assistant Follow panel and combat/loot options" />
</p>

1. Under `MODE`, select `Assistant`.
2. Pick `Server` and `Leader` (choose your active MacSkua tab; click the button beside it to refresh).
3. Select `Follow` (actively assists in combat, healing, and skills) or `Leech` (safe passive follow).
4. Configure optional panels below:
   - `CLASS & SKILL`: Lock a preferred class and skill preset (with quick search).
   - `FOLLOW & COMBAT`: `Copy Walk`, `Anti-Cnt`, `Passive`, `SmartHeal` + `Heal` threshold slider, `AlwaysGoto`, `LeaderChat`, `Relogin`, `CBO Class`, `Auto Class`, `Boost Gear`, and `Park` (`Stay` / `Whitemap` / `House`).
   - `LOOT & QUEST`: `Quest Sync (.acc / .turnin)` (multi-stack turn-in support), `AC Drops` / `All Drops`, and comma-separated `Drop Whitelist` / `Drop Blacklist`.
5. Click `Start All` to begin.

---

### Step 6 — Automated Ultra Bosses (`Assistant → Ultra` & `ALL` Mode)

<p>
  <img src="docs/images/skadi/step-07-ultra-all.png" width="560" alt="SKADI Assistant Ultra panel and Boss ALL selector" />
</p>

1. Under `MODE`, select `Assistant` → click the `Ultra` tab.
2. Set `Leader`:
   - Leave `(None)` (or pick one of the SKADI slots) for a self-coordinated 4-account SKADI-only squad in your chosen private `Room` (default `9999`).
   - Or select an external MacSkua tab if you play one role manually.
3. Choose `Boss`:
   - Select **`ALL`** to scan all 4 Daily Ultras and 7 Weekly Ultras across the squad, automatically queue every incomplete boss in **Daily → Weekly** order, and advance boss-to-boss until finished (with an optional prompt to replay all 7 Weeklies when everything is already complete).
   - Or pick any specific boss from the 11 supported Ultras.
4. Keep `Role = Auto` (assigns `LR` / `AP` / `LOO` / `DPS`), enable `Auto Quest (Weekly)` and `Auto Boost & Enhance`, then click `Start All`.

#### Automated Pre-Fight Systems in `v2.8.7`
- **Smart Ultra Prep & Strict `0 AC` Guard:** Scans Inventory and Bank to withdraw and equip matching Class, Boost Gear, and Potions (auto-applying standard/Awe enhancements while preserving existing Forge enhancements). When potions or unlocked Forge enhancements are missing and `Gold > 30,000,000`, SKADI opens **one consolidated confirmation dialog** (auto-skips if AFK) to buy potions directly with Gold at Shop `2036` (withdrawing Bank `Gold Voucher` items first, strict **0-AC guard**, consumed at most once per boss prep).
- **Automatic `Scroll of Enrage` (SoE) Restock (`v2.8.7`):** Equips `Scroll of Enrage` into Slot 5 (and re-equips automatically after reconnects). Withdraws owned `Scroll of Enrage`, `Zealous Ink`, `Arcane Quill`, and `Gold Voucher 500k` from Bank first (`0 Gold`); if still short and `Gold > 30,000,000`, travels to `/spellcraft` (Shop `693`) to buy only the deficit vouchers with Gold (**0 AC**) and restock up to `>= 120` scrolls. Prevents infinite retry loops and excludes internal Spellcraft quests from Ultra `QuestSync`.
- **Automatic DPS Fallback When `Chaos Avenger` (CAV) Is Missing:** On tank-DPS encounters (`UltraDage`, `ChampionDrakath`, `UltraTyndarius`), falls back through `Verus DoomKnight → King's Echo → Void Highlord → Legion Revenant` (excluding VHL on `UltraDage` due to `Noxious Decay`).

#### Supported Ultra Bosses (11)

| Ultra Boss | Quest | High-Level Strategy |
| --- | --- | --- |
| `UltraEzrajal` | Daily (`8152`) | Focuses damage on the boss and pauses automatically during `Counter Attack`. |
| `UltraWarden` | Daily (`8153`) | LOO and LR alternate taunts steadily to control incoming damage. |
| `UltraEngineer` | Daily (`8154`) | Clears `Defense Drone` and `Attack Drone` first while pausing on counters. |
| `UltraTyndarius` (Ultra Avatar Tyndarius) | Daily (`8245`) | LR and DPS clear `Ultra Fire Orb` adds and alternate taunts. |
| `ChampionDrakath` | Weekly (`8300`) | AP and DPS coordinate continuous 2-man taunts across Phase 1 & Phase 2 milestones. |
| `UltraDrago` (King Drago) | Weekly (`8397`) | Uses dual taunt pairs, clearing `Executioner Dene` and `Bowmaster Algie` first. |
| `UltraDage` (Dage the Dark Lord) | Weekly (`8547`) | Moves to safe rune zones, suppresses healing during `Noxious Decay`, and prefers `Chaos Avenger` (or safe fallback). |
| `UltraNulgath` (Nulgath the Archfiend) | Weekly (`8692`) | Coordinates taunts on `Abyss!`, with DPS+LR burning `Overfiend Blade` while AP+LOO debuff Nulgath. |
| `UltraDarkon` (Darkon the Conductor) | Weekly (`8746`) | LR and AP alternate taunts while LOO paces healing during the mid-fight danger window. |
| `UltraSpeaker` (The First Speaker) | Weekly (`9173`) | Uses the verified 3-taunt rotation (LR, AP, LOO) + DPS with safe-zone positioning and clean wipe resets. |
| `UltraGramiel` (Gramiel the Graceful) | Weekly (`10301`) | Balances and clears both `Grace Crystal` adds with 4-role taunt rotation and dead-partner backup taunting. |

---

### Step 7 — Monitor `Console`, `Squad Monitor` & Update SKADI

<p>
  <img src="docs/images/skadi/step-08-console.png" width="320" alt="SKADI Console panel and status footer" />
</p>

1. The bottom-right `Console` shows combined squad logs (`All`) by default:
   - Click any slot in `SQUAD` to filter logs to that account; click `All` to return to the combined view.
   - Click the **folder** icon to open local session logs (`~/Library/Application Support/MacSkua/raw_tcp_logs/`).
   - Click the **trash** icon to clear the console view.
   - The bottom bar displays the active mode and target server at a glance.
2. Open `Squad Monitor` in MacSkua to inspect map/cell, HP, Bot/Assistant status, deaths, and disconnects across both main tabs and SKADI slots.
3. Click the status-bar update badge or run `Check for SKADI Updates...` anytime for 1-click updates. SKADI `v2.8.6+` includes comprehensive security hardening.

---

Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo.
© 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
