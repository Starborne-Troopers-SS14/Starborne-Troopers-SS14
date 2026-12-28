using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Supporter;

/// <summary>
/// Server tells a player their supporter tier, 0 is none and 1 to 4 are the Boosty sponsorships
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14SupporterTierEvent(int tier) : EntityEventArgs
{
    public const int MaxTier = 4;

    public readonly int Tier = tier;
}

/// <summary>
/// Client tells the server what it picked for its supporter perks. The server checks the tier before using any of it
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14PerkChoicesEvent(string oocColor, string ghostColor, string weapon, string nickname, int figurine) : EntityEventArgs
{
    public const int MaxNickname = 24;

    /// <summary>
    /// No markup, no line breaks and none of the quotes that go around the nickname
    /// </summary>
    public const string NotInNickname = "[]«»\"\n\r";

    /// <summary>
    /// The figurine shows the character the player has selected, not a fixed one
    /// </summary>
    public const int SelectedCharacter = -1;

    public readonly string OocColor = oocColor;
    public readonly string GhostColor = ghostColor;
    public readonly string Weapon = weapon;
    public readonly string Nickname = nickname;

    /// <summary>
    /// Slot of the character the figurine shows, <see cref="SelectedCharacter"/> follows the selection. Only the number
    /// comes from the client, the character is taken from the server's own copy
    /// </summary>
    public readonly int Figurine = figurine;
}
