namespace Content.Server._ST14;

/// <summary>
/// Components ST14 removed that sector saves written before the removal may still carry.
/// Unlike <see cref="Entry.IgnoredComponents"/> they exist on neither side, so they live apart:
/// the vanilla list must only hold components the client still has.
/// </summary>
public static class ST14RetiredComponents
{
    public static readonly string[] List =
    {
        "ST14CallingMedic", // the medic marks over the wounded
    };
}
