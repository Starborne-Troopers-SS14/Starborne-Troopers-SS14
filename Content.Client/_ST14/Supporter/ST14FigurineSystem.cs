using System.Linq;
using System.Numerics;
using Content.Shared._ST14.Supporter;
using Content.Shared.Body;
using Content.Shared.Hands;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Preferences;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._ST14.Supporter;

/// <summary>
/// Draws the figurines. The person is put together once, dressed, drawn into a small picture and taken away again, and the
/// thing in the game, in a hand and on the support screen all show that picture. So a figurine stands still while people
/// walk and breathe, costs a single layer, and no line of skin shows between its clothes at any zoom
/// </summary>
public sealed partial class ST14FigurineSystem : SharedST14FigurineSystem
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private HumanoidProfileSystem _humanoid = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedItemSystem _item = default!;
    [Dependency] private SharedVisualBodySystem _visualBody = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public static readonly ProtoId<ShaderPrototype> PictureShader = "ST14Figurine";
    private static readonly ProtoId<ShaderPrototype> HeldShader = "ST14FigurineHeld";

    /// <summary>
    /// The texture parameter of <see cref="HeldShader"/>
    /// </summary>
    private const string HeldPicture = "picture";

    /// <summary>
    /// A bare wooden dummy, for a figurine without a person
    /// </summary>
    private static readonly ResPath Dummy = new("/Textures/_ST14/Objects/Fun/figurine.rsi");
    private const string DummyState = "dummy";

    /// <summary>
    /// In pixels of a person's sprite, whose 32x32 frame goes into the middle: some clothes are drawn larger than that
    /// </summary>
    public static readonly Vector2i PictureSize = new(64, 64);

    /// <summary>
    /// Every picture drawn since the client connected, 16 KB each. They are kept until it leaves: a texture that is
    /// gone must not be drawn any more, and copies of a sprite (one being dragged or picked up) outlive the thing
    /// </summary>
    private readonly Dictionary<ST14FigurineLook, ST14FigurinePicture> _pictures = new();
    private ST14FigurinePicture? _dummy;
    private readonly Queue<ST14FigurinePicture> _queue = new();
    private readonly Easel _easel = new();
    private Model? _model;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ST14FigurineComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<ST14FigurineComponent, HeldVisualsUpdatedEvent>(OnHeld);
        _easel.OnDraw += DrawModel;
        _ui.RootControl.AddChild(_easel);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _easel.OnDraw -= DrawModel;
        _easel.Orphan();
        _queue.Clear();
        _model = null;
        foreach (var picture in _pictures.Values)
        {
            picture.Dispose();
        }

        _pictures.Clear();
        _dummy?.Dispose();
        _dummy = null;
    }

    /// <summary>
    /// The picture of a figurine, drawn within the next frames if it is a new one. Without a look it is the wooden dummy
    /// </summary>
    public ST14FigurinePicture GetPicture(ST14FigurineLook? look)
    {
        if ((look == null ? _dummy : _pictures.GetValueOrDefault(look)) is { } known)
            return known;

        var picture = new ST14FigurinePicture(look);
        if (look == null)
            _dummy = picture;
        else
            _pictures[look] = picture;

        _queue.Enqueue(picture);
        return picture;
    }

    private void OnState(Entity<ST14FigurineComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        var uid = ent.Owner;
        var picture = GetPicture(ent.Comp.Look);
        if (picture.Texture != null)
            Show(uid, picture);
        else
            picture.Finished += () => Show(uid, picture);
    }

    private void Show(EntityUid uid, ST14FigurinePicture picture)
    {
        // it may be gone or show somebody else by the time the picture is ready
        if (!TryComp<ST14FigurineComponent>(uid, out var figurine) || !Equals(picture.Look, figurine.Look) ||
            !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        _sprite.LayerSetTexture((uid, sprite), ST14FigurineLayers.Figurine, picture.Texture);
        sprite.LayerSetShader(ST14FigurineLayers.Figurine, PictureShader);

        // who holds it shows it anew, see OnHeld
        _item.VisualsChanged(uid);
    }

    /// <summary>
    /// The layer the item adds to the person who holds it is only a map of where the hand is, its shader puts the picture
    /// there. Until that is drawn there is nothing to see in the hand.
    /// The picture goes to the shader in a layer of its own, like the displacement maps of clothes: the engine hands it over
    /// anew every time the person is drawn. Set on the shader once, it would be lost as soon as another shader with a second
    /// texture is drawn
    /// </summary>
    private void OnHeld(Entity<ST14FigurineComponent> ent, ref HeldVisualsUpdatedEvent args)
    {
        if (!TryComp<SpriteComponent>(args.User, out var sprite))
            return;

        var holder = (args.User, sprite);
        var picture = GetPicture(ent.Comp.Look);
        foreach (var key in args.RevealedLayers.ToArray())
        {
            if (!_sprite.LayerMapTryGet(holder, key, out var map, false))
                continue;

            _sprite.LayerSetVisible(holder, map, picture.Texture != null);
            if (picture.Texture == null)
                continue;

            sprite.LayerSetShader(map, HeldShader);
            var layer = new SpriteComponent.Layer(sprite)
            {
                CopyToShaderParameters = new SpriteComponent.CopyToShaderParameters(key) { ParameterTexture = HeldPicture },
            };

            // under the map, the shader must have the picture first. The hands take it away with the other layers of the item
            _sprite.AddLayer(holder, layer, map);
            _sprite.LayerSetTexture(holder, map, picture.Texture);
            _sprite.LayerMapSet(holder, key + HeldPicture, map);
            args.RevealedLayers.Add(key + HeldPicture);
        }
    }

    #region Drawing

    /// <summary>
    /// The person of a figurine, dressed: the same body the character has in the round. Who asks for it deletes it
    /// </summary>
    public EntityUid SpawnPerson(ST14FigurineLook look)
    {
        var character = new HumanoidCharacterProfile()
            .WithSpecies(look.Species)
            .WithSex(look.Sex)
            .WithCharacterAppearance(look.Appearance);

        // the sex goes first, the clothes are fitted to it
        var person = Spawn(ProtoMan.Index(look.Species).DollPrototype, MapCoordinates.Nullspace);
        _humanoid.ApplyProfileTo(person, character);
        _visualBody.ApplyProfileTo(person, character);

        foreach (var (slot, item) in look.Gear)
        {
            var clothes = Spawn(item, MapCoordinates.Nullspace);
            if (!_inventory.TryEquip(person, clothes, slot, silent: true, force: true))
                Del(clothes);
        }

        return person;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_model is { } model)
        {
            model.Frames++;
            if (!model.Picture.Drawn)
                return;

            if (model.Person is { } person)
                Del(person);

            _model = null;
            model.Picture.Finish();
        }

        // a client that draws nothing (a test, a closed window) would keep the person standing about
        if (_easel.Works && _queue.TryDequeue(out var next))
            _model = new Model(next, next.Look is { } look ? SpawnPerson(look) : null);
    }

    private void DrawModel(DrawingHandleScreen handle)
    {
        // the first frame is for the systems that set up what the clothes look like
        if (_model is not { Frames: > 0 } model || model.Picture.Drawn)
            return;

        var dummy = _resources.GetResource<RSIResource>(Dummy).RSI[DummyState].Frame0;
        var target = _clyde.CreateRenderTarget(PictureSize,
            new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
            new TextureSampleParameters { Filter = true },
            nameof(ST14FigurinePicture));

        // cleared with nothing at all: Color.Transparent is white and would shine through around the figurine
        handle.RenderInRenderTarget(target, () =>
        {
            handle.SetTransform(Matrix3x2.Identity);
            if (model.Person is not { } person)
                handle.DrawTextureRect(dummy, UIBox2.FromDimensions(Vector2.Zero, PictureSize));
            else if (!TerminatingOrDeleted(person))
                handle.DrawEntity(person, PictureSize / 2, Vector2.One, Angle.Zero, overrideDirection: Direction.South);
        }, new Color(0f, 0f, 0f, 0f));

        model.Picture.SetDrawn(target);
    }

    /// <summary>
    /// The person being drawn, none for the wooden dummy
    /// </summary>
    private sealed class Model(ST14FigurinePicture picture, EntityUid? person)
    {
        public readonly ST14FigurinePicture Picture = picture;
        public readonly EntityUid? Person = person;
        public int Frames;
    }

    /// <summary>
    /// Nothing to see: textures can only be drawn into while the screen is being drawn, a control gets its turn then
    /// </summary>
    private sealed class Easel : Control
    {
        public event Action<DrawingHandleScreen>? OnDraw;
        public bool Works { get; private set; }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);
            Works = true;
            OnDraw?.Invoke(handle);
        }
    }

    #endregion
}

/// <summary>
/// A figurine drawn once, <see cref="ST14FigurineSystem.PictureSize"/> pixels. Its colours are multiplied by their opacity,
/// draw it with <see cref="ST14FigurineSystem.PictureShader"/>
/// </summary>
public sealed class ST14FigurinePicture(ST14FigurineLook? look) : IDisposable
{
    /// <summary>
    /// Null is the bare wooden dummy
    /// </summary>
    public readonly ST14FigurineLook? Look = look;

    private IRenderTexture? _target;

    public bool Drawn => _target != null;

    /// <summary>
    /// Null until it can be shown
    /// </summary>
    public Texture? Texture { get; private set; }

    /// <summary>
    /// Raised once, when <see cref="Texture"/> is there
    /// </summary>
    public event Action? Finished;

    public void SetDrawn(IRenderTexture target)
    {
        _target = target;
    }

    public void Finish()
    {
        Texture = _target?.Texture;
        Finished?.Invoke();
        Finished = null;
    }

    public void Dispose()
    {
        _target?.Dispose();
        _target = null;
        Texture = null;
        Finished = null;
    }
}

public enum ST14FigurineLayers : byte
{
    Figurine,
}
