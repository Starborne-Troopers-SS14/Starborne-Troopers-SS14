using Content.Shared._ST14.Hive;
using Content.Shared._ST14.Hive.Components;
using Content.Shared.Mobs.Systems;
using Robust.Client.Player;
using Robust.Client.UserInterface;

namespace Content.Client._ST14.Hive;

/// <summary>
/// Shows the player of a bug what it has to spend and how much of its plates is left
/// </summary>
public sealed partial class ST14BugHudSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private ST14BugArmorSystem _armor = default!;
    [Dependency] private ST14BugReserveSystem _reserve = default!;

    private ST14BugReserveBar? _bar;

    public override void Shutdown()
    {
        base.Shutdown();

        _bar?.Orphan();
        _bar = null;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        ST14BugReserveComponent? reserve = null;
        ST14BugArmorComponent? armor = null;
        if (_player.LocalEntity is { } bug && !_mobState.IsDead(bug))
        {
            TryComp(bug, out reserve);
            TryComp(bug, out armor);
        }

        var screen = _ui.ActiveScreen;
        if (screen == null || reserve == null && armor == null)
        {
            _bar?.Orphan();
            return;
        }

        _bar ??= new ST14BugReserveBar();
        if (_bar.Parent != screen)
        {
            _bar.Orphan();
            screen.AddChild(_bar);
            _bar.Place();
        }

        _bar.Reserve = reserve?.Kind;
        _bar.ReserveAmount = reserve == null ? 0f : _reserve.GetAmount(reserve);
        _bar.ReserveMax = reserve?.Max ?? 0f;
        _bar.Armored = armor != null;
        _bar.ArmorAmount = armor == null ? 0f : _armor.GetAmount(armor);
        _bar.ArmorMax = armor?.Max ?? 0f;
    }
}
