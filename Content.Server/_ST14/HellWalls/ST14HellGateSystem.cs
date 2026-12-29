using Content.Server._ST14.ZLevels.Core;
using Content.Shared._ST14.Hellwalls;
using Robust.Shared.Map.Components;

namespace Content.Server._ST14.Hellwalls;

public sealed partial class ST14HellGateSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private ST14BreakableWallSystem _breakable = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14HellGateComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ST14HellGateComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<ST14HellGateComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<ST14HellGateComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ST14ZLevelMapNetworkUpdatedEvent>(OnNetworkUpdated);
    }

    /// <summary>
    /// A saved sector comes without the parts, and nothing is initialised anew on it
    /// </summary>
    private void OnNetworkUpdated(ST14ZLevelMapNetworkUpdatedEvent args)
    {
        var query = AllEntityQuery<ST14HellGateComponent>();
        while (query.MoveNext(out var uid, out var gate))
        {
            if (gate.Spawned.Count == 0 && LifeStage(uid) >= EntityLifeStage.MapInitialized)
                Rebuild((uid, gate));
        }
    }

    private void OnMapInit(Entity<ST14HellGateComponent> ent, ref MapInitEvent args)
    {
        Rebuild(ent);
    }

    private void OnMove(Entity<ST14HellGateComponent> ent, ref MoveEvent args)
    {
        if (LifeStage(ent) < EntityLifeStage.MapInitialized || args.NewRotation == args.OldRotation)
            return;

        Rebuild(ent);
    }

    private void OnAnchorChanged(Entity<ST14HellGateComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (LifeStage(ent) < EntityLifeStage.MapInitialized || args.Detaching)
            return;

        Rebuild(ent);
    }

    private void OnShutdown(Entity<ST14HellGateComponent> ent, ref ComponentShutdown args)
    {
        ClearParts(ent);
    }

    private void Rebuild(Entity<ST14HellGateComponent> ent)
    {
        ClearParts(ent);

        var xform = Transform(ent);
        if (!xform.Anchored ||
            xform.GridUid is not { } gridUid ||
            !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        var facing = xform.LocalRotation.GetCardinalDir();
        var side = facing.GetClockwise90Degrees().ToIntVec();
        var origin = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);

        for (var i = 0; i < ent.Comp.Parts.Count; i++)
        {
            var coords = _map.GridTileToLocal(gridUid, grid, origin + side * i);
            var part = SpawnAttachedTo(ent.Comp.Parts[i], coords, rotation: facing.ToAngle());
            ent.Comp.Spawned.Add(part);
            _breakable.AddPiece(ent, part);
        }
    }

    private void ClearParts(Entity<ST14HellGateComponent> ent)
    {
        foreach (var part in ent.Comp.Spawned)
        {
            if (!TerminatingOrDeleted(part))
                QueueDel(part);
        }

        ent.Comp.Spawned.Clear();
    }
}
