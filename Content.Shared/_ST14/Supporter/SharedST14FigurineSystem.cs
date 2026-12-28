using System.Linq;
using Content.Shared._ST14.MainHub;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._ST14.Supporter;

/// <summary>
/// What the figurine of a character looks like. The server works it out for the thing in the game and the client for the
/// support screen, both the same way, so the screen shows what comes out in the round
/// </summary>
public abstract partial class SharedST14FigurineSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ST14FigurineComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<ST14FigurineComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Look is { } look)
            args.PushMarkup(Loc.GetString("st14-figurine-examine", ("name", FormattedMessage.EscapeText(look.Name))));
    }

    /// <summary>
    /// Only people get a figurine: a character of the hive is a caste and a number
    /// </summary>
    public static bool CanShow(HumanoidCharacterProfile character)
    {
        return !ST14CharacterSide.IsBug(character.Species);
    }

    public ST14FigurineLook GetLook(HumanoidCharacterProfile character, ICommonSession? player)
    {
        return new ST14FigurineLook(
            character.Name,
            character.Species,
            character.Sex,
            Copy(character.Appearance),
            GetGear(character, player));
    }

    /// <summary>
    /// The character editor changes markings in place, a look must stay what it was made of
    /// </summary>
    private static HumanoidCharacterAppearance Copy(HumanoidCharacterAppearance appearance)
    {
        return appearance.WithMarkings(appearance.Markings.ToDictionary(
            organ => organ.Key,
            organ => organ.Value.ToDictionary(layer => layer.Key, layer => new List<Marking>(layer.Value))));
    }

    /// <summary>
    /// The clothes the character comes in with: what was picked for its job goes first, the standard kit of the job fills
    /// the slots left free, as on landing
    /// </summary>
    private Dictionary<string, EntProtoId> GetGear(HumanoidCharacterProfile character, ICommonSession? player)
    {
        var gear = new Dictionary<string, EntProtoId>();
        if (!ProtoMan.Resolve(GetJob(character), out var job))
            return gear;

        var role = LoadoutSystem.GetJobPrototype(job.ID);
        if (ProtoMan.TryIndex<RoleLoadoutPrototype>(role, out var roleProto))
        {
            if (!character.Loadouts.TryGetValue(role, out var loadout))
            {
                loadout = new RoleLoadout(role);
                loadout.SetDefault(character, player, ProtoMan);
            }

            foreach (var group in roleProto.Groups)
            {
                if (!loadout.SelectedLoadouts.TryGetValue(group, out var selected))
                    continue;

                foreach (var pick in selected)
                {
                    if (!ProtoMan.TryIndex(pick.Prototype, out var kit))
                        continue;

                    if (ProtoMan.TryIndex(kit.StartingGear, out var set))
                        PutOn(gear, set);

                    PutOn(gear, kit);
                }
            }
        }

        if (ProtoMan.Resolve(job.StartingGear, out var standard))
            PutOn(gear, standard);

        return gear;
    }

    private void PutOn(Dictionary<string, EntProtoId> gear, IEquipmentLoadout kit)
    {
        foreach (var (slot, item) in kit.Equipment)
        {
            // a pistol in a pocket is not seen on a person, only clothes are
            if (ProtoMan.TryIndex(item, out var proto) && proto.HasComp<ClothingComponent>(Factory))
                gear.TryAdd(slot, item);
        }
    }

    /// <summary>
    /// The job the character wants most of those that come in clothes. Without any it is the basic job of its side, the one
    /// the war gives out
    /// </summary>
    private ProtoId<JobPrototype>? GetJob(HumanoidCharacterProfile character)
    {
        var wanted = character.JobPriorities
            .Where(p => p.Value != JobPriority.Never && ProtoMan.TryIndex(p.Key, out var job) &&
                        job is { JobEntity: null, StartingGear: not null })
            .OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key.Id, StringComparer.Ordinal)
            .Select(p => p.Key)
            .ToList();

        return wanted.Count > 0 ? wanted[0] : ST14CharacterSide.FallbackJob(ProtoMan, character.Species);
    }
}
