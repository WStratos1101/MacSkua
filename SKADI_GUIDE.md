<!--
  copyright: © 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
  rights_holder: Wstratos & Nguyen Gia Bao (NGB)
  scope: SKADI Assistant v2.3 User Guide (original IP)
-->

# Hướng dẫn sử dụng SKADI v2.3 (SKADI User Guide)

> [Tiếng Việt](#tiếng-việt) | [English](#english)

---

<a id="tiếng-việt"></a>
## Tiếng Việt

SKADI v2.3 cho phép chạy tối đa 7 tài khoản đồng hành siêu nhẹ (không tốn GPU) ngay cạnh cửa sổ MacSkua chính. Từ bản 2.3, SKADI tách rõ hai chế độ độc lập là `Bot (.cs)` và `Assistant` để tránh xung đột thao tác.

### 1. Mở SKADI và thêm tài khoản
1. Mở tài khoản chính trên cửa sổ MacSkua (nếu cần điều khiển/quan sát).
2. Bấm biểu tượng SKADI trên thanh công cụ (hoặc nhấn `Cmd + Shift + R`) để mở bảng điều khiển bên cạnh.
3. Chọn máy chủ (`Server`), sau đó chọn tài khoản từ danh sách (được lấy từ `Manager`) và bấm `+ Add`.
   - Lưu ý: Tài khoản đang mở trên cửa sổ MacSkua chính sẽ tự động được ẩn khỏi danh sách để tránh đăng nhập trùng.

### 2. Chế độ Bot (.cs) — Chạy kịch bản theo đội hình
Dùng khi bạn muốn cả đội chạy chung một file script `.cs` (farm theo nhóm hoặc đánh boss Ultra):
1. Chuyển thanh gạt trên cùng sang `Bot (.cs)`.
2. Chọn file script `.cs` trực tiếp trên SKADI, hoặc bấm `Load All` trên thanh công cụ chính của MacSkua để nạp chung cho cả cửa sổ chính lẫn SKADI.
3. Bấm `Start All` (trên thanh công cụ chính hoặc trên SKADI) để khởi chạy đồng loạt; bấm `Stop All` để dừng toàn bộ.
   - Nếu script có bảng tùy chọn cấu hình, cửa sổ chính sẽ hiện bảng chọn một lần và tự đồng bộ cho các tài khoản SKADI.

### 3. Chế độ Assistant — Đi theo hỗ trợ đội trưởng
Dùng khi bạn tự điều khiển nhân vật chính (Leader) và muốn các tài khoản phụ tự động đi theo:
1. Chuyển thanh gạt trên cùng sang `Assistant`.
2. Chọn tên đội trưởng ở mục `Leader` (có thể chọn nhanh tài khoản đang mở trên cửa sổ chính).
3. Chọn 1 trong 2 kiểu đồng hành:
   - `Follow`: Tự động đi theo đội trưởng sang map/cell và chủ động hỗ trợ đánh quái / hồi máu / dùng kỹ năng.
   - `Leech`: Đi theo đội trưởng ở trạng thái an toàn, hạn chế can thiệp mục tiêu.
4. Bấm `Start All` để bắt đầu đồng hành.

#### Tùy chỉnh mở rộng (`See more`) và menu từng tài khoản
- Bấm `▾ See more` để mở phần cài đặt nhanh ngay trong bảng SKADI (chọn cách di chuyển theo đội trưởng, ngưỡng hồi máu, né đòn phản công, tự động nhận/trả nhiệm vụ và lọc vật phẩm rơi). Bấm `▴ See less` để thu gọn.
- Bấm nút `•••` (hoặc chuột phải) trên từng tài khoản trong danh sách để chỉnh vai trò (`Auto` / `DPS` / `Heal` / `Leech`) hoặc class riêng cho tài khoản đó.

### 4. Lưu ý nhanh
- Không thể chạy đồng thời `Bot (.cs)` và `Assistant` trên cùng một tài khoản; khi bạn chạy `Start All` với script từ cửa sổ chính, chế độ `Assistant` sẽ tự tạm dừng an toàn.
- Khung `Log` phía dưới cho phép lọc xem toàn bộ đội hình (`All`) hoặc từng tài khoản riêng, đồng thời lưu file log cục bộ tại `~/Library/Application Support/MacSkua/raw_tcp_logs/`.

---

<a id="english"></a>
## English

SKADI v2.3 runs up to 7 lightweight companion accounts (0% GPU) alongside your main MacSkua window. Starting in v2.3, SKADI separates automation into two independent modes: `Bot (.cs)` and `Assistant`.

### 1. Opening SKADI & Adding Accounts
1. Log into your main account in the MacSkua window (if needed).
2. Click the SKADI icon on the toolbar (or press `Cmd + Shift + R`).
3. Pick your `Server`, select accounts from the picker (populated from `Manager`), and click `+ Add`.
   - Accounts currently active in the main MacSkua launcher are automatically excluded to prevent duplicate logins.

### 2. Bot (.cs) Mode — Coordinated Script Execution
Use this mode to run a shared `.cs` script across your party (army farming or Ultra bosses):
1. Switch the top toggle to `Bot (.cs)`.
2. Pick a `.cs` script inside SKADI, or use `Load All` on the main MacSkua toolbar to load it across both the main tab and SKADI.
3. Click `Start All` to launch together and `Stop All` to halt the squad.
   - When a script has configuration options, the main tab prompts once and shares your saved choices with SKADI automatically.

### 3. Assistant Mode — Leader Following & Support
Use this mode when you play manually on your Leader account and want companions to follow automatically:
1. Switch the top toggle to `Assistant`.
2. Select your `Leader` (active launcher accounts appear automatically).
3. Choose a companion style:
   - `Follow`: Follows the Leader across maps/cells and actively assists with combat, healing, and skills.
   - `Leech`: Follows the Leader passively with minimal interference.
4. Click `Start All` to begin.

#### Extra Options (`See more`) & Per-Account Controls
- Click `▾ See more` to expand inline options (movement sync, heal threshold, anti-counter handling, quest sync, and drop filtering); click `▴ See less` to collapse.
- Click `•••` (or right-click) any account in the squad roster to assign an individual role (`Auto` / `DPS` / `Heal` / `Leech`) or preferred class.

### 4. Quick Notes
- `Bot (.cs)` and `Assistant` are mutually exclusive to prevent control conflicts; launching a script from the main window automatically pauses `Assistant` until the script finishes.
- The bottom `Log` panel supports filtering by account or viewing the whole squad, with local logs saved under `~/Library/Application Support/MacSkua/raw_tcp_logs/`.

---

© 2026 Wstratos & Nguyen Gia Bao (NGB). All rights reserved.
