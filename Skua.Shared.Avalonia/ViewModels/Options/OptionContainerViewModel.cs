using CommunityToolkit.Mvvm.ComponentModel;
using Skua.Core.Interfaces;
using Skua.Core.Interfaces.ViewModels;
using Skua.Core.Models.Items;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Skua.Shared.Avalonia.ViewModels.Options;

public class OptionCategoryGroup
{
    public string Category { get; set; } = "Options";
    public List<OptionContainerItemViewModel> Items { get; set; } = [];
}

public partial class OptionContainerViewModel : ObservableObject, IOptionContainerViewModel
{
    public OptionContainerViewModel(IOptionContainer container)
    {
        Container = container;
        Options = [];
        foreach (IOption option in container.Options)
            Options.Add(new OptionContainerItemViewModel(container, option));

        if (container.MultipleOptions.Count > 0)
        {
            foreach (List<IOption> optionList in container.MultipleOptions.Values)
            {
                foreach (IOption option in optionList)
                    Options.Add(new OptionContainerItemViewModel(container, option));
            }
        }

        GroupedOptions = Options
            .OfType<OptionContainerItemViewModel>()
            .GroupBy(o => string.IsNullOrWhiteSpace(o.Category) ? "Options" : o.Category)
            .Select(g => new OptionCategoryGroup
            {
                Category = g.Key,
                Items = g.ToList()
            })
            .ToList();

        SelectedOption = Options.FirstOrDefault();

        if (container.ResetNotices.Count > 0)
            ResetNotice = "Saved choices that no longer exist were reset to their defaults. Review them and press Save to keep the change.\n"
                + string.Join("\n", container.ResetNotices);
    }

    public string Title { get; } = "Script Options";
    public string? ResetNotice { get; }
    public IOptionContainer Container { get; set; }
    public List<IOptionContainerItemViewModel> Options { get; }
    public List<OptionCategoryGroup> GroupedOptions { get; }

    [ObservableProperty]
    private IOptionContainerItemViewModel? _selectedOption;

    public void ResetAllToDefaults()
    {
        foreach (var opt in Options)
        {
            if (opt is OptionContainerItemViewModel item)
                item.ResetToDefault();
        }
    }

    public bool HasEquipmentOptions => Options
        .OfType<OptionContainerItemViewModel>()
        .Any(o => o.IsText && TryParseEquipmentSpec(o, out _, out _, out _));

    /// <summary>
    /// Auto-fills text options that ask for equipment by slot + enhancement/proc (e.g. "Helm: Forge",
    /// "Weapon: Elysium", "Absolution: Cape") using items currently in Inventory (and Bank if loaded).
    /// Returns (filledCount, totalEquipmentOptions).
    /// </summary>
    public (int Filled, int Total) AutoFillEquipmentFromInventory(IReadOnlyList<InventoryItem> items, bool overwriteExisting = false)
    {
        int total = 0;
        int filled = 0;

        foreach (OptionContainerItemViewModel opt in Options.OfType<OptionContainerItemViewModel>())
        {
            if (!opt.IsText)
                continue;
            if (!TryParseEquipmentSpec(opt, out string slotGroup, out int? procId, out int? enhPatternId))
                continue;

            total++;
            if (!overwriteExisting && !string.IsNullOrWhiteSpace(opt.TextValue))
                continue;

            InventoryItem? match = FindBestMatchingItem(items, slotGroup, procId, enhPatternId);
            if (match is not null && !string.IsNullOrWhiteSpace(match.Name))
            {
                opt.TextValue = match.Name;
                filled++;
            }
        }

        // If every equipment option already had text and overwriteExisting was false, do a refresh pass
        if (total > 0 && filled == 0 && !overwriteExisting)
            return AutoFillEquipmentFromInventory(items, overwriteExisting: true);

        return (filled, total);
    }

    private static InventoryItem? FindBestMatchingItem(IReadOnlyList<InventoryItem> items, string slotGroup, int? procId, int? enhPatternId)
    {
        InventoryItem? best = null;
        int bestScore = int.MinValue;

        for (int i = 0; i < items.Count; i++)
        {
            InventoryItem item = items[i];
            if (string.IsNullOrWhiteSpace(item.Name) || !MatchesSlot(item, slotGroup))
                continue;

            bool matched = procId.HasValue
                ? item.ProcID == procId.Value
                : enhPatternId.HasValue && item.EnhancementPatternID == enhPatternId.Value;

            if (!matched)
                continue;

            // Higher score wins: highest EnhancementLevel, prefer Equipped, preserve earlier (Inventory before Bank) order
            int score = (item.EnhancementLevel * 100) + (item.Equipped ? 50 : 0) - (i / 500);
            if (score > bestScore)
            {
                bestScore = score;
                best = item;
            }
        }

        return best;
    }

