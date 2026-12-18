using HarmonyLib;
using Meitou.Simulation.Items;
using Meitou.Simulation.Production;

namespace RationPouch;

[HarmonyPatch(typeof(ProductionSystem), "PutInStorage")]
internal static class PutInStoragePatch
{
    static bool Prefix(ItemInstance item, PutInMachine put, ref bool __result)
    {
        if (put.X < 0 && item.Section == "belt" && item.Record == RationPouchMod.PouchRecordId)
        {
            BeltContainerSystem.RequestOpen(put.Character);
            __result = false;
            return false;
        }

        return true;
    }
}