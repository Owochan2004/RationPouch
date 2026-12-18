using Meitou.Modding;
using Meitou.Simulation;

namespace RationPouch;

public sealed class RationPouchMod : IMod
{
    public static float CraftTimeMultiplier { get; set; } = 3.0f;
    public static float MinCraftHours { get; set; } = 1.0f;
    public static bool AllowBeltContainers { get; set; } = true;
    public static int BeltMaxStack { get; set; } = 5;

    public static string PouchRecordId { get; set; } = "11-RationPouch.mod";

    public void Initialize(ModContext context)
    {
        context.Harmony.PatchAll(typeof(RationPouchMod).Assembly);

        context.AddSystem("ration_pouch_belt", _ => new BeltContainerSystem(), SystemAnchor.End);

        context.AddItemUse(PouchRecordId, use =>
        {
            BeltContainerSystem.RequestOpen(use.User);
            return true;
        });

        context.AddFrame(_ =>
        {
            while (BeltContainerSystem.TryDequeueOpen(out string key))
            {
                context.Interface.OpenContainer(key);
            }
        });
    }
}