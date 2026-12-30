using Newtonsoft.Json;
using Skua.Core.Flash;
using Skua.Core.Interfaces;
using Skua.Core.Models;
using Skua.Core.Models.Items;
using Skua.Core.Models.Shops;
using System.Dynamic;

namespace Skua.Core.Scripts;

public partial class ScriptInventory : IScriptInventory
{
    private readonly Lazy<IFlashUtil> _lazyFlash;
    private readonly Lazy<IScriptSend> _lazySend;
    private readonly Lazy<IScriptOption> _lazyOptions;
    private readonly Lazy<IScriptWait> _lazyWait;
    private readonly Lazy<IScriptMap> _lazyMap;
    private readonly Lazy<IScriptManager> _lazyManager;
    private readonly Lazy<IScriptPlayer> _lazyPlayer;
    private readonly ISettingsService _settingsService;
    private bool? _protectFavoritesOverride;
    private IFlashUtil Flash => _lazyFlash.Value;
    private IScriptOption Options => _lazyOptions.Value;
    private IScriptWait Wait => _lazyWait.Value;
    private IScriptMap Map => _lazyMap.Value;
    private IScriptManager Manager => _lazyManager.Value;
    private IScriptPlayer Player => _lazyPlayer.Value;
    private IScriptSend Send => _lazySend.Value;

    public ScriptInventory(
        Lazy<IFlashUtil> flash,
        Lazy<IScriptSend> send,
        Lazy<IScriptOption> options,
        Lazy<IScriptWait> wait,
        Lazy<IScriptMap> map,
        Lazy<IScriptManager> manager,
        Lazy<IScriptPlayer> player,
        ISettingsService settingsService)
    {
        _lazyFlash = flash;
        _lazySend = send;
        _lazyOptions = options;
        _lazyWait = wait;
        _lazyMap = map;
        _lazyManager = manager;
        _lazyPlayer = player;
        _settingsService = settingsService;
        _lookup = new(flash, ItemsPath, () => Items);
    }

    private const string ItemsPath = "world.myAvatar.items";
    private readonly ItemLookup<InventoryItem> _lookup;
    private readonly FlashItemsReader<InventoryItem> _itemsReader = new(ItemsPath, i => i.Clone());

    public List<InventoryItem> Items
    {
        get
        {
            List<InventoryItem>? items = ReadItems();
            for (int retry = 1; items is null && retry <= 3 && !Manager.ShouldExit; retry++)
            {
                Thread.Sleep(150);
                items = ReadItems();
            }
            return items ?? new();
        }
    }

    private List<InventoryItem>? ReadItems()
    {
        List<InventoryItem>? items;
        try
        {
            items = _itemsReader.Read(Flash);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        if (items is { Count: > 0 })
            return items;

        int held;
        try { held = Flash.GetGameObject("world.myAvatar.items.length", -1); }
        catch (OperationCanceledException) { throw; }
        catch { held = -1; }

        if (held == 0 || !Player.LoggedIn)
            return items ?? new();
        return null;
    }

    [ObjectBinding("world.myAvatar.objData.iBagSlots")]
    private int _slots;

    // Keep Items complete; only slot usage is category-specific.
    public int UsedSlots => Flash.Call<int>("inventoryBagUsedSlots");
    public bool HasCategories => Flash.Call<bool>("hasInventoryCategories");
    public int MiscSlots => Flash.Call<int>("inventoryMiscSlots");
    public int MiscUsedSlots => Flash.Call<int>("inventoryMiscUsedSlots");
    public int MiscFreeSlots => MiscSlots - MiscUsedSlots;

    // The item lookups ask the game for the one item, not for the whole inventory: see ItemLookup.
    public bool Contains(string name, int quantity = 1) => _lookup.Contains(name, quantity);

    public bool Contains(int id, int quantity = 1) => _lookup.Contains(id, quantity);

    public InventoryItem? GetItem(string name) => _lookup.Get(name);

    public InventoryItem? GetItem(int id) => _lookup.Get(id);

    public string GetPool(ItemBase item) => Flash.Call<string>("inventoryPool", JsonConvert.SerializeObject(item)) ?? "bag";

    public bool HasSpaceFor(ItemBase item, int quantity = 1) =>
        Flash.Call<bool>("inventoryHasSpaceFor", JsonConvert.SerializeObject(item), quantity, item is ShopItem);

    public bool ProtectFavorites
    {
        get => _protectFavoritesOverride ?? _settingsService.Get("ProtectFavoritesFromBank", true);
        set => _protectFavoritesOverride = value;
    }

    public bool CanBank(InventoryItem item) =>
        (item.Category != ItemCategory.Class || !HasCategories)
        && (!ProtectFavorites || !IsFavorited(item.ID));

    public bool IsFavorited(int itemId) => Flash.Call<bool>("isFavoriteItem", itemId);

    public void EquipItem(int id)
    {
        if (((IScriptInventory)this).TryGetItem(id, out InventoryItem? owned) && owned is { Equipped: true })
            return;

        Wait.ForActionCooldown(GameActions.EquipItem);
        dynamic item = new ExpandoObject();
        item.ItemID = id;
        Flash.CallGameFunction("world.sendEquipItemRequest", item);
        if (Wait.ForItemEquip(id))
            return;

        // If equip was refused right after combat ended, pause briefly and retry once.
        if (!Manager.ShouldExit && Player.Playing)
        {
            Thread.Sleep(500);
            if (((IScriptInventory)this).TryGetItem(id, out InventoryItem? afterWait) && afterWait is { Equipped: true })
                return;
            Flash.CallGameFunction("world.sendEquipItemRequest", item);
            Wait.ForItemEquip(id);
        }
    }

    public void EquipUsableItem(InventoryItem? item)
    {
        if (item is null)
            return;
        Wait.ForActionCooldown(GameActions.EquipItem);

        dynamic dynItem = new ExpandoObject();
        dynItem.ItemID = item.ID;
        dynItem.sDesc = item.Description;
        dynItem.sFile = item.FileLink;
        dynItem.sName = item.Name;

        Flash.CallGameFunction("world.equipUseableItem", dynItem);

        Wait.ForItemEquip(item.ID);
    }

    public bool ToBank(InventoryItem item)
    {
        if (!CanBank(item))
            return false;
        Send.Packet($"%xt%zm%bankFromInv%{Map.RoomID}%{item.ID}%{item.CharItemID}%");
        Wait.ForInventoryToBank(item.Name);
        return !((IScriptInventory)this).Contains(item.Name);
    }

    public bool EnsureToBank(string name)
    {
        if (!((IScriptInventory)this).TryGetItem(name, out InventoryItem? item))
            return false;
        if (!CanBank(item!))
            return false;
        int i = 0;
        while (!ToBank(item!) && !Manager.ShouldExit && Player.Playing && ++i < Options.MaximumTries)
            Thread.Sleep(Options.ActionDelay);

        return !((IScriptInventory)this).Contains(name);
    }

    public bool EnsureToBank(int id)
    {
        if (!((IScriptInventory)this).TryGetItem(id, out InventoryItem? item))
            return false;
        if (!CanBank(item!))
            return false;
        int i = 0;
        while (!ToBank(item!) && !Manager.ShouldExit && Player.Playing && ++i < Options.MaximumTries)
            Thread.Sleep(Options.ActionDelay);

        return !((IScriptInventory)this).Contains(id);
    }
}