using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using Meitou.Simulation.Production;

namespace RationPouch;

internal static class RationPouchWindow
{
    public const string ScreenId = "rationpouch_bag";

    private static string? _pendingToggleKey;
    private static readonly Dictionary<Type, FieldInfo?> PlayerFieldCache = new();

    public static void RequestOpen(string key)
    {
        _pendingToggleKey = key;
    }

    public static PlayerInterface? GetPlayer(object instance)
    {
        var type = instance.GetType();
        if (!PlayerFieldCache.TryGetValue(type, out var field))
        {
            field = AccessTools.GetDeclaredFields(type)
                .FirstOrDefault(f => f.FieldType == typeof(PlayerInterface));
            PlayerFieldCache[type] = field;
        }

        return field?.GetValue(instance) as PlayerInterface;
    }

    public static void Sync(PlayerInterface player)
    {
        if (player.FaithfulScreens is null || player.InventoryWindows.BagLayout is not { } layout)
            return;

        if (!player.FaithfulScreens.IsRegistered(ScreenId))
            player.FaithfulScreens.Register(ScreenId, layout);

        if (_pendingToggleKey is not { } key) return;
        _pendingToggleKey = null;

        if (player.FaithfulScreens.IsOpen(ScreenId) && BeltContainerSystem.ActiveKey == key)
        {
            player.FaithfulScreens.Close(ScreenId);
        }
        else
        {
            BeltContainerSystem.SetActiveKey(key);
            player.FaithfulScreens.Open(ScreenId);
        }
    }

    public static MachineSnapshot? ToMachineSnapshot(string key)
    {
        if (BeltContainerSystem.CachedView is not { } view || view.Key != key)
            return null;

        var items = view.Items
            .Select(i => new InventoryItemView(
                i.Index, i.Record, i.Name, "main",
                i.X, i.Y, i.Width, i.Height, i.Quantity, i.Weight, i.Quality)
            {
                Material = i.Material,
                Charge = i.Charge,
                Colour = i.Colour,
                Rotated = i.Rotated
            })
            .ToArray();

        var grid = new InventoryView(view.Width, view.Height, 0, 0, items);
        return new MachineSnapshot(
            key, RationPouchMod.PouchRecordId, [], null, grid, null, 0, 0, 0)
        {
            IsContainer = true
        };
    }
}

[HarmonyPatch(typeof(ScreenRouter), "BindFeatureScreen")]
internal static class ScreenRouterBindPatch
{
    static bool Prefix(object __instance, string id, string screen, UiBindings b)
    {
        if (RationPouchWindow.GetPlayer(__instance) is not { } player) return true;

        if (screen != RationPouchWindow.ScreenId) return true;

        var view = BeltContainerSystem.CachedView;
        b.Text["Root"] = "RATION POUCH";
        b.Hidden.Add("TypeText");
        b.Hidden.Add("CapacityText");
        b.Hidden.Add("ArrangeButton");

        if (view is not null)
            player.InventoryLayout.BindContainerGeometry(screen, b, view.Width, view.Height);

        b.TemplateScale = player.UiScale;
        return false;
    }
}

[HarmonyPatch(typeof(ScreenRouter), "AddFeatureContent")]
internal static class ScreenRouterContentPatch
{
    static bool Prefix(object __instance, string id, List<UiControl> controls, ref bool __result)
    {
        if (id != RationPouchWindow.ScreenId) return true;
        __result = true;

        if (RationPouchWindow.GetPlayer(__instance) is not { } player) return false;
        if (BeltContainerSystem.CachedView is not { } view || BeltContainerSystem.ActiveKey is not { } key)
            return false;

        player.InventoryLayout.ArrangeContainerGrid(id, controls);
        if (controls.FirstOrDefault(c => c.Name == "backpack_content") is not { } slot)
            return false;

        var area = slot.Bounds;
        foreach (var item in view.Items)
        {
            if (player.InventoryWindows.Lifted(ItemOwner.AtSite(key), 1000 + item.Index))
                continue;

            player.ItemCells.AddItemCell(
                controls,
                $"machine-item-{item.Index}",
                new(
                    area.X + item.X * area.Width / view.Width,
                    area.Y + item.Y * area.Height / view.Height,
                    item.Width * area.Width / view.Width,
                    item.Height * area.Height / view.Height),
                item.Record,
                item.Material,
                item.Name,
                item.Quantity,
                null,
                "MachineItem",
                1000 + item.Index,
                slot.Bounds.Intersect(slot.Clip ?? slot.Bounds),
                charge: item.Charge,
                colour: item.Colour,
                rotated: item.Rotated);
        }

        return false;
    }
}

