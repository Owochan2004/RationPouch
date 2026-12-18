using HarmonyLib;
using Meitou.Simulation.Production;

namespace RationPouch;

[HarmonyPatch(typeof(ProductionSystem), "CraftStep")]
internal static class CraftStepPatch
{
    private static void Prefix(ref float dt)
    {
        float mult = RationPouchMod.CraftTimeMultiplier;
        if (mult > 0.01f && MathF.Abs(mult - 1.0f) > 0.0001f)
        {
            dt /= mult;
        }
    }
}