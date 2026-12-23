using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._ST14.Mapping;

/// <summary>
/// Puts our categories on top of the engine's spawn windows as they open: a drop-down over the list of entities (F5) and
/// over the list of floors (F6). The engine filters the entities itself, by the category in a cvar
/// </summary>
public sealed partial class ST14SpawnCategoryUIController : UIController
{
    /// <summary>
    /// What our floors have in common in their ids
    /// </summary>
    public const string FloorPrefix = "ST14Floor";

    private const string DropDownName = "ST14SpawnCategory";

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _prototype = default!;

    public override void Initialize()
    {
        base.Initialize();

        // before the window is made: it builds its list right away
        _cfg.SetCVar(CVars.EntitiesCategoryFilter, ST14SpawnCategories.All.Id);
        UIManager.WindowRoot.OnChildAdded += OnWindowAdded;
    }

    private void OnWindowAdded(Control window)
    {
        switch (window)
        {
            case EntitySpawnWindow entities:
                AddTo(entities);
                break;
            case TileSpawnWindow tiles:
                AddTo(tiles);
                break;
        }
    }

    private void AddTo(EntitySpawnWindow window)
    {
        if (MakeDropDown(window.SearchBar) is not { } dropDown)
            return;

        ST14SpawnCategories.Fill(dropDown, ST14SpawnCategories.Entities, _prototype);
        dropDown.OnItemSelected += args =>
        {
            dropDown.SelectId(args.Id);
            _cfg.SetCVar(CVars.EntitiesCategoryFilter, ST14SpawnCategories.Get(ST14SpawnCategories.Entities, args.Id)?.Id ?? string.Empty);

            // the engine builds the list anew only when the search changes
            var search = window.SearchBar.Text;
            window.SearchBar.SetText(search + " ");
            window.SearchBar.SetText(search, true);
        };
    }

    /// <summary>
    /// There are few floors of ours and the engine has no categories for them, so the choice just goes into the search
    /// </summary>
    private void AddTo(TileSpawnWindow window)
    {
        if (MakeDropDown(window.SearchBar) is not { } dropDown)
            return;

        // the russian names of the buttons do not fit into the 300 of the engine
        window.SetWidth = 380;

        const int all = 0;
        const int ours = 1;
        dropDown.AddItem(Loc.GetString("st14-spawn-category-everything"), all);
        dropDown.AddItem(Loc.GetString("st14-spawn-category-all"), ours);

        dropDown.OnItemSelected += args =>
        {
            dropDown.SelectId(args.Id);
            window.SearchBar.SetText(args.Id == ours ? FloorPrefix : string.Empty, true);
        };
        window.SearchBar.OnTextChanged += args => dropDown.SelectId(args.Text == FloorPrefix ? ours : all);
        window.ClearButton.OnPressed += _ => dropDown.SelectId(all);
    }

    /// <summary>
    /// A drop-down over the row of the search bar, null when the window has it from before
    /// </summary>
    private static OptionButton? MakeDropDown(Control searchBar)
    {
        if (searchBar.Parent?.Parent is not { } column)
            return null;

        foreach (var child in column.Children)
        {
            if (child.Name == DropDownName)
                return null;
        }

        var dropDown = new OptionButton { Name = DropDownName, HorizontalExpand = true };
        column.AddChild(dropDown);
        dropDown.SetPositionFirst();
        return dropDown;
    }
}
