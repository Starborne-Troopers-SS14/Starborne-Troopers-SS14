using System.Linq;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._ST14.Supporter;

/// <summary>
/// A small copy of a supporter's character. The server says whom it shows and every client draws that person by itself, so
/// everybody sees the same figurine, those who join later too
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(SharedST14FigurineSystem))]
public sealed partial class ST14FigurineComponent : Component
{
    /// <summary>
    /// The person it shows, null is the bare wooden dummy. Not a data field on purpose: a map file does not keep the
    /// person, the next round hands out a new figurine
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public ST14FigurineLook? Look;
}

/// <summary>
/// Whom a figurine shows: the body of a character and what it wears, nothing else of its profile
/// </summary>
[Serializable, NetSerializable]
public sealed class ST14FigurineLook(
    string name,
    ProtoId<SpeciesPrototype> species,
    Sex sex,
    HumanoidCharacterAppearance appearance,
    Dictionary<string, EntProtoId> gear) : IEquatable<ST14FigurineLook>
{
    public readonly string Name = name;
    public readonly ProtoId<SpeciesPrototype> Species = species;
    public readonly Sex Sex = sex;
    public readonly HumanoidCharacterAppearance Appearance = appearance;

    /// <summary>
    /// What is worn in each inventory slot
    /// </summary>
    public readonly Dictionary<string, EntProtoId> Gear = gear;

    public bool Equals(ST14FigurineLook? other)
    {
        if (other is null)
            return false;

        return ReferenceEquals(this, other) ||
               Name == other.Name &&
               Species == other.Species &&
               Sex == other.Sex &&
               Appearance.Equals(other.Appearance) &&
               Gear.Count == other.Gear.Count &&
               Gear.All(worn => other.Gear.TryGetValue(worn.Key, out var item) && item == worn.Value);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as ST14FigurineLook);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Species, Sex, Gear.Count);
    }
}
