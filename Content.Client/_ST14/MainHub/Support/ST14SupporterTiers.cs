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

    public static readonly string[] Numerals = { "—", "I", "II", "III", "IV" };

    public static string NameOf(int tier)
    {
        return $"SPONSORSHIP {Numerals[tier]}";
    }
}