[HarmonyPatch(typeof(InventoryWindows), "WindowOf")]
internal static class InventoryWindowOfPatch
{
    static bool Prefix(string screen, ref ItemOwner? __result)
    {
        if (screen != RationPouchWindow.ScreenId) return true;
        __result = BeltContainerSystem.ActiveKey is { } key ? ItemOwner.AtSite(key) : null;
        return false;
    }
}

[HarmonyPatch(typeof(InventoryWindows), "SectionsOf")]
internal static class InventorySectionsOfPatch
{
    static bool Prefix(string screen, ref (string Widget, string Section)[] __result)
    {
        if (screen != RationPouchWindow.ScreenId) return true;
        __result = [("backpack_content", "main")];
        return false;
    }
}

[HarmonyPatch(typeof(InventoryWindows), "SourceWindowOpen")]
internal static class InventorySourceWindowOpenPatch
{
    static void Postfix(object __instance, ItemOwner from, ref bool __result)
    {
        if (__result) return;
        if (RationPouchWindow.GetPlayer(__instance) is not { } player) return;

        if (from.Holder == ItemHolder.Site
            && from.Site == BeltContainerSystem.ActiveKey
            && player.FaithfulScreens.IsOpen(RationPouchWindow.ScreenId))
        {
            __result = true;
        }
    }
}

[HarmonyPatch(typeof(InventoryWindows), "GridOf")]
internal static class InventoryGridOfPatch
{
    static bool Prefix(ItemOwner window, string section, ref (int Columns, int Rows) __result)
    {
        if (window.Holder != ItemHolder.Site || section != "main") return true;
        if (!window.Site.StartsWith(BeltContainerSystem.KeyPrefix, StringComparison.Ordinal)) return true;

        if (BeltContainerSystem.CachedView is { } view && view.Key == window.Site)
        {
            __result = (view.Width, view.Height);
            return false;
        }

        return true;
    }
}

[HarmonyPatch(typeof(ProductionWindows), "SiteOf")]
internal static class ProductionSiteOfPatch
{
    static bool Prefix(string screen, ref string? __result)
    {
        if (screen != RationPouchWindow.ScreenId) return true;
        __result = BeltContainerSystem.ActiveKey;
        return false;
    }
}

[HarmonyPatch(typeof(ProductionWindows), "Machine")]
internal static class ProductionMachinePatch
{
    static bool Prefix(string? site, ref MachineSnapshot? __result)
    {
        if (site is null || !site.StartsWith(BeltContainerSystem.KeyPrefix, StringComparison.Ordinal))
            return true;

        __result = RationPouchWindow.ToMachineSnapshot(site);
        return false;
    }
}

internal readonly record struct OpenSwap(bool Active, string? Previous);

[HarmonyPatch(typeof(HeldItems), "LiftFromSite")]
internal static class HeldItemsLiftFromSitePatch
{
    static void Prefix(PlayerSeat seat, LiftItem lift, out OpenSwap __state)
    {
        if (lift.From.Site.StartsWith(BeltContainerSystem.KeyPrefix, StringComparison.Ordinal))
        {
            __state = new OpenSwap(true, seat.OpenContainer);
            seat.OpenContainer = lift.From.Site;
            return;
        }

        __state = default;
    }

    static void Postfix(World world, PlayerSeat seat, OpenSwap __state)
    {
        if (__state.Active)
            seat.OpenContainer = __state.Previous;

        if (BeltContainerSystem.ActiveKey is { } key)
            BeltContainerSystem.RefreshSnapshot(world, key);
    }
}

[HarmonyPatch(typeof(HeldItems), "Resolve")]
internal static class HeldItemsResolvePatch
{
    static void Prefix(PlayerSeat seat, PlaceHeld place, out OpenSwap __state)
    {
        if (place.Into.Holder == ItemHolder.Site
            && place.Into.Site.StartsWith(BeltContainerSystem.KeyPrefix, StringComparison.Ordinal))
        {
            __state = new OpenSwap(true, seat.OpenContainer);
            seat.OpenContainer = place.Into.Site;
            return;
        }

        __state = default;
    }

