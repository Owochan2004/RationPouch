using HarmonyLib;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;

namespace RationPouch;

[HarmonyPatch(typeof(FeedSystem), "CarriesFood")]
internal static class FeedSystemCarriesFoodPatch
{
    private static void Postfix(CharacterCold cold, RaceData race, bool animal, ref bool __result)
    {
        if (__result || cold.Inventory is null) return;

        var bag = BeltBagHelper.FindBeltBag(cold.Inventory);
        if (bag is not null && FeedSystem.Best(bag.Items, race, animal) is not null)
        {
            __result = true;
        }
    }
}

[HarmonyPatch(typeof(FeedSystem), "HoldsFood")]
internal static class FeedSystemHoldsFoodPatch
{
    private static void Postfix(CharacterCold cold, ref bool __result)
    {
        if (__result || cold.Inventory is null) return;

        var bag = BeltBagHelper.FindBeltBag(cold.Inventory);
        if (bag is null) return;

        bool animal = cold.Medical is { HasStatsObject: false };
        if (cold.Race is { } race)
        {
            if (FeedSystem.Best(bag.Items, race, animal) is not null)
                __result = true;
        }
        else if (FeedSystem.HasLiveFood(bag.Items, animal))
        {
            __result = true;
        }
    }
}

[HarmonyPatch(typeof(FeedSystem), nameof(FeedSystem.SlowWorld))]
internal static class FeedSystemSlowWorldPatch
{
    private static void Postfix(FeedSystem __instance, World world)
    {
        if (!world.Beat(__instance.Settings.CheckEveryTicks, TickPhases.Feed)) return;

        var table = world.Characters;
        var state = table.Next;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!state[i].Alive
                || table.Cold(i) is not { Medical: { Dead: false } med, Race: { } race, Inventory: { } own } cold
                || !FeedSystem.CanEat(world, race))
                continue;

            if (cold.Mouth is not null) continue;

            bool animal = !med.HasStatsObject;
            if (animal && (SquadAiRules.For(world, cold) & SquadAi.Feed) == 0) continue;
            if (!FeedSystem.WantsFood(world, cold, med) || med.Fed > 0 || !(med.Hunger < FeedSystem.HungryBelow)) continue;

            var bag = BeltBagHelper.FindBeltBag(own);
            if (bag is null) continue;

            var food = FeedSystem.Best(bag.Items, race, animal);
            if (food is not null)
                FeedSystem.Eat(world, i, med, bag, food, site: null);
        }
    }
}