using Content.Shared._ST14.Caves;
using Robust.Client.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.Client._ST14.Caves;

/// <summary>
/// The light of the sky falls into a cave through its way out and fades inwards. There is as much of it as the sky has at
/// the moment: a lot at noon, red at dusk, none by night
/// </summary>
public sealed partial class ST14CaveDaylightSystem : EntitySystem
{
    /// <summary>
    /// How strong the light is with the sky at its brightest
    /// </summary>
    private const float Noon = 2.6f;

    [Dependency] private PointLightSystem _lights = default!;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // only the ways out have a light, the arches on the surface do not
        var query = EntityQueryEnumerator<ST14CavePassageComponent, PointLightComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var light, out var xform))
        {
            var sky = TryComp<MapLightComponent>(xform.MapUid, out var above) ? above.AmbientLightColor : Color.Black;
            var brightness = MathF.Max(sky.R, MathF.Max(sky.G, sky.B));
            _lights.SetEnergy(uid, Noon * brightness, light);
            if (brightness > 0f)
                _lights.SetColor(uid, new Color(sky.R / brightness, sky.G / brightness, sky.B / brightness), light);
        }
    }
}