    static void Postfix(PlayerSeat seat, OpenSwap __state)
    {
        if (__state.Active)
            seat.OpenContainer = __state.Previous;
    }
}

[HarmonyPatch(typeof(HeldItems), "KeepHeld")]
internal static class HeldItemsKeepHeldPatch
{
    static void Prefix(PlayerSeat seat, out OpenSwap __state)
    {
        if (seat.Held is { } held
            && held.From.Holder == ItemHolder.Site
            && held.From.Site.StartsWith(BeltContainerSystem.KeyPrefix, StringComparison.Ordinal))
        {
            __state = new OpenSwap(true, seat.OpenContainer);
            seat.OpenContainer = held.From.Site;
            return;
        }

        __state = default;
    }

    static void Postfix(PlayerSeat seat, OpenSwap __state)
    {
        if (__state.Active)
            seat.OpenContainer = __state.Previous;
    }
}

[HarmonyPatch(typeof(HeldItems), "Place")]
internal static class HeldItemsPlacePostfixPatch
{
    static void Postfix(World world)
    {
        if (BeltContainerSystem.ActiveKey is { } key)
            BeltContainerSystem.RefreshSnapshot(world, key);
    }
}

[HarmonyPatch(typeof(HeldItems), "ReturnHeldItem")]
internal static class HeldItemsReturnPostfixPatch
{
    static void Postfix(World world)
    {
        if (BeltContainerSystem.ActiveKey is { } key)
            BeltContainerSystem.RefreshSnapshot(world, key);
    }
}

[HarmonyPatch(typeof(PlayerInterface), "ArrangeUi")]
internal static class PlayerInterfaceArrangeUiPatch
{
    static void Prefix(PlayerInterface __instance)
    {
        RationPouchWindow.Sync(__instance);
    }
}

[HarmonyPatch(typeof(WorldMap), "WindowRightClick")]
internal static class WindowRightClickPatch
{
    static bool Prefix(object __instance, string screen, UiControl control, bool shift, ref bool __result)
    {
        if (RationPouchWindow.GetPlayer(__instance) is not { } player) return true;
        if (BeltContainerSystem.ActiveKey is not { } pouchKey) return true;
        if (!player.FaithfulScreens.IsOpen(RationPouchWindow.ScreenId)) return true;

        var lead = player.InventoryWindows.InventoryOwner();
        if (lead is not { ItemGrid: { } grid }) return true;

        bool bagShown = player.InventoryWindows.BagShown(lead.Id);
        var fromPouch = ItemOwner.AtSite(pouchKey);
        var toChar = ItemOwner.Of(lead.Id);

        // 0. Si el clic derecho es sobre la propia cangurera en el cinturón -> abrir/cerrar, nunca moverla dentro de sí misma
        if (screen is "inventory" or "bag"
            && control.Properties.TryGetValue("InventoryItem", out var selfIdxStr)
            && int.TryParse(selfIdxStr, CultureInfo.InvariantCulture, out int selfAt)
            && grid.Items.FirstOrDefault(i => i.Index == selfAt) is { } selfItem
            && selfItem.Section == "belt"
            && selfItem.Record == RationPouchMod.PouchRecordId)
        {
            RationPouchWindow.RequestOpen(pouchKey);
            __result = true;
            return false;
        }

        // 1. Clic derecho DENTRO de RATION POUCH -> sacar al personaje (mochila si está abierta, si no inventario)
        if (screen == RationPouchWindow.ScreenId
            && control.Properties.TryGetValue("MachineItem", out var raw)
            && int.TryParse(raw, CultureInfo.InvariantCulture, out int code)
            && code >= 1000
            && BeltContainerSystem.CachedView is { } pouchView
            && pouchView.Items.FirstOrDefault(i => i.Index == code - 1000) is { } pItem)
        {
            if (FindSlotInCharacter(grid, pItem.Record, pItem.Width, pItem.Height, bagShown) is not var (section, cx, cy))
                return true;

            var token = new InventoryItemToken(pItem.Index, pItem.Record, "main", pItem.X, pItem.Y, pItem.Quantity, pItem.Quality);
            int moveCount = shift ? pItem.Quantity : 1;
            player.Say(new LiftItem(lead.Id, fromPouch, token, moveCount) { Tick = player.Session.CommandTick });
            player.Say(new PlaceHeld(toChar, section, cx, cy) { Tick = player.Session.CommandTick });
            __result = true;
            return false;
        }

        // 2. Clic derecho en inventario/mochila cuando NO hay storage abierto -> meter a RATION POUCH
        if (screen is "inventory" or "bag"
            && !player.FaithfulScreens.IsOpen("storage")
            && control.Properties.TryGetValue("InventoryItem", out var idxStr)
            && int.TryParse(idxStr, CultureInfo.InvariantCulture, out int at)
            && grid.Items.FirstOrDefault(i => i.Index == at) is { } item
            && InventoryCommands.IsMovableSection(item.Section)
            && BeltContainerSystem.CachedView is { } targetPouch
            && FindSlotInPouch(targetPouch, item.Record, item.Width, item.Height) is var (px, py))
        {
            int moveCount = shift ? item.Quantity : 1;
            player.Say(new LiftItem(lead.Id, toChar, InventoryItemToken.Of(item), moveCount) { Tick = player.Session.CommandTick });
            player.Say(new PlaceHeld(fromPouch, "main", px, py) { Tick = player.Session.CommandTick });
            __result = true;
            return false;
        }

        // 3. Clic derecho en STORAGE: si el personaje no tiene hueco ni stack disponible, continuar en RATION POUCH
        if (screen == "storage"
            && control.Properties.TryGetValue("MachineItem", out var storeRaw)
            && int.TryParse(storeRaw, CultureInfo.InvariantCulture, out int storeCode)
            && storeCode >= 1000
            && player.Production.SiteOf("storage") is { } storageSite
            && player.Production.Machine(storageSite)?.Storage?.Items.FirstOrDefault(i => i.Index == storeCode - 1000) is { } stored)
        {
            if (FindSlotInCharacter(grid, stored.Record, stored.Width, stored.Height, bagShown) is null
                && BeltContainerSystem.CachedView is { } pView
                && FindSlotInPouch(pView, stored.Record, stored.Width, stored.Height) is var (spx, spy))
            {
                int moveCount = shift ? stored.Quantity : 1;
                player.Say(new LiftItem(lead.Id, ItemOwner.AtSite(storageSite), InventoryItemToken.Of(stored), moveCount) { Tick = player.Session.CommandTick });
                player.Say(new PlaceHeld(fromPouch, "main", spx, spy) { Tick = player.Session.CommandTick });
                __result = true;
                return false;
            }
        }

        return true;
    }

