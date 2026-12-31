using System.Numerics;
using Content.Shared._ST14.Hive.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Hive;

/// <summary>
/// The spikes of the shard: where the server says they break out this client puts a few pieces of the drawn cluster, picked
/// and placed by the number of the place, so they look the same to everybody. Each shard in flight is one of the three drawn
/// </summary>
public sealed partial class ST14SpikesVisualsSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly EntProtoId Piece = "ST14SpikePiece";
    private static readonly EntProtoId Dust = "ST14SpikeDust";

    /// <summary>
    /// How many different pieces and shards are drawn
    /// </summary>
    private const int Pieces = 6;
    public const int Shards = 3;

    /// <summary>
    /// How far from the middle the pieces stand, in tiles
    /// </summary>
    private const float Spread = 0.38f;

    private readonly List<Entity<ST14SpikesComponent>> _new = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14ShardLookComponent, ComponentStartup>(OnShard);
    }

    private void OnShard(Entity<ST14ShardLookComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.LayerSetRsiState((ent, sprite), 0, GetShard(ent.Owner.Id));
    }

    public static string GetShard(int number)
    {
        return $"shard_{Math.Abs(number) % Shards + 1}";
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _new.Clear();
        var query = EntityQueryEnumerator<ST14SpikesComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.Shown)
                _new.Add((uid, comp));
        }

        foreach (var ent in _new)
        {
            ent.Comp.Shown = true;
            Show(ent);
        }
    }

    private void Show(EntityUid spikes)
    {
        var xform = Transform(spikes);
        if (xform.MapUid is not { } map)
            return;

        var random = new Random(GetNetEntity(spikes).Id);
        var middle = _transform.GetWorldPosition(xform);
        SpawnAtPosition(Dust, new EntityCoordinates(map, middle));

        // evenly round the middle, so they do not stand in each other
        var count = random.Next(2, 4);
        var turn = random.NextSingle() * MathF.Tau;
        var first = random.Next(Pieces);
        for (var i = 0; i < count; i++)
        {
            var way = turn + MathF.Tau * i / count;
            var off = new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * Spread * (0.6f + 0.4f * random.NextSingle());
            var piece = SpawnAtPosition(Piece, new EntityCoordinates(map, middle + off));
            if (TryComp<SpriteComponent>(piece, out var sprite))
                _sprite.LayerSetRsiState((piece, sprite), 0, $"spike_{(first + i * 2) % Pieces + 1}");
        }
    }
}
