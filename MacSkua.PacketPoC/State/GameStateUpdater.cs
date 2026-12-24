// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

using System.Text.Json;
using MacSkua.PacketPoC.Protocol;

namespace MacSkua.PacketPoC.State;

public sealed class GameStateUpdater
{
    private readonly GameState _state;

    public GameStateUpdater(GameState state)
    {
        _state = state;
    }

    public void Apply(DecodedPacket packet)
    {
        switch (packet.Kind)
        {
            case PacketKind.JsonExt:
                ApplyJsonPacket(packet.Content);
                break;
            case PacketKind.StringExt:
                ApplyStringPacket(packet.Content);
                break;
        }
    }

    private void ApplyStringPacket(string content)
    {
        string[] parts = content.Split('%', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "xt")
            return;

        string cmd = parts[1];
        switch (cmd)
        {
            case "loginResponse":
                // %xt%loginResponse%-1%true|1%<userId>%<username>%<message>%...
                if (parts.Length >= 4 && (parts[3].Equals("true", StringComparison.OrdinalIgnoreCase) || parts[3] == "1"))
                {
                    lock (_state.SyncRoot)
                    {
                        if (parts.Length >= 5 && int.TryParse(parts[4], out int uid) && uid > 0)
                            _state.UserId = uid;
                        if (parts.Length >= 6 && !string.IsNullOrWhiteSpace(parts[5]))
                            _state.Username = parts[5];
                    }
                }
                break;

            case "uotls":
                // %xt%uotls%-1%<username>%key:val,key2:val2%
                if (parts.Length >= 5)
                {
                    string user = parts[3];
                    if (string.Equals(user, _state.Username, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyUserKeyValueUpdates(parts[4]);
                    }
                    else
                    {
                        ApplyOtherPlayerKeyValueUpdates(user, parts[4]);
                    }
                }
                break;

            case "chatm":
            case "warning":
            case "server":
                if (parts.Length >= 4)
                {
                    string text = parts[3];
                    string source = parts.Length >= 5 ? parts[4] : cmd;
                    if (text.Contains("Character load complete", StringComparison.OrdinalIgnoreCase))
                    {
                        lock (_state.SyncRoot)
                        {
                            _state.InventoryLoaded = true;
                        }
                    }
                    _state.EmitEvent(new CombatEvent(DateTimeOffset.UtcNow, cmd, text, source));
                }
                break;
        }
    }

    private void ApplyUserKeyValueUpdates(string kvList)
    {
        string[] pairs = kvList.Split(',', StringSplitOptions.RemoveEmptyEntries);
        lock (_state.SyncRoot)
        {
            foreach (string pair in pairs)
            {
                int colon = pair.IndexOf(':');
                if (colon <= 0) continue;
                string key = pair[..colon].Trim();
                string val = pair[(colon + 1)..].Trim();

                switch (key)
                {
                    case "intHP" when int.TryParse(val, out int hp): _state.Hp = hp; break;
                    case "intHPMax" when int.TryParse(val, out int hpMax): _state.MaxHp = hpMax; break;
                    case "intMP" when int.TryParse(val, out int mp): _state.Mp = mp; break;
                    case "intMPMax" when int.TryParse(val, out int mpMax): _state.MaxMp = mpMax; break;
                    case "intState" when int.TryParse(val, out int st): _state.PlayerState = st; break;
                    case "strFrame": _state.Cell = val; break;
                    case "strPad": _state.Pad = val; break;
                    case "tx" when int.TryParse(val, out int tx): _state.X = tx; break;
                    case "ty" when int.TryParse(val, out int ty): _state.Y = ty; break;
                }
            }
        }
    }

    private void ApplyOtherPlayerKeyValueUpdates(string username, string kvList)
    {
        string[] pairs = kvList.Split(',', StringSplitOptions.RemoveEmptyEntries);
        string? cell = null;
        string? pad = null;
        foreach (string pair in pairs)
        {
            int colon = pair.IndexOf(':');
            if (colon <= 0) continue;
            string key = pair[..colon].Trim();
            string val = pair[(colon + 1)..].Trim();
            if (key == "strFrame") cell = val;
            else if (key == "strPad") pad = val;
        }

        if (cell is null && pad is null)
            return;

        lock (_state.SyncRoot)
        {
            (string prevCell, string prevPad) = _state.OtherPlayers.TryGetValue(username, out var existing)
                ? existing
                : ("Enter", "Spawn");
            _state.OtherPlayers[username] = (cell ?? prevCell, pad ?? prevPad);
        }
    }

    private void ApplyJsonPacket(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("b", out JsonElement b) ||
                !b.TryGetProperty("o", out JsonElement o) ||
                o.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (b.TryGetProperty("r", out JsonElement rEl) && TryGetInt(rEl, out int roomId) && roomId > 0)
            {
                lock (_state.SyncRoot)
                {
                    _state.RoomId = roomId;
                }
            }

            string cmd = ReadString(o, "cmd", string.Empty);
            switch (cmd)
            {
                case "moveToArea":
                    ParseMoveToArea(o);
                    break;
                case "ct":
                    ParseCombatTick(o);
                    break;
                case "sAct":
                    ParseSkillActions(o);
                    break;
                case "seia":
                    ParseEquippedConsumableAction(o);
                    break;
                case "mtls":
                    ParseMonsterUpdate(o);
                    break;
                case "uotls":
                    ParseUserUpdateJson(o);
                    break;
                case "loadInventoryBig":
                    ParseLoadInventory(o);
                    break;
                case "loadBank":
                    ParseLoadBank(o);
                    break;
                case "bankToInv":
                    ParseBankToInv(o);
                    break;
                case "equipItem":
                    ParseEquipItem(o);
                    break;
                case "dropItem":
                    ParseDropItem(o);
                    break;
                case "getDrop":
                    ParseGetDrop(o);
                    break;
                case "event":
                    ParseEvent(o);
                    break;
            }
        }
        catch
        {
            // Ignore non-conforming JSON frames
        }
    }

