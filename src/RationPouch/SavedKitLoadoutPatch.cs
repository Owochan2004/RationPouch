using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Saving;

namespace RationPouch;

[HarmonyPatch(typeof(SavedKit), nameof(SavedKit.LoadoutOf),
    typeof(FcsRecord), typeof(IReadOnlyList<SaveItem>), typeof(GameDatabase),
    typeof(int), typeof(GameRecord), typeof(IReadOnlySet<string>))]
internal static class SavedKitLoadoutPatch
{
    static void Postfix(
        IReadOnlyList<SaveItem> items,
        GameDatabase db,
        IReadOnlySet<string>? hiddenSlots,
        ref Loadout? __result)
    {
        if (__result is null) return;
        if (hiddenSlots is not null && hiddenSlots.Contains("belt")) return;

        foreach (var s in items)
        {
            if (s.Section != "belt" || s.BaseId != RationPouchMod.PouchRecordId) continue;
            if (db.Find(s.BaseId) is not { Type: FcsRecordType.Container } record) continue;

            __result.Clothing.Add(new LoadoutItem(record)
            {
                Quality = (int)s.Quality,
                Material = s.MaterialId.Length > 0 ? db.Find(s.MaterialId) : null,
                Colour = SavedKit.ColourOf(db, s.ColourId),
                Section = null
            });
        }
    }
}