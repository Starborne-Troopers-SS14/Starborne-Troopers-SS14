using Content.Shared._ST14.Weapons;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Client._ST14.Weapons;

/// <summary>
/// Lets a muzzle flash light up what lies in the dark: a cave, a night, a room under a roof
/// </summary>
public sealed partial class ST14MuzzleLightSystem : EntitySystem
{
    [Dependency] private PointLightSystem _lights = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedRoofSystem _roof = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ST14MuzzleLightComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<ST14MuzzleLightComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<PointLightComponent>(ent, out var light))
            return;

        var dark = 1f - Daylight(Transform(ent));
        _lights.SetRadius(ent, MathHelper.Lerp(light.Radius, ent.Comp.DarkRadius, dark), light);
        _lights.SetEnergy(ent, MathHelper.Lerp(light.Energy, ent.Comp.DarkEnergy, dark), light);
        // it does not shine through the rock into the next cave. By day nobody can tell, and there are many of them
        if (dark > 0.5f)
            _lights.SetCastShadows(ent, true, light);
    }

    /// <summary>
    /// How light it is somewhere without any lamps, from 0 to 1
    /// </summary>
    private float Daylight(TransformComponent xform)
    {
        var sky = TryComp<MapLightComponent>(xform.MapUid, out var light) ? light.AmbientLightColor : Color.White;
        if (xform.GridUid is { } uid && TryComp<MapGridComponent>(uid, out var grid) && TryComp<RoofComponent>(uid, out var roof))
            sky = _roof.GetColor((uid, grid, roof), _map.TileIndicesFor(uid, grid, xform.Coordinates)) ?? sky;

        return Math.Clamp(MathF.Max(sky.R, MathF.Max(sky.G, sky.B)), 0f, 1f);
    }
}
