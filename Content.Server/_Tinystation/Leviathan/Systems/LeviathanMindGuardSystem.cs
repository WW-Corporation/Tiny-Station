using Content.Server._Tinystation.Leviathan.Components;
using Content.Server.Administration.Logs;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Database;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Popups;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Keeps the leviathan a scripted creature: a player who ends up in its head or in a segment of its body by
/// any means is put into a ghost at once, and whatever was added to make it playable is taken off again.
/// </summary>
public sealed partial class LeviathanMindGuardSystem : EntitySystem
{
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private ISharedPlayerManager _player = default!;

    private readonly List<EntityUid> _occupied = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LeviathanComponent, MindAddedMessage>(OnMindAdded);
        SubscribeLocalEvent<LeviathanComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<LeviathanSegmentComponent, MindAddedMessage>(OnSegmentMindAdded);
        SubscribeLocalEvent<LeviathanSegmentComponent, PlayerAttachedEvent>(OnSegmentPlayerAttached);
    }

    private void OnSegmentMindAdded(Entity<LeviathanSegmentComponent> ent, ref MindAddedMessage args)
    {
        Queue(ent);
    }

    private void OnSegmentPlayerAttached(Entity<LeviathanSegmentComponent> ent, ref PlayerAttachedEvent args)
    {
        Queue(ent);
    }

    private void OnMindAdded(Entity<LeviathanComponent> ent, ref MindAddedMessage args)
    {
        Queue(ent);
    }

    private void OnPlayerAttached(Entity<LeviathanComponent> ent, ref PlayerAttachedEvent args)
    {
        Queue(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_occupied.Count == 0)
            return;

        // The mind is moved out on the next tick: doing it inside the transfer that put it here would nest
        // one transfer in another.
        foreach (var leviathan in _occupied)
        {
            if (!TerminatingOrDeleted(leviathan))
                Evict(leviathan);
        }

        _occupied.Clear();
    }

    private void Queue(EntityUid leviathan)
    {
        if (!_occupied.Contains(leviathan))
            _occupied.Add(leviathan);
    }

    private void Evict(EntityUid leviathan)
    {
        RemComp<GhostTakeoverAvailableComponent>(leviathan);
        RemComp<GhostRoleComponent>(leviathan);

        if (TryComp<VisitingMindComponent>(leviathan, out var visiting) && visiting.MindId is { } visitor)
            _mind.UnVisit(visitor);

        if (_mind.TryGetMind(leviathan, out var mindId, out var mind))
        {
            _adminLog.Add(LogType.Mind, LogImpact.Medium,
                $"{_mind.MindOwnerLoggingString(mind)} was put into {ToPrettyString(leviathan)} and has been moved out: leviathans cannot be controlled");

            _mind.TransferTo(mindId, null, mind: mind);

            if (mind.OwnedEntity is { } ghost && ghost != leviathan)
                _popup.PopupEntity(Loc.GetString("leviathan-mind-rejected"), ghost, ghost, PopupType.Large);
        }

        // A session attached without any mind, which only a debug command does, is simply let go.
        if (TryComp<ActorComponent>(leviathan, out var actor))
            _player.SetAttachedEntity(actor.PlayerSession, null);

        // Making a creature playable also gives it a player's movement and a body that collides with walls.
        // Both are taken back, or it would be pushed around by the station it is meant to fly through.
        RemComp<InputMoverComponent>(leviathan);
        RemComp<MobMoverComponent>(leviathan);
        if (TryComp<PhysicsComponent>(leviathan, out var body) && body.BodyType != BodyType.Kinematic)
            _physics.SetBodyType(leviathan, BodyType.Kinematic, body: body);
    }
}
