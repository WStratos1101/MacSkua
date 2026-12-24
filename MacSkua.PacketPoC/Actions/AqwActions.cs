// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using MacSkua.PacketPoC.Protocol;
using MacSkua.PacketPoC.State;

namespace MacSkua.PacketPoC.Actions;

public sealed class AqwActions
{
    private readonly SmartFoxClient _client;
    private readonly GameState _state;
    private int _actionCounter;
    private int _equippedConsumableItemId;
    private DateTimeOffset _lastGcdUtc = DateTimeOffset.MinValue;

    public AqwActions(SmartFoxClient client, GameState state)
    {
        _client = client;
        _state = state;
    }

    public async Task JoinMapAsync(string mapWithRoom, string cell = "Enter", string pad = "Spawn", CancellationToken ct = default)
    {
        int roomId;
        string user;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            user = _state.Username;
        }

        string packet = $"%xt%zm%cmd%{roomId}%tfer%{user}%{mapWithRoom}%{cell}%{pad}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task GotoPlayerAsync(string targetUsername, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetUsername))
            return;

        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        string packet = $"%xt%zm%cmd%{roomId}%goto%{targetUsername.Trim()}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task<bool> JoinAndWaitAsync(
        string mapWithRoom,
        string cell = "Enter",
        string pad = "Spawn",
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mapWithRoom))
            return false;

        bool hasExactRoom = mapWithRoom.Contains('-');
        string targetBase = mapWithRoom.Split('-')[0].Trim();

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            await JoinMapAsync(mapWithRoom, cell, pad, ct).ConfigureAwait(false);
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(6);
            while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
            {
                string currentMap;
                string currentArea;
                lock (_state.SyncRoot)
                {
                    currentMap = _state.MapName;
                    currentArea = _state.AreaName;
                }

                bool matched = hasExactRoom
                    ? string.Equals(currentArea, mapWithRoom.Trim(), StringComparison.OrdinalIgnoreCase)
                    : string.Equals(currentMap, targetBase, StringComparison.OrdinalIgnoreCase);

                if (matched)
                {
                    if (!string.IsNullOrWhiteSpace(cell) && !cell.Equals("Enter", StringComparison.OrdinalIgnoreCase))
                    {
                        await Task.Delay(350, ct).ConfigureAwait(false);
                        await JumpCellAsync(cell, pad, ct).ConfigureAwait(false);
                    }
                    return true;
                }

                await Task.Delay(200, ct).ConfigureAwait(false);
            }

            if (attempt == 1)
                onLog?.Invoke($"[Map] Chưa nhận moveToArea cho '{mapWithRoom}', thử gửi tfer lần 2...");
        }

        return false;
    }

    public async Task JumpCellAsync(string cell, string pad = "Left", CancellationToken ct = default)
    {
        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            _state.Cell = cell;
            _state.Pad = pad;
        }

        string packet = $"%xt%zm%moveToCell%{roomId}%{cell}%{pad}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task WalkAsync(int x, int y, int speed = 8, CancellationToken ct = default)
    {
        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            _state.X = x;
            _state.Y = y;
        }

        string packet = $"%xt%zm%mv%{roomId}%{x}%{y}%{speed}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task<bool> TryCastSkillAsync(
        int slotIndex,
        int targetId,
        string targetPrefix = "m",
        bool bypassGcd = false,
        bool forceHostileTarget = false,
        CancellationToken ct = default)
    {
        if (slotIndex < 0 || slotIndex >= _state.Skills.Length)
            return false;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string skillRef;
        string resolvedPrefix = targetPrefix;
        int resolvedTargetId = targetId;

        lock (_state.SyncRoot)
        {
            if (!_state.IsAlive)
                return false;

            SkillSlotState slot = _state.Skills[slotIndex];
            double haste = _state.Haste;

            // Global Cooldown (1500ms * haste), skipped for auto-attack (0) or scroll/potion (5) when requested
            if (!bypassGcd && slotIndex is >= 1 and <= 4)
            {
                double gcdMs = 1500.0 * (1.0 - Math.Clamp(haste, -1.0, 0.5));
                if ((now - _lastGcdUtc).TotalMilliseconds < gcdMs)
                    return false;
            }

            if (!slot.IsReady(now, haste))
                return false;

            if (_state.MaxMp > 0 && _state.Mp < slot.MpCost)
                return false;

            // Friendly ("f") or self ("s") skills target player entity p:{UserId} instead of monster m:{MonMapId},
            // UNLESS forceHostileTarget is set (e.g. Scroll of Enrage / Scroll of Decay on slot i1 even if sAct still reports Potions(f)).
            if (!forceHostileTarget &&
                (slot.TargetType.Equals("f", StringComparison.OrdinalIgnoreCase) ||
                 slot.TargetType.Equals("s", StringComparison.OrdinalIgnoreCase)) &&
                _state.UserId > 0)
            {
                resolvedPrefix = "p";
                resolvedTargetId = _state.UserId;
            }

            skillRef = slot.Ref;
            slot.LastUsedUtc = now;
            if (slotIndex is >= 1 and <= 4)
                _lastGcdUtc = now;
        }

        int actId = Interlocked.Increment(ref _actionCounter);
        int consItemId = slotIndex == 5 ? Volatile.Read(ref _equippedConsumableItemId) : 0;
        string packet = consItemId > 0
            ? $"%xt%zm%gar%1%{actId}%{skillRef}>{resolvedPrefix}:{resolvedTargetId}%{consItemId}%wvz%"
            : $"%xt%zm%gar%1%{actId}%{skillRef}>{resolvedPrefix}:{resolvedTargetId}%wvz%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
        return true;
    }

    public Task<bool> CastScrollOfEnrageAsync(int monsterMapId, CancellationToken ct = default)
    {
        // Slot 5 (i1) is the potion/scroll slot (Scroll of Enrage / Scroll of Decay).
        // Always force hostile monster target (m:{id}) so stale Potions(f) metadata never redirects taunt to self!
        return TryCastSkillAsync(slotIndex: 5, targetId: monsterMapId, targetPrefix: "m", bypassGcd: true, forceHostileTarget: true, ct: ct);
    }

    public async Task AcceptQuestAsync(int questId, CancellationToken ct = default)
    {
        if (questId <= 0)
            return;

        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        string packet = $"%xt%zm%acceptQuest%{roomId}%{questId}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends AQW's respawn packet (%xt%zm%resPlayerTimed%{roomId}%{userId}%) after the 10-second death timer.
    /// Without this packet, a Raw TCP client stays at HP 0 forever after dying.
    /// </summary>
    public async Task RespawnAsync(CancellationToken ct = default)
    {
        int roomId;
        int userId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            userId = _state.UserId;
        }

        if (userId <= 0)
            return;

        string packet = $"%xt%zm%resPlayerTimed%{roomId}%{userId}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Equips a consumable (Scroll of Enrage, Scroll of Decay, Tonic, Elixir, Potion) into slot 5 (i1)
    /// using AQW's real consumable equip packet: %xt%zm%geia%{roomId}%{sLink}%{sMeta}%.
    /// </summary>
    public async Task<bool> EquipUsableItemAsync(string itemName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            return false;

        await EnsureItemInInventoryAsync(itemName, ct).ConfigureAwait(false);

        int roomId;
        string sLink = string.Empty;
        string sMeta = string.Empty;
        int itemId = 0;

        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            InventoryEntry? entry = _state.Inventory.Values.FirstOrDefault(i =>
                i.Name.Equals(itemName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                itemId = entry.ItemId;
                sLink = entry.Link;
                sMeta = entry.Meta;
            }
        }

        if (itemId <= 0)
            return false;

        if (!string.IsNullOrWhiteSpace(sLink) && !string.IsNullOrWhiteSpace(sMeta))
        {
            await _client.SendRawAsync($"%xt%zm%geia%{roomId}%{sLink}%{sMeta}%", ct).ConfigureAwait(false);
        }
        else
        {
            // Fallback for mock servers or items missing sLink/sMeta
            await _client.SendRawAsync($"%xt%zm%equipItem%{roomId}%{itemId}%", ct).ConfigureAwait(false);
        }

        lock (_state.SyncRoot)
        {
            _state.Skills[5].Ref = "i1";
            _state.Skills[5].Name = itemName.Trim();
            _state.Skills[5].LastUsedUtc = DateTimeOffset.MinValue;
            _equippedConsumableItemId = itemId;
        }

        await Task.Delay(350, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Equips a tonic/elixir/potion via geia and drinks it immediately (i1 -> p:{UserId}).
    /// </summary>
    public async Task<bool> UsePotionByNameAsync(string potionName, CancellationToken ct = default)
    {
        if (!await EquipUsableItemAsync(potionName, ct).ConfigureAwait(false))
            return false;

        int userId;
        lock (_state.SyncRoot)
        {
            userId = _state.UserId;
        }

        if (userId <= 0)
            return false;

        bool cast = await TryCastSkillAsync(slotIndex: 5, targetId: userId, targetPrefix: "p", bypassGcd: true, forceHostileTarget: false, ct: ct).ConfigureAwait(false);
        if (cast)
            await Task.Delay(450, ct).ConfigureAwait(false);
        return cast;
    }

    public async Task AggroMonstersAsync(IEnumerable<int> monsterMapIds, CancellationToken ct = default)
    {
        int[] ids = monsterMapIds.ToArray();
        if (ids.Length == 0)
            return;

        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        string packet = $"%xt%zm%aggroMon%{roomId}%{string.Join("%", ids)}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task PickupDropAsync(int itemId, CancellationToken ct = default)
    {
        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        string packet = $"%xt%zm%getDrop%{roomId}%{itemId}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }

    public async Task<bool> EquipItemAsync(int itemId, CancellationToken ct = default)
    {
        if (itemId <= 0)
            return false;

        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            if (_state.Inventory.TryGetValue(itemId, out InventoryEntry? target))
            {
                if (target.Equipped && target.Category.Equals("Class", StringComparison.OrdinalIgnoreCase))
                    return true; // Already equipped

                if (target.Category.Equals("Class", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (InventoryEntry inv in _state.Inventory.Values)
                    {
                        if (inv.Category.Equals("Class", StringComparison.OrdinalIgnoreCase))
                            inv.Equipped = inv.ItemId == itemId;
                    }
                }
                else
                {
                    target.Equipped = true;
                }
            }
        }

        string packet = $"%xt%zm%equipItem%{roomId}%{itemId}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> LoadBankAsync(CancellationToken ct = default)
    {
        if (_state.BankLoaded)
            return true;

        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        await _client.SendRawAsync($"%xt%zm%loadBank%{roomId}%All%", ct).ConfigureAwait(false);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!ct.IsCancellationRequested && !_state.BankLoaded && DateTimeOffset.UtcNow < deadline)
            await Task.Delay(120, ct).ConfigureAwait(false);

        return _state.BankLoaded;
    }

    public async Task<bool> EnsureItemInInventoryAsync(string itemName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            return false;

        string trimmed = itemName.Trim();
        lock (_state.SyncRoot)
        {
            if (_state.Inventory.Values.Any(i => i.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        // Lazy bank lookup only when item isn't already in inventory
        if (!await LoadBankAsync(ct).ConfigureAwait(false))
            return false;

        int itemId = 0;
        int charItemId = 0;
        int roomId = 1;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
            InventoryEntry? bankEntry = _state.Bank.Values.FirstOrDefault(i =>
                i.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (bankEntry is not null)
            {
                itemId = bankEntry.ItemId;
                charItemId = bankEntry.CharItemId;
            }
        }

        if (itemId <= 0 || charItemId <= 0)
            return false;

        await _client.SendRawAsync($"%xt%zm%bankToInv%{roomId}%{itemId}%{charItemId}%", ct).ConfigureAwait(false);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(3);
        while (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < deadline)
        {
            lock (_state.SyncRoot)
            {
                if (_state.Inventory.ContainsKey(itemId))
                    return true;
            }
            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        // Optimistically move if server didn't echo bankToInv
        lock (_state.SyncRoot)
        {
            if (_state.Bank.Remove(itemId, out InventoryEntry? moved))
            {
                _state.Inventory[itemId] = moved;
                return true;
            }
            return _state.Inventory.ContainsKey(itemId);
        }
    }

    public async Task<bool> EquipClassByNameAsync(string className, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(className))
            return false;

        await EnsureItemInInventoryAsync(className, ct).ConfigureAwait(false);

        int itemId = 0;
        lock (_state.SyncRoot)
        {
            InventoryEntry? entry = _state.Inventory.Values.FirstOrDefault(i =>
                i.Name.Equals(className.Trim(), StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
                itemId = entry.ItemId;
        }

        if (itemId <= 0)
            return false;

        return await EquipItemAsync(itemId, ct).ConfigureAwait(false);
    }

    public Task RestAsync(CancellationToken ct = default)
    {
        return _client.SendRawAsync("%xt%zm%restRequest%1%%", ct);
    }

    public async Task ChatAsync(string message, string channel = "zone", CancellationToken ct = default)
    {
        int roomId;
        lock (_state.SyncRoot)
        {
            roomId = _state.RoomId > 0 ? _state.RoomId : 1;
        }

        string packet = $"%xt%zm%message%{roomId}%{message}%{channel}%";
        await _client.SendRawAsync(packet, ct).ConfigureAwait(false);
    }
}
