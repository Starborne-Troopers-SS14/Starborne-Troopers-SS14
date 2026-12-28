using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Camera;

/// <summary>
/// How far around the camera the world is loaded, picked in the graphics options
/// </summary>
public enum ST14WorldRangeLevel : byte
{
    /// <summary>
    /// The least the engine loads, whatever the screen: on a wide one things come and go at its sides. For weak computers
    /// and slow connections
    /// </summary>
    Economy,

    /// <summary>
    /// All that is on the screen and a little more, so that nothing appears or vanishes in sight
    /// </summary>
    Normal,

    /// <summary>
    /// Room for whoever moves fast or has a slow connection
    /// </summary>
    Far,

    Farthest,
}

/// <summary>
/// The sizes the loading of the world is worked out from, all in tiles
/// </summary>
public static class ST14WorldRange
{
    /// <summary>
    /// How far a drawing reaches from the tile its thing stands on, to a side and up or down. A mountain that stands
    /// outside of the screen is still seen in it
    /// </summary>
    public const float DrawnAside = 3.5f;
    public const float DrawnUp = 6.5f;

    /// <summary>
    /// How much further than the screen the world is loaded: what comes into view has to arrive before
    /// </summary>
    public static float Ahead(ST14WorldRangeLevel level)
    {
        return level switch
        {
            ST14WorldRangeLevel.Far => 10f,
            ST14WorldRangeLevel.Farthest => 16f,
            _ => 4f,
        };
    }
}

/// <summary>
/// A player asks the server to load everything this many tiles around their camera, 0 for no more than the engine does by
/// itself
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14WorldRangeRequestEvent(float tiles) : EntityEventArgs
{
    public readonly float Tiles = tiles;
}