    static (string Section, int X, int Y)? FindSlotInCharacter(InventoryView grid, string record, int w, int h, bool bagShown)
    {
        if (bagShown && grid.BagWidth > 0 && grid.BagHeight > 0)
        {
            if (FindEmptyCell(grid, "backpack_content", grid.BagWidth, grid.BagHeight, w, h) is { } bagPos)
                return ("backpack_content", bagPos.X, bagPos.Y);
        }

        // En el inventario normal buscamos siempre una celda libre para no chocar con stacks llenos de comida (límite 1)
        if (FindEmptyCell(grid, "main", grid.Width, grid.Height, w, h) is { } mainPos)
            return ("main", mainPos.X, mainPos.Y);

        return null;
    }

    static (int X, int Y)? FindEmptyCell(InventoryView grid, string section, int gw, int gh, int w, int h)
    {
        for (int y = 0; y <= gh - h; y++)
            for (int x = 0; x <= gw - w; x++)
                if (!grid.Items.Any(i => i.Section == section && x < i.X + i.Width && i.X < x + w && y < i.Y + i.Height && i.Y < y + h))
                    return (x, y);

        return null;
    }

    static (int X, int Y)? FindSlotInPouch(BeltContainerSystem.PouchSnapshot pouch, string record, int w, int h)
    {
        // Solo apilar si el stack existente todavía tiene espacio (< MaxStack)
        var existing = pouch.Items.FirstOrDefault(i => i.Record == record && i.Quantity < i.MaxStack);
        if (existing is not null) return (existing.X, existing.Y);

        for (int y = 0; y <= pouch.Height - h; y++)
            for (int x = 0; x <= pouch.Width - w; x++)
                if (!pouch.Items.Any(i => x < i.X + i.Width && i.X < x + w && y < i.Y + i.Height && i.Y < y + h))
                    return (x, y);

        return null;
    }
}