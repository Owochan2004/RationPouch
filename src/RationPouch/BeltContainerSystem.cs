using System.Collections.Concurrent;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;

namespace RationPouch;

internal sealed class BeltContainerSystem : ITickSystem, IContainerSource, IWorldReady
{
    public const string KeyPrefix = "rationpouch_belt:";
    public const string WindowId = "pouch";
    private const string MeshKey = "rationpouch_belt_mesh";

    private static readonly ConcurrentQueue<string> PendingOpens = new();

    private static string? _lastContainerLog;
    private static string? _lastReachesLog;

    // Clave del contenedor que está mostrando actualmente la ventana propia
    public static string? ActiveKey { get; private set; }

    public static void RequestOpen(CharacterId character)
    {
        PendingOpens.Enqueue($"{KeyPrefix}{character.Slot}:{character.Generation}");
    }

    public static bool TryDequeueOpen(out string key) => PendingOpens.TryDequeue(out key!);

    public static void SetActiveKey(string? key) => ActiveKey = key;

    public void Ready(World world, bool fromSave) => RefreshVisuals(world);

    public void SlowWorld(World world)
    {
        RefreshVisuals(world);
        if (ActiveKey is { } key)
            Container(world, key);
    }

    private static void RefreshVisuals(World world)
    {
        var table = world.Characters;
        var state = table.Next;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!state[i].Alive || table.Cold(i) is not { } cold) continue;
            cold.RemoveBoneMesh(MeshKey);
        }
    }

    private static bool TryParseKey(string key, out CharacterId id)
    {
        id = CharacterId.None;
        if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal)) return false;

        var parts = key.AsSpan(KeyPrefix.Length).ToString().Split(':');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], out int slot) || !int.TryParse(parts[1], out int gen)) return false;

        id = new CharacterId(slot, gen);
        return true;
    }

    public Fixture? Container(World world, string key)
    {
        if (!TryParseKey(key, out var id)) return null;

        var table = world.Characters;
        if (!table.TryResolveNext(id, out int slot))
        {
            LogContainerOnce($"Container({key}): TryResolveNext falló");
            return null;
        }

        if (table.Cold(slot)?.Inventory is not { } own)
        {
            LogContainerOnce($"Container({key}): Cold/Inventory null en slot={slot}");
            return null;
        }

        var bag = BeltBagHelper.FindBeltBag(own);
        if (bag is null)
        {
            LogContainerOnce($"Container({key}): bag null en slot={slot}");
            return null;
        }

        LogContainerOnce(
            $"Container({key}): ok | size={bag.Width}x{bag.Height}, items={bag.Items.Count}, " +
            $"limited={bag.Limited}, hasBackpack={bag.Backpack is not null}"
        );

        var items = bag.Items
        .Select((item, idx) => new PouchItemSnapshot(
            idx, item.Record, item.ShownName(), item.MaterialId, item.Quantity,
            item.X, item.Y, item.Width, item.Height, item.UnitWeight, item.Quality,
            item.ChargeFraction, item.ColourId, item.Rotated, bag.LimitOf(item)))
        .ToArray();

        _cachedView = new PouchSnapshot(key, bag.Width, bag.Height, "", items);

        return new Fixture
        {
            Id = key,
            Building = key,
            RecordId = RationPouchMod.PouchRecordId,
            Kind = FixtureKind.Container,
            Contents = bag,
            Owner = table.Cold(slot)!.Faction,
            Position = table.Next[slot].Position
        };
    }

    public bool Reaches(World world, int slot, string key)
    {
        if (!TryParseKey(key, out var id)) return false;

        var actor = world.Characters.IdOf(slot);
        bool reaches = actor == id;

        string msg = $"Reaches({key}): slot={slot}, actor={actor}, target={id} => {reaches}";
        if (msg != _lastReachesLog)
        {
            _lastReachesLog = msg;
            Console.WriteLine($"mod       RationPouch: {msg}");
        }

        return reaches;
    }

    private static void LogContainerOnce(string msg)
    {
        if (msg == _lastContainerLog) return;
        _lastContainerLog = msg;
        Console.WriteLine($"mod       RationPouch: {msg}");
    }

    public sealed record PouchItemSnapshot(
    int Index, string Record, string Name, string Material, int Quantity,
    int X, int Y, int Width, int Height, float Weight, float Quality,
    float? Charge, string Colour, bool Rotated, int MaxStack);

    public sealed record PouchSnapshot(
        string Key, int Width, int Height, string OwnerFaction,
        IReadOnlyList<PouchItemSnapshot> Items);

    private static volatile PouchSnapshot? _cachedView;
    public static PouchSnapshot? CachedView => _cachedView;

    public static void RefreshSnapshot(World world, string key)
    {
        if (!TryParseKey(key, out var id)) return;
        if (!world.Characters.TryResolveNext(id, out int slot)) return;
        if (world.Characters.Cold(slot)?.Inventory is not { } own) return;
        if (BeltBagHelper.FindBeltBag(own) is not { } bag) return;

        var items = bag.Items
        .Select((item, idx) => new PouchItemSnapshot(
            idx, item.Record, item.ShownName(), item.MaterialId, item.Quantity,
            item.X, item.Y, item.Width, item.Height, item.UnitWeight, item.Quality,
            item.ChargeFraction, item.ColourId, item.Rotated, bag.LimitOf(item)))
        .ToArray();

        _cachedView = new PouchSnapshot(key, bag.Width, bag.Height, "", items);
    }
    
}
