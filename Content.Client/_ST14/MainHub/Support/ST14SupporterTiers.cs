namespace Content.Client._ST14.MainHub.Support;

/// <summary>
/// How the four Boosty sponsorships look in menus. Which one the player has is known to ST14SupporterClientSystem
/// </summary>
public static class ST14SupporterTiers
{
    public const int Max = 4;

    /// <summary>
    /// Accent of every tier: bronze, silver, gold and the red of the elite tier. Index 0 is "no subscription"
    /// </summary>
    public static readonly Color[] Colors =
    {
        Color.FromHex("#8A8478"), Color.FromHex("#D9935A"), Color.FromHex("#C9D4E0"), Color.FromHex("#F2C14E"), Color.FromHex("#EE6A55"),
    };

    /// <summary>
    /// The posters of the tiers: the paper, the rays on it and the band with the price
    /// </summary>
    public static readonly (Color Paper, Color Rays, Color Band)[] Posters =
    {
        (Color.FromHex("#23262B"), Color.FromHex("#31353C"), Color.FromHex("#4A4F58")),
        (Color.FromHex("#5A2C14"), Color.FromHex("#7D4522"), Color.FromHex("#A9622F")),
        (Color.FromHex("#22405F"), Color.FromHex("#355C84"), Color.FromHex("#4B7299")),
        (Color.FromHex("#6A4A10"), Color.FromHex("#946B1C"), Color.FromHex("#C2851F")),
        (Color.FromHex("#5A0F10"), Color.FromHex("#87201D"), Color.FromHex("#B3261E")),
    };

    public static readonly string[] Numerals = { "—", "I", "II", "III", "IV" };

    public static string NameOf(int tier)
    {
        return $"SPONSORSHIP {Numerals[tier]}";
    }
}