    private static bool MatchesSlot(InventoryItem item, string slotGroup)
    {
        string g = item.ItemGroup ?? string.Empty;
        return slotGroup switch
        {
            "he" => g.Equals("he", StringComparison.OrdinalIgnoreCase) || item.Category == ItemCategory.Helm,
            "ba" => g.Equals("ba", StringComparison.OrdinalIgnoreCase) || item.Category == ItemCategory.Cape,
            "co" => g.Equals("co", StringComparison.OrdinalIgnoreCase) || item.Category == ItemCategory.Armor,
            "Weapon" => g.Equals("Weapon", StringComparison.OrdinalIgnoreCase) || IsWeaponCategory(item.Category),
            _ => false
        };
    }

    private static bool IsWeaponCategory(ItemCategory cat) => cat is
        ItemCategory.Sword or ItemCategory.Axe or ItemCategory.Dagger or ItemCategory.Gun or
        ItemCategory.HandGun or ItemCategory.Rifle or ItemCategory.Bow or ItemCategory.Mace or
        ItemCategory.Gauntlet or ItemCategory.Polearm or ItemCategory.Staff or ItemCategory.Wand or ItemCategory.Whip;

    private static bool TryParseEquipmentSpec(OptionContainerItemViewModel opt, out string slotGroup, out int? procId, out int? enhPatternId)
    {
        slotGroup = string.Empty;
        procId = null;
        enhPatternId = null;

        string text = $"{opt.Option.DisplayName} {opt.Option.Name} {opt.Option.Description}".ToLowerInvariant();

        if (text.Contains("helm"))
            slotGroup = "he";
        else if (text.Contains("cape"))
            slotGroup = "ba";
        else if (text.Contains("weapon") || text.Contains("wep") || text.Contains("sword") || text.Contains("staff"))
            slotGroup = "Weapon";
        else if (text.Contains("armor"))
            slotGroup = "co";
        else
            return false;

        // 1. Check specific Weapon Procs (Forge & Awe) first
        if (text.Contains("ravenous")) procId = 15;
        else if (text.Contains("dauntless")) procId = 14;
        else if (text.Contains("praxis")) procId = 13;
        else if (text.Contains("elysium")) procId = 12;
        else if (text.Contains("acheron")) procId = 11;
        else if (text.Contains("arcana")) procId = 10;
        else if (text.Contains("valiance")) procId = 9;
        else if (text.Contains("smite")) procId = 8;
        else if (text.Contains("lacerate")) procId = 7;
        else if (text.Contains("powerword") || text.Contains("pwd")) procId = 6;
        else if (text.Contains("mana vamp") || text.Contains("manavamp")) procId = 5;
        else if (text.Contains("health vamp") || text.Contains("healthvamp")) procId = 4;
        else if (text.Contains("awe blast") || text.Contains("aweblast")) procId = 3;
        else if (text.Contains("spiral carve") || text.Contains("spiralcarve")) procId = 2;

        if (procId.HasValue)
            return true;

        // 2. Check specific Forge Helm/Cape enhancements before generic "forge"
        if (text.Contains("hearty")) enhPatternId = 32;
        else if (text.Contains("lament")) enhPatternId = 30;
        else if (text.Contains("penitence")) enhPatternId = 29;
        else if (text.Contains("anima")) enhPatternId = 28;
        else if (text.Contains("pneuma")) enhPatternId = 27;
        else if (text.Contains("examen")) enhPatternId = 26;
        else if (text.Contains("vim")) enhPatternId = 25;
        else if (text.Contains("vainglory")) enhPatternId = 24;
        else if (text.Contains("depths")) enhPatternId = 23;
        else if (text.Contains("avarice")) enhPatternId = 12;
        else if (text.Contains("absolution")) enhPatternId = 11;
        else if (text.Contains("forge")) enhPatternId = 10;
        else if (text.Contains("lucky") || text.Contains("luck")) enhPatternId = 9;
        else if (text.Contains("spellbreaker")) enhPatternId = 8;
        else if (text.Contains("healer")) enhPatternId = 7;
        else if (text.Contains("wizard") || text.Contains("wiz")) enhPatternId = 6;
        else if (text.Contains("hybrid")) enhPatternId = 5;
        else if (text.Contains("armsman")) enhPatternId = 4;
        else if (text.Contains("thief")) enhPatternId = 3;
        else if (text.Contains("fighter")) enhPatternId = 2;
        else if (text.Contains("adventurer")) enhPatternId = 1;

        return enhPatternId.HasValue;
    }
}
