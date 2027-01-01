<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao
  scope: SKADI Assistant v2.8.0 User Guide (original IP)
-->

# Hướng dẫn sử dụng SKADI Assistant v2.8.0

> [Tiếng Việt](#tiếng-việt) | [English](#english)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

SKADI Assistant là mô-đun đối tác độc lập đi kèm sẵn trong các bản phát hành chính thức của MacSkua (theo mô hình MacSkua x SKADI Assistant). SKADI giúp chạy song song tối đa 7 tài khoản đồng hành ở mức 0% GPU ngay bên trong cửa sổ MacSkua.

### Giới thiệu các chức năng chính
- Quản lý đội hình tối đa 7 tài khoản: tự lưu danh sách đội hình cho lần mở sau, theo dõi nhanh trạng thái online, map, thanh HP, class/vai trò và log riêng của từng tài khoản.
- Chạy kịch bản chung (`Bot`): hỗ trợ cả file `.cs` (Skua) lẫn `.gbot` (Grimoire), đồng bộ tùy chọn script cho cả đội.
- Chế độ đồng hành (`Assistant`): gồm 3 kiểu `Follow` (đi theo và hỗ trợ đánh/hồi máu), `Leech` (đi theo an toàn), và `Ultra` (hỗ trợ toàn bộ 11 boss Daily & Weekly Ultra hiện tại).
- Tùy chỉnh nhanh Class & Skill: ghi đè class chung hoặc theo từng tài khoản, chọn bộ skill phù hợp và bật tùy chọn tự chọn class / trang bị boost.
- Hỗ trợ sinh tồn & tiện ích: tự hồi máu theo ngưỡng tùy chỉnh, né đòn phản công, tự đăng nhập lại khi rớt mạng, đồng bộ quest với Leader và lọc vật phẩm rơi (AC, Whitelist, Blacklist).
- Theo dõi tập trung & cập nhật riêng: hiển thị thông số trực tiếp trên `Squad Monitor` và có thể cập nhật SKADI độc lập ngay trong menu của MacSkua.

### 1. Giao diện SKADI trong MacSkua
Bấm nút `SKADI` trên thanh công cụ (hoặc nhấn `Cmd + Shift + R`) để mở/ẩn 2 bảng điều khiển hai bên màn hình game:
- Cánh trái (Settings): chọn chế độ `Bot (.cs/.gbot)` hoặc `Assistant`, máy chủ, Leader, Class & Skill và các tùy chọn hỗ trợ.
- Cánh phải (Squad & Console): quản lý danh sách tối đa 7 tài khoản (`SQUAD`), xem thanh HP, trạng thái từng acc ở trên và khung `Console` theo dõi log ở dưới (có thanh kéo chỉnh độ cao).

### 2. Thêm và quản lý tài khoản
1. Bấm nút `+ Add` ở góc phải trên cùng của bảng `SQUAD`.
2. Chọn tài khoản đã lưu từ `Manager` rồi bấm `Add` (hoặc bấm biểu tượng sửa tài khoản để nhập tay username/password).
   - Tài khoản đang mở trên tab chính của MacSkua sẽ được ẩn để tránh đăng nhập trùng.
   - Danh sách đội hình sẽ được giữ lại cho các lần mở sau.
3. Bấm nút `...` (hoặc chuột phải) trên từng tài khoản trong danh sách để mở menu nhanh:
   - Đổi vai trò (`Auto` / `DPS` / `Heal` / `Leech`) hoặc `Ultra Role` (`Auto` / `LR` / `AP` / `LOO` / `DPS`).
   - Chọn `Equip Class` và `Skill Set` riêng cho tài khoản đó.
   - `Goto Leader now`, `View slot log` hoặc `Remove from squad`.

### 3. Chọn máy chủ (`Server`)
- Mặc định chọn `Auto`: tự theo máy chủ của tab chính đang mở trong MacSkua.
- Hoặc chọn trực tiếp một máy chủ cố định trong danh sách và bấm nút làm mới khi cần cập nhật số lượng người chơi.

### 4. Chế độ `Bot (.cs/.gbot)`
Dùng khi muốn cả đội SKADI chạy chung một kịch bản:
1. Ở mục `MODE`, chọn `Bot (.cs/.gbot)`.
2. Bấm `Load Script` để chọn file `.cs` hoặc `.gbot` (hoặc bấm `Load All` trên thanh công cụ chính của MacSkua).
3. Nếu file `.cs` có bảng tùy chọn, bấm `Opt` để thiết lập dùng chung cho toàn đội.
4. Bấm `Start All` ở góc trên cánh trái (hoặc nút `Run`) để khởi chạy đồng loạt. Bấm `Disconnect` khi muốn ngắt toàn bộ kết nối, hoặc dùng nút Play/Stop trên từng dòng để điều khiển lẻ từng tài khoản.

### 5. Chế độ `Assistant` (`Follow` / `Leech` / `Ultra`)
Dùng khi bạn tự chơi trên một tài khoản chính (`Leader`) hoặc đánh boss Ultra theo đội hình:
1. Ở mục `MODE`, chọn `Assistant`.
2. Chọn `Leader` (có thể chọn tài khoản đang mở ở tab chính của MacSkua hoặc bấm nút làm mới danh sách).
3. Chọn một trong 3 kiểu đồng hành:
   - `Follow`: đi theo Leader sang map/cell và chủ động hỗ trợ đánh quái, hồi máu, dùng kỹ năng.
   - `Leech`: đi theo Leader ở trạng thái an toàn, hạn chế đánh quái.
   - `Ultra`: chọn `Boss`, số phòng (`Room`), vai trò (`Role`) và bật/tắt `Auto Quest (Weekly)`. Chế độ này tự khóa các tùy chọn dễ xung đột để đội hình vận hành đồng nhất, tự chuẩn bị `Scroll of Enrage` cho các vai trò cần taunt, tự đổi class và nhận quest khi đủ điều kiện.
4. Bấm `Start All` để bắt đầu.

### 6. Danh sách 11 boss Ultra được hỗ trợ và cách đánh tổng quan

| Boss Ultra | Nhiệm vụ | Sơ lược cách đánh của SKADI |
| --- | --- | --- |
| `UltraSpeaker` (The First Speaker) | Weekly (`9173`) | Phân 4 vai (LR, AP, LOO, DPS), đọc nhịp của boss để luân phiên taunt bằng Scroll of Enrage, tự di chuyển ra/vào vùng an toàn và tự reset khi cả đội wipe. |
| `UltraEzrajal` | Daily (`8152`) | Tập trung sát thương và tự tạm dừng đánh ngay khi boss chuẩn bị phản đòn để tránh tự sát cả đội. |
| `UltraWarden` | Daily (`8153`) | LOO và LR luân phiên giữ taunt đều đặn để kiểm soát sát thương của boss. |
| `UltraEngineer` | Daily (`8154`) | Ưu tiên hạ `Defense Drone` và `Attack Drone` trước khi đánh boss, đồng thời tự tạm dừng khi gặp phản đòn. |
| `UltraTyndarius` (Ultra Avatar Tyndarius) | Daily (`8245`) | LR và DPS ưu tiên phá `Ultra Fire Orb` và luân phiên taunt để bảo vệ đội hình. |
| `UltraDrago` (King Drago) | Weekly (`8397`) | Ưu tiên dọn hai quái phụ (`Executioner Dene`, `Bowmaster Algie`), trong khi LR và AP luân phiên giữ taunt. |
| `UltraNulgath` (Nulgath the Archfiend) | Weekly (`8692`) | Ưu tiên hạ `Overfiend Blade`, đồng thời LR và AP luân phiên taunt để giảm áp lực sát thương. |
| `UltraDage` (Dage the Dark Lord) | Weekly (`8547`) | Tự di chuyển vào vùng rune an toàn, tạm ngưng hồi máu khi dính hiệu ứng cấm hồi (`Noxious Decay`) và ưu tiên đội hình sát thương mạnh (mặc định DPS gợi ý `Chaos Avenger`). |
| `UltraDarkon` (Darkon the Conductor) | Weekly (`8746`) | LR và AP luân phiên taunt, đồng thời LOO tự tiết chế hồi máu thường ở giai đoạn giữa trận để hạn chế rủi ro. |
| `ChampionDrakath` | Weekly (`8300`) | AP và DPS thay phiên nhau taunt đúng các mốc máu nguy hiểm của boss (18M, 16M, 14M, 12M, 8M, 6M, 4M). |
| `UltraGramiel` (Gramiel the Graceful) | Weekly (`10301`) | Ưu tiên phá `Grace Crystal` và để cả 4 vai trò (LR, AP, LOO, DPS) luân phiên giữ taunt đều đặn. |

#### Tùy chỉnh mở rộng ở cánh trái (chế độ `Assistant`)
- `CLASS & SKILL`: chọn `Class` muốn cố định và bộ `Skill` tương ứng (có ô tìm kiếm nhanh).
- `FOLLOW & COMBAT`:
  - `Copy Walk`: di chuyển theo vị trí của Leader.
  - `Passive`: hạn chế tự tấn công khi không cần thiết.
  - `AlwaysGoto`: tự đuổi theo khi lệch map/phòng với Leader.
  - `Relogin`: tự đăng nhập lại khi mất kết nối.
  - `Anti-Cnt`: tự ngừng đánh khi quái chuẩn bị phản đòn.
  - `SmartHeal` & thanh trượt `Heal`: tự hồi máu khi HP xuống dưới ngưỡng.
  - `LeaderChat`: nhận lệnh điều khiển qua chat của Leader.
  - `CBO Class` / `Auto Class` / `Boost Gear`: tùy chọn tự chọn class và trang bị boost.
  - `Park`: chọn chỗ đứng chờ khi không theo sát Leader (`Stay` / `Whitemap` / `House`).
- `LOOT & QUEST`:
  - `Quest Sync (.acc / .turnin)`: tự nhận và trả quest theo Leader.
  - `AC Drops` / `All Drops`: tự nhặt đồ AC hoặc toàn bộ vật phẩm rơi.
  - `Drop Whitelist` / `Drop Blacklist`: lọc tên vật phẩm muốn nhặt hoặc bỏ qua (ngăn cách bằng dấu phẩy).

### 7. Theo dõi Log và `Squad Monitor`
- Khung `Console` ở cánh phải mặc định hiển thị gộp toàn đội (`All`). Bấm vào một tài khoản trong danh sách để lọc riêng log của tài khoản đó, hoặc bấm `All` để xem lại tất cả.
- Bấm biểu tượng thư mục để mở thư mục lưu log cục bộ (`~/Library/Application Support/MacSkua/raw_tcp_logs/`).
- Có thể mở `Squad Monitor` trong MacSkua để theo dõi bảng tổng quan gồm map/cell, HP, trạng thái chạy script/Assistant, số lần chết/rớt mạng và lịch sử sự kiện của cả tab chính lẫn các tài khoản SKADI.

### 8. Cập nhật SKADI
- Khi có phiên bản mới, MacSkua sẽ hiện thông báo gọn ở góc phải thanh trạng thái.
- Bạn cũng có thể bấm thủ công `Check for SKADI Updates...` trong menu của MacSkua để tải và cài bản cập nhật mới nhất mà không cần cài lại toàn bộ ứng dụng.

### 9. Lưu ý sử dụng
- Hai chế độ `Bot` và `Assistant` tách biệt nhau để tránh xung đột điều khiển.
- Nên kiểm tra đúng `Server`, `Leader` và `Boss` trước khi bấm `Start All`.
- Bản quyền SKADI Assistant thuộc về Wstratos và Nguyễn Gia Bảo. Xem chi tiết tại `LICENSE-SKADI` và `COPYRIGHT.md`.

---

<a id="english"></a>
## English

SKADI Assistant is an independent partner module bundled inside official MacSkua releases (MacSkua x SKADI Assistant). It lets you run up to 7 companion accounts at 0% GPU directly inside the MacSkua window.

### Key Features
- Manage up to 7 companion accounts: saves your squad roster across restarts and shows live online status, map, HP bar, class/role badge, and per-account logs.
- Shared script mode (`Bot`): runs both `.cs` (Skua) and `.gbot` (Grimoire) scripts with shared option settings across the squad.
- Companion mode (`Assistant`): offers `Follow` (follows and assists in combat/healing), `Leech` (safe passive follow), and `Ultra` (supports all 11 Daily & Weekly Ultra bosses).
- Class & Skill controls: set global or per-account class and skill presets, plus optional auto-class and boost gear selection.
- Survival & convenience: smart healing threshold, anti-counter protection, auto-relogin, Leader quest sync, and drop filtering (AC, Whitelist, Blacklist).
- Unified monitoring & standalone updates: reports live squad stats in `Squad Monitor` and updates independently from MacSkua's menu.

### 1. Layout inside MacSkua
Click `SKADI` on the toolbar (or press `Cmd + Shift + R`) to toggle the two side panels around the game view:
- Left wing (Settings): switch between `Bot (.cs/.gbot)` and `Assistant`, choose server, Leader, Class & Skill, and companion options.
- Right wing (Squad & Console): manage up to 7 accounts (`SQUAD`) with HP bars and status on top, and the resizable `Console` log panel below.

### 2. Adding & Managing Accounts
1. Click `+ Add` at the top right of the `SQUAD` header.
2. Pick a saved account from `Manager` and click `Add` (or click the edit icon to type a username/password manually).
   - Accounts currently open in MacSkua launcher tabs are hidden to avoid duplicate logins.
   - Your squad roster is saved automatically for future launches.
3. Click `...` (or right-click) any account row to open its quick menu:
   - Change `Role` (`Auto` / `DPS` / `Heal` / `Leech`) or `Ultra Role` (`Auto` / `LR` / `AP` / `LOO` / `DPS`).
   - Override `Equip Class` or `Skill Set` for that account.
   - `Goto Leader now`, `View slot log`, or `Remove from squad`.

### 3. Selecting a Server
- Leave `Server` on `Auto` to automatically match the active MacSkua tab's server.
- Or choose a specific server from the dropdown and click the refresh button to update player counts.

### 4. `Bot (.cs/.gbot)` Mode
Use this mode when running a shared script across your SKADI squad:
1. Select `Bot (.cs/.gbot)` under `MODE`.
2. Click `Load Script` to pick a `.cs` or `.gbot` file (or click `Load All` on the main MacSkua toolbar).
3. For `.cs` scripts with options, click `Opt` to configure shared settings once.
4. Click `Start All` at the top left (or `Run`) to start the squad. Click `Disconnect` to disconnect all accounts, or use the Play/Stop button on each row for individual control.

### 5. `Assistant` Mode (`Follow` / `Leech` / `Ultra`)
Use this mode when playing manually on a `Leader` account or clearing Ultra bosses:
1. Select `Assistant` under `MODE`.
2. Choose a `Leader` (open MacSkua tabs appear automatically; click refresh if needed).
3. Pick a preset:
   - `Follow`: follows the Leader across maps/cells and actively supports with combat, healing, and skills.
   - `Leech`: follows the Leader safely with minimal combat interference.
   - `Ultra`: pick `Boss`, `Room`, `Role`, and toggle `Auto Quest (Weekly)`. Conflicting follow options are locked automatically, `Scroll of Enrage` is prepared for taunt roles, and quests/classes are handled automatically.
4. Click `Start All` to begin.

### 6. Supported Ultra Bosses (11) & High-Level Strategy

| Ultra Boss | Quest | High-Level Strategy |
| --- | --- | --- |
| `UltraSpeaker` (The First Speaker) | Weekly (`9173`) | Assigns 4 roles (LR, AP, LOO, DPS), follows the boss rhythm to rotate Scroll of Enrage taunts, steps in/out of safe zones, and resets cleanly on a party wipe. |
| `UltraEzrajal` | Daily (`8152`) | Focuses damage on the boss and pauses attacks automatically when the boss prepares a counter-attack. |
| `UltraWarden` | Daily (`8153`) | LOO and LR alternate taunts to keep incoming boss damage under control. |
| `UltraEngineer` | Daily (`8154`) | Prioritizes `Defense Drone` and `Attack Drone` before attacking the boss, while pausing on counter-attacks. |
| `UltraTyndarius` (Ultra Avatar Tyndarius) | Daily (`8245`) | LR and DPS prioritize `Ultra Fire Orb` and alternate taunts to protect the squad. |
| `UltraDrago` (King Drago) | Weekly (`8397`) | Prioritizes the two adds (`Executioner Dene`, `Bowmaster Algie`) while LR and AP alternate taunts. |
| `UltraNulgath` (Nulgath the Archfiend) | Weekly (`8692`) | Prioritizes `Overfiend Blade` while LR and AP rotate taunts to reduce pressure. |
| `UltraDage` (Dage the Dark Lord) | Weekly (`8547`) | Moves to glowing safe rune zones, suppresses healing during `Noxious Decay`, and defaults DPS suggestion to `Chaos Avenger`. |
| `UltraDarkon` (Darkon the Conductor) | Weekly (`8746`) | LR and AP rotate taunts while LOO holds back non-emergency heals during the mid-fight danger window. |
| `ChampionDrakath` | Weekly (`8300`) | AP and DPS alternate taunts across the boss's critical HP milestones (18M, 16M, 14M, 12M, 8M, 6M, 4M). |
| `UltraGramiel` (Gramiel the Graceful) | Weekly (`10301`) | Prioritizes `Grace Crystal` while all 4 roles (LR, AP, LOO, DPS) rotate taunts steadily. |

#### Extra Options on the Left Wing (`Assistant` Mode)
- `CLASS & SKILL`: lock a preferred `Class` and matching `Skill` preset (with quick search).
- `FOLLOW & COMBAT`:
  - `Copy Walk`: mirror the Leader's movement.
  - `Passive`: limit automatic attacking.
  - `AlwaysGoto`: catch up automatically if separated from the Leader.
  - `Relogin`: reconnect automatically after disconnects.
  - `Anti-Cnt`: pause attacks during enemy counter-attacks.
  - `SmartHeal` & `Heal` slider: heal automatically below your chosen HP threshold.
  - `LeaderChat`: follow chat commands sent by the Leader.
  - `CBO Class` / `Auto Class` / `Boost Gear`: optional automatic class and boost gear selection.
  - `Park`: idle location when not actively following (`Stay` / `Whitemap` / `House`).
- `LOOT & QUEST`:
  - `Quest Sync (.acc / .turnin)`: accept and complete quests alongside the Leader.
  - `AC Drops` / `All Drops`: pick up AC items or all drops automatically.
  - `Drop Whitelist` / `Drop Blacklist`: filter item names separated by commas.

### 7. Console Logs & `Squad Monitor`
- The right-wing `Console` defaults to combined output (`All`). Click any account row to view only its logs, or click `All` to return to the squad view.
- Click the folder icon to open local session logs (`~/Library/Application Support/MacSkua/raw_tcp_logs/`).
- Open `Squad Monitor` in MacSkua to inspect map/cell, HP, active script/Assistant mode, death/disconnect counts, and recent events for both launcher tabs and SKADI accounts.

### 8. Updating SKADI
- When a newer version is available, MacSkua shows a subtle badge on the right side of the status bar.
- You can also run `Check for SKADI Updates...` from the MacSkua menu anytime to update SKADI without reinstalling the full app.

### 9. Quick Notes
- `Bot` and `Assistant` are kept separate to prevent conflicting actions.
- Double-check your `Server`, `Leader`, and `Boss` before clicking `Start All`.
- SKADI Assistant is owned by Wstratos and Nguyen Gia Bao. See `LICENSE-SKADI` and `COPYRIGHT.md` for full terms.

---

Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo.
© 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
