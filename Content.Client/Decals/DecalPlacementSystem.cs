using System.Numerics;
using Content.Client.Actions;
using Content.Client.Clickable; // ST14
using Content.Client.Decals.Overlays;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Decals;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Placement; // ST14
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map; // ST14
using Robust.Shared.Graphics.RSI; // ST14
using Robust.Shared.Prototypes;
using Robust.Shared.Utility; // ST14

namespace Content.Client.Decals;

// This is shit and basically a half-rewrite of PlacementManager
// TODO refactor placementmanager so this isnt shit anymore
public sealed partial class DecalPlacementSystem : EntitySystem
{
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    // ST14-start
    [Dependency] private DecalSystem _decals = default!;
    [Dependency] private IClickMapManager _clickMap = default!;
    [Dependency] private PlacementSystem _placement = default!;

    private const string EditorContext = "editor";

    /// <summary>
    /// How far from the cursor the corner of a decal lying under it can be, in tiles: ours are up to ~5 tiles big
    /// </summary>
    private const float MaxDecalSize = 8f;
    // ST14-end
    public static readonly EntProtoId DecalAction = "BaseMappingDecalAction";

    private string? _decalId;
    private Color _decalColor = Color.White;
    private Angle _decalAngle = Angle.Zero;
    private bool _snap;
    private int _zIndex;
    private bool _cleanable;

    private bool _active;
    private bool _placing;
    private bool _erasing;

