using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Simulation.Items;
using Meitou.Simulation;
using Meitou.Simulation.Player;

namespace RationPouch;



internal static class BeltBagHelper
{
    private static readonly ConditionalWeakTable<Inventory, object> TrackedBeltBags = new();
    private static readonly object Marker = new();

    public const string PouchRecordId = "11-RationPouch.mod";
    private const string BeltSection = "belt";

    public static bool IsTracked(Inventory inv) => TrackedBeltBags.TryGetValue(inv, out _);

    public static Inventory? FindBeltBag(Inventory inv)
    {
        if (!RationPouchMod.AllowBeltContainers) return null;

        foreach (var item in inv.Items)
        {
            if (item.Section != BeltSection || item.Contents is not { } bag) continue;
            if (item.Record != PouchRecordId) continue;
            if (ReferenceEquals(bag, inv)) continue;

            TrackedBeltBags.AddOrUpdate(bag, Marker);
            return bag;
        }
        return null;
    }

    public static bool IsFood(ItemInstance item)
    {
        // Nunca aceptar contenedores ni la propia cangurera
        if (item.Contents is not null || item.Record == PouchRecordId)
            return false;

        return item.IsFood || item.ItemFunction is FeedSystem.FoodFunction or FeedSystem.RawFoodFunction;
    }
}

[HarmonyPatch(typeof(ItemUses), "Use")]
internal static class ItemUsesPatch
{
    private static bool Prefix(World world, QuickMoveItem quick, ref bool __result)
    {
        if (quick.Item.Record != BeltBagHelper.PouchRecordId) return true;

        // Si hay otro storage abierto (quick.Into != None), abrimos nuestra ventana igual
        // y evitamos que QuickMove intente guardar la cangurera en el storage.
        BeltContainerSystem.RequestOpen(quick.Character);
        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.LimitOf))]
internal static class InventoryLimitOfPatch
{
    private static void Postfix(Inventory __instance, ref int __result)
    {
        if (RationPouchMod.BeltMaxStack > 1 && BeltBagHelper.IsTracked(__instance))
        {
            if (__result >= 1 && __result < RationPouchMod.BeltMaxStack)
                __result = RationPouchMod.BeltMaxStack;
        }
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.HasRoomFor), new[] { typeof(ItemInstance), typeof(bool) })]
internal static class InventoryHasRoomForPatch
{
    [ThreadStatic] private static bool _routing;

    private static bool Prefix(Inventory __instance, ItemInstance item, ref bool __result)
    {
        if (_routing || !BeltBagHelper.IsFood(item)) return true;

        var bag = BeltBagHelper.FindBeltBag(__instance);
        if (bag is null || ReferenceEquals(item.Contents, bag)) return true;

        _routing = true;
        try
        {
            if (bag.HasRoomIn("main", item))
            {
                __result = true;
                return false;
            }
        }
        finally
        {
            _routing = false;
        }

        return true;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.Add))]
internal static class InventoryAddPatch
{
    [ThreadStatic] private static bool _routing;

    private static bool Prefix(Inventory __instance, ItemInstance item, ref bool __result)
    {
        if (_routing) return true;

        // Si alguien intenta hacer Add() directo sobre la cangurera con algo que no es comida, bloquear
        if (BeltBagHelper.IsTracked(__instance))
        {
            if (!BeltBagHelper.IsFood(item))
            {
                __result = false;
                return false;
            }
            return true;
        }

        if (!BeltBagHelper.IsFood(item)) return true;

        var bag = BeltBagHelper.FindBeltBag(__instance);
        if (bag is null || ReferenceEquals(item.Contents, bag)) return true;

        _routing = true;
        try
        {
            if (bag.AddTo("main", item))
            {
                __result = true;
                return false;
            }
        }
        finally
        {
            _routing = false;
        }

        return true;
    }
}

// Bloquear AddTo y HasRoomIn para que dentro de la cangurera SOLO entre comida
[HarmonyPatch(typeof(Inventory), nameof(Inventory.AddTo))]
internal static class InventoryAddToPatch
{
    private static bool Prefix(Inventory __instance, ItemInstance item, ref bool __result)
    {
        if (!BeltBagHelper.IsTracked(__instance)) return true;
        if (BeltBagHelper.IsFood(item)) return true;

        __result = false;
        return false;
    }
}

[HarmonyPatch(typeof(Inventory), nameof(Inventory.HasRoomIn))]
internal static class InventoryHasRoomInPatch
{
    private static bool Prefix(Inventory __instance, ItemInstance item, ref bool __result)
    {
        if (!BeltBagHelper.IsTracked(__instance)) return true;
        if (BeltBagHelper.IsFood(item)) return true;

        __result = false;
        return false;
    }
}

// Bloquear arrastrar manualmente (drag & drop) cualquier cosa que no sea comida hacia la cangurera
[HarmonyPatch(typeof(InventoryCommands), "TransferAsLying")]
internal static class InventoryTransferPatch
{
    private static bool Prefix(Inventory from, InventoryItemToken token, Inventory into, string section, ref bool __result)
    {
        var target = section == "backpack_content" ? into.Backpack?.Contents : into;
        if (target is null || !BeltBagHelper.IsTracked(target)) return true;

        var item = from.All().ElementAtOrDefault(token.Index);
        if (item is null || !BeltBagHelper.IsFood(item))
        {
            __result = false;
            return false;
        }

        return true;
    }
}