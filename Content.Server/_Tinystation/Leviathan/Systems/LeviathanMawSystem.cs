using System.Numerics;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._Tinystation.Leviathan.Systems;

/// <summary>
/// Lets the leviathan chew its way through structures instead of colliding with them: whatever is breakable in
/// front of the head takes damage, and while something solid is still there the head is held to a crawl.
/// </summary>
public sealed partial class LeviathanMawSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<DamageableComponent> _damageableQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<LeviathanComponent> _leviathanQuery = default!;
    [Dependency] private EntityQuery<LeviathanSegmentComponent> _segmentQuery = default!;
    [Dependency] private EntityQuery<LeviathanLocomotionComponent> _locomotionQuery = default!;

    /// <summary>
    /// Fixture layers that would stop a flying creature.
    /// </summary>
    private const int BlockingLayers = (int) (CollisionGroup.Impassable | CollisionGroup.HighImpassable);

    /// <summary>
    /// Multiplier of the bite damage inside the crush radius; large enough to destroy anything breakable.
    /// </summary>
    private const float CrushMultiplier = 1000f;

    private readonly HashSet<EntityUid> _found = new();

    public override void Initialize()
    {
        base.Initialize();

        // The speed limit found here has to reach the head before it moves this tick.
        UpdatesBefore.Add(typeof(LeviathanLocomotionSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<LeviathanMawComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            var lunging = _locomotionQuery.TryComp(uid, out var locomotion) && locomotion.Lunging;

            comp.Accumulator += frameTime;
            var chew = comp.Accumulator >= comp.Interval;
            if (chew)
                comp.Accumulator %= MathF.Max(comp.Interval, 0.01f);

            // A lunge covers most of the maw's reach between two bites, so while it lasts the way ahead is
            // checked every tick for what cannot be broken.
            if (chew || lunging)
                Bite((uid, comp), xform, lunging, chew);

            if (comp.Blocked)
                _locomotion.SetSpeedCap(uid, comp.AvoidSpeed);
            else if (comp.Resisted)
                _locomotion.SetSpeedCap(uid, lunging ? comp.LungeBurrowSpeed : comp.BurrowSpeed);
        }
    }

    /// <param name="chew">False only looks for what cannot be broken and deals no damage.</param>
    private void Bite(Entity<LeviathanMawComponent> ent, TransformComponent xform, bool lunging, bool chew)
    {
        var comp = ent.Comp;
        var headPosition = _transform.GetWorldPosition(xform);
        var forward = _locomotion.GetForward(ent.Owner);
        var center = headPosition + forward * comp.ForwardOffset;

        _found.Clear();
        _lookup.GetEntitiesInRange(xform.MapID, center, comp.Radius, _found, LookupFlags.Uncontained);

        var damage = lunging ? comp.Damage * comp.LungeDamageMultiplier : comp.Damage;
        var resisted = false;
        var blocked = false;
        var blockedSide = 0f;

        foreach (var target in _found)
        {
            if (target == ent.Owner ||
                TerminatingOrDeleted(target) ||
                _leviathanQuery.HasComp(target) ||
                _segmentQuery.HasComp(target) ||
                _mobStateQuery.HasComp(target) ||
                _itemQuery.HasComp(target))
            {
                continue;
            }

            var blocking = IsBlocking(target);
            var offset = _transform.GetWorldPosition(target) - headPosition;

            if (!_damageableQuery.HasComp(target))
            {
                if (!blocking)
                    continue;

                // Cannot be broken: note which side of the heading it is on.
                blocked = true;
                blockedSide += forward.X * offset.Y - forward.Y * offset.X;
                continue;
            }

            if (!chew)
                continue;

            var crushed = offset.LengthSquared() <= comp.CrushRadius * comp.CrushRadius;
            _damageable.TryChangeDamage(target, crushed ? damage * CrushMultiplier : damage, origin: ent.Owner);

            if (blocking && !TerminatingOrDeleted(target))
                resisted = true;
        }

        if (chew)
            comp.Resisted = resisted;

        if (blocked)
        {
            // Slows to a crawl and turns away from the side most of it is on. The way to turn is chosen on
            // first contact and kept until the way is clear: along a wall the pieces of it would otherwise
            // pull the head left and right in turn.
            if (!comp.Blocked)
                comp.AvoidSign = blockedSide > 0f ? -1f : 1f;

            _locomotion.ForceTurn(ent.Owner, comp.AvoidSign, comp.AvoidTime);
        }

        comp.Blocked = blocked;

        // A lunge that meets something it cannot break ends right there.
        if (blocked && lunging)
            _locomotion.StopLunge(ent.Owner);
    }

    /// <summary>
    /// True for anything a flying creature could not pass: walls, windows, closed doors.
    /// </summary>
    private bool IsBlocking(EntityUid uid)
    {
        if (!_physicsQuery.TryComp(uid, out var body) || !body.CanCollide)
            return false;

        if (!_fixturesQuery.TryComp(uid, out var fixtures))
            return false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard && (fixture.CollisionLayer & BlockingLayers) != 0)
                return true;
        }

        return false;
    }
}