    public (DecalPrototype? Decal, bool Snap, Angle Angle, Color Color) GetActiveDecal()
    {
        return Placing && _decalId != null ? // ST14: Placing
            (ProtoMan.Index<DecalPrototype>(_decalId), _snap, _decalAngle, _decalColor) :
            (null, false, Angle.Zero, Color.Wheat);
    }

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new DecalPlacementOverlay(this, _maps, _transform, _sprite));

        CommandBinds.Builder.Bind(EngineKeyFunctions.EditorPlaceObject, new PointerStateInputCmdHandler(
            (session, coords, uid) =>
            {
                if (!Placing || _placing || _decalId == null) // ST14: Placing
                    return false;

                _placing = true;

                if (_snap)
                {
                    var newPos = new Vector2(
                        (float) (MathF.Round(coords.X - 0.5f, MidpointRounding.AwayFromZero) + 0.5),
                        (float) (MathF.Round(coords.Y - 0.5f, MidpointRounding.AwayFromZero) + 0.5)
                    );
                    coords = coords.WithPosition(newPos);
                }

                coords = coords.Offset(-GetDecalHalfSize(_decalId)); // ST14: centre big decals on the cursor

                if (!coords.IsValid(EntityManager))
                    return false;

                var decal = new Decal(coords.Position, _decalId, _decalColor, _decalAngle, _zIndex, _cleanable);
                RaisePredictiveEvent(new RequestDecalPlacementEvent(decal, GetNetCoordinates(coords)));

                return true;
            },
            (session, coords, uid) =>
            {
                if (!_active)
                    return false;

                _placing = false;
                return true;
            }, true))
            // ST14: before the engine, which swallows the right button even with no placement to cancel
            .BindBefore(EngineKeyFunctions.EditorCancelPlace, new PointerStateInputCmdHandler(
            (session, coords, uid) =>
            {
                if (!Placing || _erasing) // ST14: Placing
                    return false;

                _erasing = true;

                RequestRemoval(coords); // ST14

                return true;
            }, (session, coords, uid) =>
            {
                if (!_erasing) // ST14: only the button this system took
                    return false;
                _erasing = false;

                return true;
            }, true), typeof(PlacementSystem)).Register<DecalPlacementSystem>();

        SubscribeLocalEvent<FillActionSlotEvent>(OnFillSlot);
        SubscribeLocalEvent<PlaceDecalActionEvent>(OnPlaceDecalAction);
    }

    // ST14-start
    /// <summary>
    /// Whether clicks go to the decals: the tile and entity windows share the mouse with the decal window, and what was
    /// picked last has it
    /// </summary>
    private bool Placing => _active && !_placement.IsActive;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // a tile or entity put down for good takes the editor keys with it while the decal window is still open
        if (Placing && _inputManager.Contexts.ActiveContext.Name != EditorContext)
            _inputManager.Contexts.SetActiveContext(EditorContext);
    }

    /// <summary>
    /// Removes the decal under the cursor, wherever on it the click landed. With none there, whatever has its corner
    /// near by, as SS14 does
    /// </summary>
    public void RequestRemoval(EntityCoordinates coords)
    {
        RaisePredictiveEvent(new RequestDecalRemovalEvent(GetNetCoordinates(coords)) { Target = GetDecalAt(coords) });
    }

    /// <summary>
    /// The topmost decal drawn at the coordinates. One with a visible pixel there goes before one that only has its
    /// empty margin there
    /// </summary>
    public Decal? GetDecalAt(EntityCoordinates coords)
    {
        if (_transform.GetGrid(coords) is not { } grid)
            return null;

        var position = _transform.WithEntityId(coords, grid).Position;
        Decal? best = null;
        var bestKey = (Visible: false, ZIndex: 0, Id: 0);

        foreach (var (index, decal) in _decals.GetDecalsIntersecting(grid, Box2.CenteredAround(position, new Vector2(MaxDecalSize * 2f))))
        {
            if (!ProtoMan.TryIndex<DecalPrototype>(decal.Id, out var proto))
                continue;

            var size = (Vector2) _sprite.Frame0(proto.Sprite).Size;
            var tiles = size / EyeManager.PixelsPerMeter;

            // drawn turned round its middle
            var local = (-decal.Angle).RotateVec(position - decal.Coordinates - tiles / 2f) + tiles / 2f;
            if (local.X < 0f || local.Y < 0f || local.X > tiles.X || local.Y > tiles.Y)
                continue;

            var pixel = new Vector2i((int) (local.X * EyeManager.PixelsPerMeter), (int) (size.Y - local.Y * EyeManager.PixelsPerMeter));
            var key = (IsVisible(proto, pixel), decal.ZIndex, (int) index.Id);
            if (best != null && key.CompareTo(bestKey) <= 0)
                continue;

            best = decal;
            bestKey = key;
        }

        return best;
    }

    private bool IsVisible(DecalPrototype proto, Vector2i pixel)
    {
        if (proto.Sprite is not SpriteSpecifier.Rsi rsi)
            return true;

        var state = _sprite.GetState(rsi);
        return _clickMap.IsOccluding(state.RSI, state.StateId, RsiDirection.South, 0, pixel);
    }

    /// <summary>
    /// Half the decal's size in tiles. Decals are stored by their bottom-left corner and drawn at the texture's
    /// own size, so a decal bigger than a tile has to be shifted by half its size to land centred on the cursor
    /// </summary>
    public Vector2 GetDecalHalfSize(string decalId)
    {
        if (!ProtoMan.TryIndex<DecalPrototype>(decalId, out var decal))
            return new Vector2(0.5f, 0.5f);

        return _sprite.Frame0(decal.Sprite).Size / (float) EyeManager.PixelsPerMeter / 2f;
    }
    // ST14-end

    private void OnPlaceDecalAction(PlaceDecalActionEvent args)
    {
        if (args.Handled)
            return;

        if (_transform.GetGrid(args.Target) == null)
            return;

        args.Handled = true;

        if (args.Snap)
        {
            var newPos = new Vector2(
                (float) (MathF.Round(args.Target.X - 0.5f, MidpointRounding.AwayFromZero) + 0.5),
                (float) (MathF.Round(args.Target.Y - 0.5f, MidpointRounding.AwayFromZero) + 0.5)
            );
            args.Target = args.Target.WithPosition(newPos);
        }

        args.Target = args.Target.Offset(-GetDecalHalfSize(args.DecalId)); // ST14: centre big decals on the cursor

        var decal = new Decal(args.Target.Position, args.DecalId, args.Color, Angle.FromDegrees(args.Rotation), args.ZIndex, args.Cleanable);
        RaisePredictiveEvent(new RequestDecalPlacementEvent(decal, GetNetCoordinates(args.Target)));
    }

    private void OnFillSlot(FillActionSlotEvent ev)
    {
        if (!_active || _placing)
            return;

        if (ev.Action != null)
            return;

        if (_decalId == null || !ProtoMan.TryIndex<DecalPrototype>(_decalId, out var decalProto))
            return;

        var actionEvent = new PlaceDecalActionEvent()
        {
            DecalId = _decalId,
            Color = _decalColor,
            Rotation = _decalAngle.Degrees,
            Snap = _snap,
            ZIndex = _zIndex,
            Cleanable = _cleanable,
        };

        var actionId = Spawn(DecalAction);
        var action = Comp<ActionComponent>(actionId);
        var ent = (actionId, action);
        _actions.SetEvent(actionId, actionEvent);
        _actions.SetIcon(ent, decalProto.Sprite);
        _actions.SetIconColor(ent, _decalColor);

        _metaData.SetEntityName(actionId, $"{_decalId} ({_decalColor.ToHex()}, {(int) _decalAngle.Degrees})");

        ev.Action = actionId;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlay.RemoveOverlay<DecalPlacementOverlay>();
        CommandBinds.Unregister<DecalPlacementSystem>();
    }

    public void UpdateDecalInfo(string id, Color color, float rotation, bool snap, int zIndex, bool cleanable)
    {
        _decalId = id;
        _decalColor = color;
        _decalAngle = Angle.FromDegrees(rotation);
        _snap = snap;
        _zIndex = zIndex;
        _cleanable = cleanable;

        // ST14: a decal was picked, the mouse is no longer with the tile or entity window
        if (_active && _placement.IsActive)
            _placement.Clear();
    }

    public void SetActive(bool active)
    {
        _active = active;
        // ST14-start
        _placing = false;
        _erasing = false;

        if (_active)
        {
            _placement.Clear();
            _inputManager.Contexts.SetActiveContext(EditorContext);
        }
        else if (!_placement.IsActive) // closing the decals must not take the keys from the tile eraser
        {
            _inputSystem.SetEntityContextActive();
        }
        // ST14-end
    }
}
