using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Mapping;

/// <summary>
/// Our categories of the mapper's menus, in the order they are listed. The list opens on ours, the last entry shows
/// everything, SS14 content too
/// </summary>
public static class ST14SpawnCategories
{
    public static readonly ProtoId<EntityCategoryPrototype> All = "ST14All";

    public static readonly ProtoId<EntityCategoryPrototype>[] Entities =
    {
        All,
        "ST14Terrain",
        "ST14Cave",
        "ST14Structures",
        "ST14Markers",
        "ST14Hive",
        "ST14Weapons",
        "ST14Clothing",
        "ST14Medicine",
        "ST14Items",
    };

    public static readonly ProtoId<EntityCategoryPrototype>[] Decals =
    {
        All,
        "ST14DecalsSand",
        "ST14DecalsRocks",
        "ST14DecalsCracks",
        "ST14DecalsPlants",
        "ST14DecalsCave",
    };

    /// <summary>
    /// Fills a drop-down with the categories and "everything" after them; the id of an entry is its index
    /// </summary>
    public static void Fill(OptionButton button, ProtoId<EntityCategoryPrototype>[] categories, IPrototypeManager prototypes)
    {
        button.Clear();
        for (var i = 0; i < categories.Length; i++)
        {
            button.AddItem(Loc.GetString(prototypes.Index(categories[i]).Name ?? categories[i].Id), i);
        }

        button.AddItem(Loc.GetString("st14-spawn-category-everything"), categories.Length);
    }

    /// <summary>
    /// The category of an entry, null for "everything"
    /// </summary>
    public static ProtoId<EntityCategoryPrototype>? Get(ProtoId<EntityCategoryPrototype>[] categories, int id)
    {
        return id >= 0 && id < categories.Length ? categories[id] : (ProtoId<EntityCategoryPrototype>?) null;
    }
}