    private void ParseMoveToArea(JsonElement o)
    {
        lock (_state.SyncRoot)
        {
            _state.MapName = ReadString(o, "strMapName", _state.MapName);
            _state.AreaName = ReadString(o, "areaName", _state.MapName);
            int areaId = ReadInt(o, "areaId", 0);
            if (areaId > 0)
                _state.RoomId = areaId;

            _state.Monsters.Clear();
            _state.OtherPlayers.Clear();
            _state.EntityIdToUsername.Clear();
            _state.PlayerTargetMonMapId.Clear();
            _state.CurrentZone = string.Empty;

            Dictionary<int, string> monDefs = new();
            if (o.TryGetProperty("mondef", out JsonElement monDefEl) && monDefEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement def in monDefEl.EnumerateArray())
                {
                    int monId = ReadInt(def, "MonID", 0);
                    string name = ReadString(def, "strMonName", $"Monster#{monId}");
                    if (monId > 0)
                        monDefs[monId] = name;
                }
            }

            Dictionary<int, (int MonId, string Cell)> monMaps = new();
            if (o.TryGetProperty("monmap", out JsonElement monMapEl) && monMapEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement mm in monMapEl.EnumerateArray())
                {
                    int mapId = ReadInt(mm, "MonMapID", 0);
                    int monId = ReadInt(mm, "MonID", 0);
                    string cell = ReadString(mm, "strFrame", string.Empty);
                    if (mapId > 0)
                        monMaps[mapId] = (monId, cell);
                }
            }

