using System.Numerics;
using Content.Server.Decals;
using Content.Server.Destructible;
using Content.Shared._ST14.Hellwalls;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Decals;
using Content.Shared.Destructible;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._ST14.Hellwalls;

/// <summary>
/// Counts how far a wall, stairs or a gate is broken and brings it down: the pieces of a gate and of stairs go with it by
/// themselves (<see cref="ST14HellGateSystem"/>, <see cref="ST14HellStairsSystem"/>), here every tile they stood on gets
/// its dust and debris
/// </summary>
public sealed partial class ST14BreakableWallSystem : SharedST14BreakableWallSystem
{
    /// <summary>
    /// The cracks grow in this many steps: one is a blow or two of a warrior, finer ones would only cost traffic
    /// </summary>
    private const float Steps = 128f;

    private static readonly EntProtoId Collapse = "ST14WallCollapse";

    private static readonly ProtoId<DecalPrototype>[] Debris =
    {
        "ST14WallDebris1",
        "ST14WallDebris2",
        "ST14WallDebris3",
        "ST14WallDebris4",
        "ST14WallDebris5",
        "ST14WallDebris6",
    };

    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private DestructibleSystem _destructible = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14BreakableWallComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ST14BreakableWallComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<ST14BreakableWallComponent, DestructionEventArgs>(OnDestruction);
    }

    /// <summary>
    /// A wall out of a saved sector comes with the damage it had
    /// </summary>
    private void OnStartup(Entity<ST14BreakableWallComponent> ent, ref ComponentStartup args)
    {
        UpdateWear(ent);
    }

    private void OnDamageChanged(Entity<ST14BreakableWallComponent> ent, ref DamageChangedEvent args)
    {
        UpdateWear(ent);
    }

    private void UpdateWear(Entity<ST14BreakableWallComponent> ent)
    {
        if (ent.Comp.Whole != null || !_destructible.TryGetDestroyedAt(ent.Owner, out var limit) || limit <= 0)
            return;

        // as floats: a FixedPoint2 knows only hundredths, and the first scratch is to show at once
        var gone = Damageable.GetTotalDamage(ent.Owner).Float() / limit.Value.Float();
        SetWear(ent, Math.Clamp(MathF.Ceiling(gone * Steps) / Steps, 0f, 1f));

        foreach (var piece in ent.Comp.Pieces)
        {
            if (TryComp<ST14BreakableWallComponent>(piece, out var comp))
                SetWear((piece, comp), ent.Comp.Wear);
        }
    }

    private void SetWear(Entity<ST14BreakableWallComponent> ent, float wear)
    {
        if (ent.Comp.Wear.Equals(wear))
            return;

        ent.Comp.Wear = wear;
        Dirty(ent);
    }

    /// <summary>
    /// Makes <paramref name="piece"/> a part of the gate or the stairs: blows at it hurt them, and it shows their cracks
    /// </summary>
    public void AddPiece(EntityUid whole, EntityUid piece)
    {
        if (!TryComp<ST14BreakableWallComponent>(whole, out var wall) || !TryComp<ST14BreakableWallComponent>(piece, out var part))
            return;

        wall.Pieces.RemoveAll(old => TerminatingOrDeleted(old));
        wall.Pieces.Add(piece);
        part.Whole = whole;
        part.Wear = wall.Wear;
        Dirty(piece, part);
    }

    /// <summary>
    /// The damage a wall keeps while the multitool has it as a blueprint: taking it down for a moment does not mend it
    /// </summary>
    public DamageSpecifier? GetDamage(EntityUid uid)
    {
        return HasComp<ST14BreakableWallComponent>(uid) && TryComp<DamageableComponent>(uid, out var damageable)
            ? Damageable.GetPositiveDamage((uid, damageable))
            : null;
    }

    private void OnDestruction(Entity<ST14BreakableWallComponent> ent, ref DestructionEventArgs args)
    {
        Crumble(Transform(ent).Coordinates);
        foreach (var piece in ent.Comp.Pieces)
        {
            if (!TerminatingOrDeleted(piece) && Transform(piece).Coordinates != Transform(ent).Coordinates)
                Crumble(Transform(piece).Coordinates);
        }
    }

    /// <summary>
    /// Dust and flying bits for everybody around, and some debris that stays on the ground
    /// </summary>
    private void Crumble(EntityCoordinates at)
    {
        Spawn(Collapse, at);

        // a decal is laid by its corner. It is not turned: the light on it comes from above
        var corner = at.Offset(new Vector2(-0.5f) + _random.NextVector2(0.2f));
        _decals.TryAddDecal(_random.Pick(Debris), corner, out _, cleanable: true);
    }
}