            if (o.TryGetProperty("monBranch", out JsonElement monBranchEl) && monBranchEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement mb in monBranchEl.EnumerateArray())
                {
                    int mapId = ReadInt(mb, "MonMapID", 0);
                    if (mapId <= 0) continue;

                    (int monId, string cell) = monMaps.TryGetValue(mapId, out var tuple) ? tuple : (ReadInt(mb, "MonID", 0), ReadString(mb, "strFrame", string.Empty));
                    string name = monDefs.TryGetValue(monId, out string? n) ? n : ReadString(mb, "strMonName", $"Monster#{mapId}");

                    _state.Monsters[mapId] = new MonsterState
                    {
                        MonMapId = mapId,
                        MonId = monId,
                        Name = name,
                        Cell = cell,
                        Hp = ReadInt(mb, "intHP", 0),
                        MaxHp = ReadInt(mb, "intHPMax", 0),
                        State = ReadInt(mb, "intState", 1)
                    };
                }
            }

            if (o.TryGetProperty("uoBranch", out JsonElement uoBranchEl) && uoBranchEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement uo in uoBranchEl.EnumerateArray())
                {
                    string uoName = ReadString(uo, "uoName", string.Empty);
                    int entId = ReadInt(uo, "entID", 0);
                    string frame = ReadString(uo, "strFrame", "Enter");
                    string pad = ReadString(uo, "strPad", "Spawn");
                    if (!string.IsNullOrWhiteSpace(uoName))
                    {
                        _state.OtherPlayers[uoName] = (frame, pad);
                        if (entId > 0)
                            _state.EntityIdToUsername[entId] = uoName;
                    }

                    if (!string.Equals(uoName, _state.Username, StringComparison.OrdinalIgnoreCase))
                        continue;

                    _state.Hp = ReadInt(uo, "intHP", _state.Hp);
                    _state.MaxHp = ReadInt(uo, "intHPMax", _state.MaxHp);
                    _state.Mp = ReadInt(uo, "intMP", _state.Mp);
                    _state.MaxMp = ReadInt(uo, "intMPMax", _state.MaxMp);
                    _state.PlayerState = ReadInt(uo, "intState", _state.PlayerState);
                    _state.Cell = frame;
                    _state.Pad = pad;
                    _state.X = ReadInt(uo, "tx", _state.X);
                    _state.Y = ReadInt(uo, "ty", _state.Y);
                }
            }
        }
    }

    private void ParseCombatTick(JsonElement o)
    {
        List<CombatEvent> pendingEvents = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        lock (_state.SyncRoot)
        {
            // Player HP/MP/state updates
            if (o.TryGetProperty("p", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in pEl.EnumerateObject())
                {
                    if (!string.Equals(prop.Name, _state.Username, StringComparison.OrdinalIgnoreCase))
                        continue;

                    JsonElement me = prop.Value;
                    if (me.TryGetProperty("intHP", out JsonElement hpEl) && TryGetInt(hpEl, out int hp)) _state.Hp = hp;
                    if (me.TryGetProperty("intHPMax", out JsonElement hpMaxEl) && TryGetInt(hpMaxEl, out int hpMax)) _state.MaxHp = hpMax;
                    if (me.TryGetProperty("intMP", out JsonElement mpEl) && TryGetInt(mpEl, out int mp)) _state.Mp = mp;
                    if (me.TryGetProperty("intMPMax", out JsonElement mpMaxEl) && TryGetInt(mpMaxEl, out int mpMax)) _state.MaxMp = mpMax;
                    if (me.TryGetProperty("intState", out JsonElement stEl) && TryGetInt(stEl, out int st)) _state.PlayerState = st;
                    if (me.TryGetProperty("sta", out JsonElement staEl) && staEl.ValueKind == JsonValueKind.Object &&
                        staEl.TryGetProperty("$tha", out JsonElement thaEl) && TryGetDouble(thaEl, out double tha))
                    {
                        _state.Haste = tha;
                    }
                }
            }

            // Monster HP/state updates
            if (o.TryGetProperty("m", out JsonElement mEl) && mEl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in mEl.EnumerateObject())
                {
                    if (!int.TryParse(prop.Name, out int mapId))
                        continue;

                    if (!_state.Monsters.TryGetValue(mapId, out MonsterState? mon))
                    {
                        mon = new MonsterState { MonMapId = mapId, Name = $"Monster#{mapId}" };
                        _state.Monsters[mapId] = mon;
                    }

                    JsonElement mVal = prop.Value;
                    if (mVal.TryGetProperty("intHP", out JsonElement hpEl) && TryGetInt(hpEl, out int hp)) mon.Hp = hp;
                    if (mVal.TryGetProperty("intHPMax", out JsonElement hpMaxEl) && TryGetInt(hpMaxEl, out int hpMax)) mon.MaxHp = hpMax;
                    if (mVal.TryGetProperty("intState", out JsonElement stEl) && TryGetInt(stEl, out int st)) mon.State = st;
                }
            }

            // Aura updates (aura+, aura++, aura-)
            if (o.TryGetProperty("a", out JsonElement aEl) && aEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in aEl.EnumerateArray())
                {
                    string cmdType = ReadString(entry, "cmd", string.Empty);
                    string targetInf = ReadString(entry, "tInf", string.Empty); // e.g. "p:1234" or "m:1"
                    bool isSelfTarget = targetInf.StartsWith("p:", StringComparison.OrdinalIgnoreCase) &&
                        (_state.UserId <= 0 || targetInf.Equals($"p:{_state.UserId}", StringComparison.OrdinalIgnoreCase));

                    int monTargetId = 0;
                    bool isMonTarget = targetInf.StartsWith("m:", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(targetInf[2..], out monTargetId);

                    if (entry.TryGetProperty("auras", out JsonElement aurasArr) && aurasArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement aura in aurasArr.EnumerateArray())
                        {
                            ApplyAuraItem(cmdType, aura, isSelfTarget, isMonTarget, monTargetId, now, pendingEvents);
                        }
                    }
                    else if (entry.TryGetProperty("aura", out JsonElement singleAura) && singleAura.ValueKind == JsonValueKind.Object)
                    {
                        ApplyAuraItem(cmdType, singleAura, isSelfTarget, isMonTarget, monTargetId, now, pendingEvents);
                    }
                }
            }

            // Track which monster each player is attacking via sarsa (for Follow target matching)
            if (o.TryGetProperty("sarsa", out JsonElement sarsaEl) && sarsaEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement sr in sarsaEl.EnumerateArray())
                {
                    string cInf = ReadString(sr, "cInf", string.Empty);
                    if (!cInf.StartsWith("p:", StringComparison.OrdinalIgnoreCase) ||
                        !int.TryParse(cInf[2..], out int casterEntId) ||
                        !_state.EntityIdToUsername.TryGetValue(casterEntId, out string? casterName))
                    {
                        continue;
                    }

                    if (sr.TryGetProperty("a", out JsonElement hitsEl) && hitsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement hit in hitsEl.EnumerateArray())
                        {
                            string tInf = ReadString(hit, "tInf", string.Empty);
                            if (tInf.StartsWith("m:", StringComparison.OrdinalIgnoreCase) &&
                                int.TryParse(tInf[2..], out int monMapId))
                            {
                                _state.PlayerTargetMonMapId[casterName] = monMapId;
                                break;
                            }
                        }
                    }
                }
            }

            // Boss anims / turn announcements ("You shall listen.", "I will make you see the truth.", etc.)
            if (o.TryGetProperty("anims", out JsonElement animsEl) && animsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement anim in animsEl.EnumerateArray())
                {
                    string msg = ReadString(anim, "msg", string.Empty);
                    if (!string.IsNullOrWhiteSpace(msg))
                    {
                        string src = ReadString(anim, "cInf", string.Empty);
                        pendingEvents.Add(new CombatEvent(now, "anim", msg, src));
                    }
                }
            }
        }

        foreach (CombatEvent evt in pendingEvents)
        {
            _state.EmitEvent(evt);
        }
    }

    private void ApplyAuraItem(
        string cmdType,
        JsonElement aura,
        bool isSelfTarget,
        bool isMonTarget,
        int monTargetId,
        DateTimeOffset now,
        List<CombatEvent> pendingEvents)
    {
        string name = ReadString(aura, "nam", string.Empty);
        if (string.IsNullOrWhiteSpace(name))
            return;

        double val = ReadDouble(aura, "val", 1.0);
        double dur = ReadDouble(aura, "dur", 0.0);

        Dictionary<string, AuraEntry>? targetDict = null;
        if (isSelfTarget)
        {
            targetDict = _state.PlayerAuras;
        }
        else if (isMonTarget && _state.Monsters.TryGetValue(monTargetId, out MonsterState? mon))
        {
            targetDict = mon.Auras;
        }

        if (targetDict is null)
            return;

        if (cmdType == "aura-")
        {
            targetDict.Remove(name);
            if (isSelfTarget)
                pendingEvents.Add(new CombatEvent(now, "aura-", name));
            return;
        }

        double nextVal = val;
        if (cmdType == "aura++" && targetDict.TryGetValue(name, out AuraEntry? existing) && existing.IsActive(now))
        {
            nextVal = existing.Value + (val <= 0 ? 1 : val);
        }

        DateTimeOffset expires = dur > 0 ? now.AddSeconds(dur) : DateTimeOffset.MaxValue;
        targetDict[name] = new AuraEntry(name, nextVal, dur, now, expires);

        if (isSelfTarget)
            pendingEvents.Add(new CombatEvent(now, cmdType, $"{name} (val={nextVal:0.##}, dur={dur:0.#}s)"));
    }

    private void ParseSkillActions(JsonElement o)
    {
        if (!o.TryGetProperty("actions", out JsonElement actions) ||
            !actions.TryGetProperty("active", out JsonElement active) ||
            active.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        List<string> summary = new();
        lock (_state.SyncRoot)
        {
            int idx = 0;
            foreach (JsonElement sk in active.EnumerateArray())
            {
                if (idx >= _state.Skills.Length)
                    break;

                SkillSlotState slot = _state.Skills[idx];
                slot.Ref = ReadString(sk, "ref", slot.Ref);
                slot.Name = ReadString(sk, "nam", slot.Name);
                slot.CooldownMs = ReadInt(sk, "cd", slot.CooldownMs);
                slot.MpCost = ReadInt(sk, "mp", slot.MpCost);
                slot.TargetType = ReadString(sk, "tgt", slot.TargetType);
                summary.Add($"{slot.Ref}:{slot.Name}({slot.TargetType})");
                idx++;
            }
        }

        if (summary.Count > 0)
        {
            _state.EmitEvent(new CombatEvent(DateTimeOffset.UtcNow, "skills", string.Join(", ", summary)));
        }
    }

    private void ParseEquippedConsumableAction(JsonElement o)
    {
        // Response to %xt%zm%geia%{roomId}%{sLink}%{sMeta}% -> equips consumable/scroll into slot 5 (i1)
        JsonElement skillEl = o;
        if (o.TryGetProperty("o", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object)
            skillEl = inner;

        string name = ReadString(skillEl, "nam", string.Empty);
        int cd = ReadInt(skillEl, "cd", 10000);
        int mp = ReadInt(skillEl, "mp", 0);
        string tgt = ReadString(skillEl, "tgt", "h");

        lock (_state.SyncRoot)
        {
            SkillSlotState slot = _state.Skills[5];
            slot.Ref = "i1";
            if (!string.IsNullOrWhiteSpace(name))
                slot.Name = name;
            slot.CooldownMs = cd > 0 ? cd : 10000;
            slot.MpCost = mp;
            slot.TargetType = string.IsNullOrWhiteSpace(tgt) ? "h" : tgt;
            slot.LastUsedUtc = DateTimeOffset.MinValue;
        }

        if (!string.IsNullOrWhiteSpace(name))
            _state.EmitEvent(new CombatEvent(DateTimeOffset.UtcNow, "skills", $"i1:{name}({tgt}, cd={cd}ms)"));
    }

    private void ParseUserUpdateJson(JsonElement o)
    {
        string unm = ReadString(o, "unm", string.Empty);
        if (string.IsNullOrWhiteSpace(unm))
            return;

        if (!o.TryGetProperty("o", out JsonElement uObj) || uObj.ValueKind != JsonValueKind.Object)
            return;

        if (!string.Equals(unm, _state.Username, StringComparison.OrdinalIgnoreCase))
        {
            string? otherFrame = uObj.TryGetProperty("strFrame", out JsonElement ofEl) && ofEl.ValueKind == JsonValueKind.String ? ofEl.GetString() : null;
            string? otherPad = uObj.TryGetProperty("strPad", out JsonElement opEl) && opEl.ValueKind == JsonValueKind.String ? opEl.GetString() : null;
            if (otherFrame is not null || otherPad is not null)
            {
                lock (_state.SyncRoot)
                {
                    (string prevCell, string prevPad) = _state.OtherPlayers.TryGetValue(unm, out var existing)
                        ? existing
                        : ("Enter", "Spawn");
                    _state.OtherPlayers[unm] = (otherFrame ?? prevCell, otherPad ?? prevPad);
                }
            }
            return;
        }

        lock (_state.SyncRoot)
        {
            if (uObj.TryGetProperty("intHP", out JsonElement hpEl) && TryGetInt(hpEl, out int hp)) _state.Hp = hp;
            if (uObj.TryGetProperty("intHPMax", out JsonElement hpMaxEl) && TryGetInt(hpMaxEl, out int hpMax)) _state.MaxHp = hpMax;
            if (uObj.TryGetProperty("intMP", out JsonElement mpEl) && TryGetInt(mpEl, out int mp)) _state.Mp = mp;
            if (uObj.TryGetProperty("intMPMax", out JsonElement mpMaxEl) && TryGetInt(mpMaxEl, out int mpMax)) _state.MaxMp = mpMax;
            if (uObj.TryGetProperty("intState", out JsonElement stEl) && TryGetInt(stEl, out int st)) _state.PlayerState = st;
            if (uObj.TryGetProperty("strFrame", out JsonElement frameEl) && frameEl.ValueKind == JsonValueKind.String) _state.Cell = frameEl.GetString() ?? _state.Cell;
            if (uObj.TryGetProperty("strPad", out JsonElement padEl) && padEl.ValueKind == JsonValueKind.String) _state.Pad = padEl.GetString() ?? _state.Pad;
        }
    }

    private void ParseEquipItem(JsonElement o)
    {
        int itemId = ReadInt(o, "ItemID", 0);
        int uid = ReadInt(o, "uid", 0);
        if (itemId <= 0 || (uid > 0 && _state.UserId > 0 && uid != _state.UserId))
            return;

        lock (_state.SyncRoot)
        {
            if (!_state.Inventory.TryGetValue(itemId, out InventoryEntry? target))
                return;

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

    private void ParseMonsterUpdate(JsonElement o)
    {
        int id = ReadInt(o, "id", 0);
        if (id <= 0 || !o.TryGetProperty("o", out JsonElement mObj) || mObj.ValueKind != JsonValueKind.Object)
            return;

        lock (_state.SyncRoot)
        {
            if (!_state.Monsters.TryGetValue(id, out MonsterState? mon))
            {
                mon = new MonsterState { MonMapId = id, Name = $"Monster#{id}" };
                _state.Monsters[id] = mon;
            }

            if (mObj.TryGetProperty("intHP", out JsonElement hpEl) && TryGetInt(hpEl, out int hp)) mon.Hp = hp;
            if (mObj.TryGetProperty("intHPMax", out JsonElement hpMaxEl) && TryGetInt(hpMaxEl, out int hpMax)) mon.MaxHp = hpMax;
            if (mObj.TryGetProperty("intState", out JsonElement stEl) && TryGetInt(stEl, out int st)) mon.State = st;
        }
    }

    private void ParseLoadInventory(JsonElement o)
    {
        if (!o.TryGetProperty("items", out JsonElement itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
            return;

        lock (_state.SyncRoot)
        {
            _state.InventoryLoaded = true;
            _state.Inventory.Clear();
            foreach (JsonElement item in itemsEl.EnumerateArray())
            {
                int itemId = ReadInt(item, "ItemID", 0);
                if (itemId <= 0) continue;

                _state.Inventory[itemId] = new InventoryEntry
                {
                    ItemId = itemId,
                    CharItemId = ReadInt(item, "CharItemID", 0),
                    Name = ReadString(item, "sName", $"Item#{itemId}"),
                    Quantity = ReadInt(item, "iQty", 1),
                    Equipped = ReadInt(item, "bEquip", 0) == 1,
                    Category = ReadString(item, "sType", string.Empty),
                    Link = ReadString(item, "sLink", string.Empty),
                    Meta = ReadString(item, "sMeta", string.Empty)
                };
            }
        }
    }

    private void ParseLoadBank(JsonElement o)
    {
        if (!o.TryGetProperty("items", out JsonElement itemsEl) || itemsEl.ValueKind != JsonValueKind.Array)
            return;

        lock (_state.SyncRoot)
        {
            _state.BankLoaded = true;
            _state.Bank.Clear();
            foreach (JsonElement item in itemsEl.EnumerateArray())
            {
                int itemId = ReadInt(item, "ItemID", 0);
                if (itemId <= 0) continue;

                _state.Bank[itemId] = new InventoryEntry
                {
                    ItemId = itemId,
                    CharItemId = ReadInt(item, "CharItemID", 0),
                    Name = ReadString(item, "sName", $"Item#{itemId}"),
                    Quantity = ReadInt(item, "iQty", 1),
                    Equipped = false,
                    Category = ReadString(item, "sType", string.Empty),
                    Link = ReadString(item, "sLink", string.Empty),
                    Meta = ReadString(item, "sMeta", string.Empty)
                };
            }
        }
    }

    private void ParseBankToInv(JsonElement o)
    {
        int itemId = ReadInt(o, "ItemID", 0);
        if (itemId <= 0)
            return;

        lock (_state.SyncRoot)
        {
            if (_state.Bank.Remove(itemId, out InventoryEntry? entry))
                _state.Inventory[itemId] = entry;
        }
    }

    private void ParseDropItem(JsonElement o)
    {
        if (!o.TryGetProperty("items", out JsonElement itemsEl) || itemsEl.ValueKind != JsonValueKind.Object)
            return;

        lock (_state.SyncRoot)
        {
            foreach (JsonProperty prop in itemsEl.EnumerateObject())
            {
                JsonElement item = prop.Value;
                int itemId = ReadInt(item, "ItemID", int.TryParse(prop.Name, out int pId) ? pId : 0);
                if (itemId <= 0) continue;

                string name = ReadString(item, "sName", $"Drop#{itemId}");
                int qty = ReadInt(item, "iQty", 1);

                _state.Drops[itemId] = new DropEntry
                {
                    ItemId = itemId,
                    Name = name,
                    Quantity = qty,
                    DroppedAtUtc = DateTimeOffset.UtcNow
                };
            }
        }
    }

    private void ParseGetDrop(JsonElement o)
    {
        int itemId = ReadInt(o, "ItemID", 0);
        int success = ReadInt(o, "bSuccess", 0);
        if (itemId <= 0 || success != 1)
            return;

        lock (_state.SyncRoot)
        {
            _state.Drops.Remove(itemId);
            if (_state.Inventory.TryGetValue(itemId, out InventoryEntry? inv))
            {
                inv.Quantity = ReadInt(o, "iQtyNow", inv.Quantity + ReadInt(o, "iQty", 1));
            }
        }
    }

    private void ParseEvent(JsonElement o)
    {
        if (!o.TryGetProperty("args", out JsonElement argsEl) || argsEl.ValueKind != JsonValueKind.Object)
            return;

        string zone = ReadString(argsEl, "zoneSet", string.Empty);
        if (!string.IsNullOrWhiteSpace(zone))
        {
            lock (_state.SyncRoot)
            {
                _state.CurrentZone = zone;
            }
            _state.EmitEvent(new CombatEvent(DateTimeOffset.UtcNow, "zone", zone, Zone: zone));
        }
    }

    private static string ReadString(JsonElement el, string prop, string fallback)
    {
        if (!el.TryGetProperty(prop, out JsonElement val))
            return fallback;
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString() ?? fallback,
            JsonValueKind.Number => val.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }

    private static int ReadInt(JsonElement el, string prop, int fallback)
    {
        if (!el.TryGetProperty(prop, out JsonElement val))
            return fallback;
        return TryGetInt(val, out int result) ? result : fallback;
    }

    private static double ReadDouble(JsonElement el, string prop, double fallback)
    {
        if (!el.TryGetProperty(prop, out JsonElement val))
            return fallback;
        return TryGetDouble(val, out double result) ? result : fallback;
    }

    private static bool TryGetInt(JsonElement val, out int result)
    {
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out result))
            return true;
        if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out result))
            return true;
        result = 0;
        return false;
    }

    private static bool TryGetDouble(JsonElement val, out double result)
    {
        if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out result))
            return true;
        if (val.ValueKind == JsonValueKind.String && double.TryParse(val.GetString(), out result))
            return true;
        result = 0;
        return false;
    }
}
