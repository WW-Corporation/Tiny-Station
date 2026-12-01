using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._Tinystation.Leviathan;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Server.Singularity.Events;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Physics;
using Content.Shared.Shuttles.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// The leviathan is driven for whole simulated minutes and its state is read back every tick, so that
/// "moves smoothly" is checked as numbers: bounded change of speed and heading, a body that stays on the head's
/// path, a straight lunge, a tunnel chewed through walls.
/// </summary>
/// <remarks>
/// Set the environment variable LEVIATHAN_TRACE_DIR to get a CSV of every run for plotting.
/// </remarks>
[TestFixture]
[TestOf(typeof(LeviathanLocomotionSystem))]
public sealed class LeviathanMovementTest : GameTest
{
    private static readonly EntProtoId Leviathan = "MobSpaceLeviathan";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";

    private const float DegreesToRadians = MathF.PI / 180f;

    private const string Boulder = "LeviathanTestBoulder";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Boulder}
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.45
        mask:
        - FullTileMask
        layer:
        - WallLayer
";

    public override PoolSettings PoolSettings => PsDisconnected;

    private float TickTime => (float) SGameTiming.TickPeriod.TotalSeconds;

    private LeviathanLocomotionSystem Locomotion => SEntMan.System<LeviathanLocomotionSystem>();

    [Test]
    public async Task BodyIsBuiltAndRemoved()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));

        var expected = 0;
        await Server.WaitAssertion(() =>
        {
            var body = SComp<LeviathanBodyComponent>(head);
            expected = body.SegmentCount;
            Assert.That(body.Segments, Has.Count.EqualTo(expected));
            Assert.That(CountSegments(), Is.EqualTo(expected));
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(head));
        await RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(CountSegments(), Is.Zero, "segments must go with the head"));
    }

    [Test]
    public async Task MovementStaysWithinItsLimits()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));
        var trace = new List<Sample>();

        // A route with a sharp change of mind, a reversal and a tight ring.
        await Server.WaitPost(() => Locomotion.SetSeek(head, new Vector2(260f, 200f), 6f));
        await Record(head, 240, trace);
        await Server.WaitPost(() => Locomotion.SetSeek(head, new Vector2(180f, 250f), 11f));
        await Record(head, 300, trace);
        await Server.WaitPost(() => Locomotion.SetSeek(head, new Vector2(300f, 140f), 11f));
        await Record(head, 300, trace);
        await Server.WaitPost(() => Locomotion.SetOrbit(head, new Vector2(300f, 140f), 8f, true, 5f));
        await Record(head, 450, trace);

        DumpTrace(nameof(MovementStaysWithinItsLimits), trace);

        float acceleration = 0, braking = 0, turnRate = 0, turnAcceleration = 0, minSpeed = 0;
        await Server.WaitPost(() =>
        {
            var comp = SComp<LeviathanLocomotionComponent>(head);
            acceleration = comp.Acceleration;
            braking = comp.Braking;
            turnRate = comp.SlowTurnRate * DegreesToRadians;
            turnAcceleration = comp.TurnAcceleration * DegreesToRadians;
            minSpeed = comp.MinSpeed;
        });

        var dt = TickTime;
        var maxSpeedGain = 0f;
        var maxSpeedLoss = 0f;
        var maxTurn = 0f;
        var maxTurnChange = 0f;

        Assert.Multiple(() =>
        {
            for (var i = 1; i < trace.Count; i++)
            {
                var previous = trace[i - 1];
                var current = trace[i];

                var speedChange = current.Speed - previous.Speed;
                maxSpeedGain = MathF.Max(maxSpeedGain, speedChange);
                maxSpeedLoss = MathF.Max(maxSpeedLoss, -speedChange);

                var turn = MathF.Abs(LeviathanSteering.ShortestAngle(previous.Heading, current.Heading));
                maxTurn = MathF.Max(maxTurn, turn);
                maxTurnChange = MathF.Max(maxTurnChange, MathF.Abs(current.AngularVelocity - previous.AngularVelocity));

                Assert.That(float.IsFinite(current.Position.X) && float.IsFinite(current.Position.Y), $"tick {i}: position is finite");
                Assert.That(current.Speed, Is.GreaterThanOrEqualTo(minSpeed - 1e-3f), $"tick {i}: never slower than the minimum");

                // The head only ever moves along its own heading, by exactly speed * dt.
                var step = current.Position - previous.Position;
                var forward = LeviathanSteering.Direction(current.Heading);
                Assert.That(Vector2.Distance(step, forward * current.Speed * dt), Is.LessThan(2e-3f), $"tick {i}: moves forward only");
            }

            Assert.That(maxSpeedGain, Is.LessThanOrEqualTo(acceleration * dt + 1e-3f), "speed gain per tick");
            Assert.That(maxSpeedLoss, Is.LessThanOrEqualTo(braking * dt + 1e-3f), "speed loss per tick");
            Assert.That(maxTurn, Is.LessThanOrEqualTo(turnRate * dt + 1e-4f), "turn per tick");
            Assert.That(maxTurnChange, Is.LessThanOrEqualTo(turnAcceleration * dt + 1e-4f), "change of turn rate per tick");
        });

        await TestContext.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"per tick: speed +{maxSpeedGain:0.000}/-{maxSpeedLoss:0.000}, turn {maxTurn / DegreesToRadians:0.00} deg, turn rate change {maxTurnChange / DegreesToRadians:0.00} deg/s"));
    }

    /// <summary>
    /// Targets in every direction, including right behind the head, are reached without endless circling.
    /// </summary>
    [Test]
    public async Task SeekReachesTargets([Values(0f, 60f, 120f, 180f, 240f, 300f)] float bearing, [Values(12f, 60f)] float distance)
    {
        var start = new Vector2(200f, 200f);
        var head = await SpawnLeviathan(start);
        var target = start + LeviathanSteering.Direction(bearing * DegreesToRadians) * distance;
        var arriveRadius = 0f;

        await Server.WaitPost(() =>
        {
            arriveRadius = SComp<LeviathanLocomotionComponent>(head).ArriveRadius;
            Locomotion.SetSeek(head, target, 6f);
        });

        var trace = new List<Sample>();
        var limit = (int) ((distance / 4f + 25f) / TickTime);
        var arrivedAt = -1;

        for (var tick = 0; tick < limit && arrivedAt < 0; tick += 15)
        {
            await Record(head, 15, trace);
            if (trace[^1].Mode == LeviathanMoveMode.Orbit)
                arrivedAt = trace.Count;
        }

        DumpTrace($"{nameof(SeekReachesTargets)}-{bearing:0}-{distance:0}", trace);

        var closest = float.MaxValue;
        foreach (var sample in trace)
            closest = MathF.Min(closest, Vector2.Distance(sample.Position, target));

        Assert.Multiple(() =>
        {
            Assert.That(arrivedAt, Is.GreaterThan(0), $"did not arrive within {limit * TickTime:0} s, closest approach {closest:0.0}");
            Assert.That(closest, Is.LessThanOrEqualTo(arriveRadius + 0.3f));
        });
    }

    [Test]
    public async Task OrbitHoldsItsRing([Values(8f, 20f, 40f)] float radius, [Values] bool clockwise)
    {
        var center = new Vector2(200f, 200f);
        var head = await SpawnLeviathan(center + new Vector2(radius + 30f, 0f));

        await Server.WaitPost(() => Locomotion.SetOrbit(head, center, radius, clockwise, 5f));

        var settle = new List<Sample>();
        await Record(head, (int) (35f / TickTime), settle);

        var trace = new List<Sample>();
        await Record(head, (int) (60f / TickTime), trace);
        DumpTrace($"{nameof(OrbitHoldsItsRing)}-{radius:0}-{clockwise}", trace);

        var nearest = float.MaxValue;
        var farthest = 0f;
        var swept = 0f;
        for (var i = 0; i < trace.Count; i++)
        {
            var offset = trace[i].Position - center;
            nearest = MathF.Min(nearest, offset.Length());
            farthest = MathF.Max(farthest, offset.Length());

            if (i == 0)
                continue;

            var previous = trace[i - 1].Position - center;
            swept += LeviathanSteering.ShortestAngle(
                MathF.Atan2(previous.Y, previous.X),
                MathF.Atan2(offset.Y, offset.X));
        }

        Assert.Multiple(() =>
        {
            // The cruise S-curve swings about a tile to either side of the ring.
            Assert.That(nearest, Is.GreaterThan(radius - 2.5f), "drifted inside the ring");
            Assert.That(farthest, Is.LessThan(radius + 2.5f), "drifted outside the ring");
            Assert.That(clockwise ? -swept : swept, Is.GreaterThan(1f), "circles in the requested direction");
        });
    }

    [Test]
    public async Task LungeIsFastAndStraight()
    {
        var start = new Vector2(200f, 200f);
        var head = await SpawnLeviathan(start);

        // Line the head up first, as the strike script will: a lunge does not steer.
        await Server.WaitPost(() => Locomotion.SetCourse(head, new Vector2(1f, 0f), 5f));
        var approach = new List<Sample>();
        await Record(head, (int) (6f / TickTime), approach);

        var origin = approach[^1].Position;
        const float lungeSpeed = 26f;
        const float lungeDistance = 45f;
        await Server.WaitPost(() => Locomotion.StartLunge(head, new Vector2(1f, 0f), lungeSpeed, lungeDistance));

        var trace = new List<Sample>();
        await Record(head, (int) (8f / TickTime), trace);
        DumpTrace(nameof(LungeIsFastAndStraight), trace);

        var topSpeed = 0f;
        var lungeTicks = 0;
        var sideways = 0f;
        var endedAt = -1;
        for (var i = 0; i < trace.Count; i++)
        {
            if (!trace[i].Lunging)
            {
                if (endedAt < 0)
                    endedAt = i;

                continue;
            }

            lungeTicks++;
            topSpeed = MathF.Max(topSpeed, trace[i].Speed);
            sideways = MathF.Max(sideways, MathF.Abs(trace[i].Position.Y - origin.Y));
        }

        Assert.That(endedAt, Is.GreaterThan(0), "the lunge must end");
        var covered = trace[endedAt].Position.X - origin.X;

        Assert.Multiple(() =>
        {
            Assert.That(topSpeed, Is.EqualTo(lungeSpeed).Within(0.5f), "reaches lunge speed");
            Assert.That(sideways, Is.LessThan(0.5f), "stays on the line");
            Assert.That(covered, Is.EqualTo(lungeDistance).Within(1.5f), "covers the requested distance");
            Assert.That(lungeTicks * TickTime, Is.LessThan(3f), "45 tiles take under three seconds");

            // After the dash it coasts and settles back to a cruise; it does not stop dead.
            Assert.That(trace[^1].Speed, Is.LessThan(8f));
            Assert.That(trace[endedAt + 5].Speed, Is.GreaterThan(15f), "no instant stop after the dash");
        });
    }

    /// <summary>
    /// A strike at a point: the head turns towards it first and only then dashes, so the dash goes through
    /// the point wherever the head was looking when the order came.
    /// </summary>
    [Test]
    public async Task AimedLungeGoesThroughItsTarget([Values(0f, 90f, 180f, 270f)] float bearing)
    {
        var start = new Vector2(200f, 200f);
        var head = await SpawnLeviathan(start);
        var target = start + LeviathanSteering.Direction(bearing * DegreesToRadians) * 40f;

        await Server.WaitPost(() => Locomotion.SetAimedLunge(head, target, 6f, 26f, 15f));

        var trace = new List<Sample>();
        await Record(head, (int) (20f / TickTime), trace);
        DumpTrace($"{nameof(AimedLungeGoesThroughItsTarget)}-{bearing:0}", trace);

        var closest = float.MaxValue;
        var closestSpeed = 0f;
        var lunged = false;
        foreach (var sample in trace)
        {
            lunged |= sample.Lunging;
            var distance = Vector2.Distance(sample.Position, target);
            if (distance >= closest)
                continue;

            closest = distance;
            closestSpeed = sample.Speed;
        }

        Assert.Multiple(() =>
        {
            Assert.That(lunged, "the lunge must start");
            Assert.That(closest, Is.LessThan(1.5f), "the dash must pass through the target");
            Assert.That(closestSpeed, Is.GreaterThan(15f), "and at dash speed, not at a crawl");
            Assert.That(trace[^1].Lunging, Is.False, "the lunge must end");
        });
    }

    /// <summary>
    /// Every segment sits on the path the head has flown, and neighbours keep their spacing: the body neither cuts
    /// corners nor stretches, whatever the head does.
    /// </summary>
    [Test]
    public async Task BodyStaysOnTheHeadPath()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));
        var trace = new List<Sample>();

        await Server.WaitPost(() => Locomotion.SetSeek(head, new Vector2(250f, 200f), 6f));
        await Record(head, 240, trace, true);
        await Server.WaitPost(() => Locomotion.SetOrbit(head, new Vector2(250f, 215f), 7f, false, 5f));
        await Record(head, 420, trace, true);
        await Server.WaitPost(() => Locomotion.StartLunge(head, new Vector2(-1f, -0.3f), 26f, 40f));
        await Record(head, 150, trace, true);

        DumpTrace(nameof(BodyStaysOnTheHeadPath), trace);

        float spacing = 0, amplitude = 0;
        await Server.WaitPost(() =>
        {
            var body = SComp<LeviathanBodyComponent>(head);
            spacing = body.Spacing;
            amplitude = body.WaveAmplitude;
        });

        var worstOffPath = 0f;
        var shortest = float.MaxValue;
        var longest = 0f;

        // The first seconds are skipped: the body starts as a straight line laid out behind the spawn point.
        for (var i = 200; i < trace.Count; i += 7)
        {
            var segments = trace[i].Segments;
            for (var s = 0; s < segments.Length; s++)
            {
                worstOffPath = MathF.Max(worstOffPath, DistanceToPath(trace, i, segments[s]));

                if (s == 0)
                    continue;

                var gap = Vector2.Distance(segments[s], segments[s - 1]);
                shortest = MathF.Min(shortest, gap);
                longest = MathF.Max(longest, gap);
            }
        }

        await TestContext.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"off path {worstOffPath:0.000}, segment gap {shortest:0.000}..{longest:0.000} (spacing {spacing:0.00})"));

        Assert.Multiple(() =>
        {
            Assert.That(worstOffPath, Is.LessThan(amplitude + 0.12f), "segments leave the head's path only by their sway");
            Assert.That(shortest, Is.GreaterThan(spacing * 0.75f), "body bunched up");
            Assert.That(longest, Is.LessThan(spacing * 1.25f), "body stretched");
        });
    }

    /// <summary>
    /// A wall strip three tiles thick is chewed through: the head slows down while it bites, nothing solid is left
    /// in its path, and it comes out on the far side.
    /// </summary>
    [Test]
    public async Task ChewsThroughWalls([Values("WallSolid", "WallReinforced", "ReinforcedWindow")] string wall)
    {
        await CreateTestMap();

        const int stripStart = 50;
        const int stripEnd = 52;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var tileDefinitions = Server.ResolveDependency<ITileDefinitionManager>();
            var plating = new Tile(tileDefinitions["Plating"].TileId);

            var grid = mapSystem.CreateGridEntity(TestMap!.MapId);
            for (var x = 44; x <= 58; x++)
            {
                for (var y = -8; y <= 8; y++)
                    mapSystem.SetTile(grid, new Vector2i(x, y), plating);
            }

            for (var x = stripStart; x <= stripEnd; x++)
            {
                for (var y = -8; y <= 8; y++)
                    SSpawnAtPosition(wall, new EntityCoordinates(grid, new Vector2(x + 0.5f, y + 0.5f)));
            }
        });

        var head = await SpawnLeviathan(new Vector2(15f, 4f), false);
        float burrowSpeed = 0, crushRadius = 0;
        await Server.WaitPost(() =>
        {
            var maw = SComp<LeviathanMawComponent>(head);
            burrowSpeed = maw.BurrowSpeed;
            crushRadius = maw.CrushRadius;
            Locomotion.SetCourse(head, new Vector2(1f, 0f), 6f);
        });

        var trace = new List<Sample>();
        await Record(head, (int) (30f / TickTime), trace);
        DumpTrace($"{nameof(ChewsThroughWalls)}-{wall}", trace);

        var slowest = float.MaxValue;
        var enteredAt = -1;
        var leftAt = -1;
        for (var i = 0; i < trace.Count; i++)
        {
            var x = trace[i].Position.X;
            if (x >= stripStart - 3f && enteredAt < 0)
                enteredAt = i;

            if (x >= stripEnd + 2f && leftAt < 0)
                leftAt = i;

            if (enteredAt >= 0 && leftAt < 0)
                slowest = MathF.Min(slowest, trace[i].Speed);
        }

        Assert.That(leftAt, Is.GreaterThan(0), $"did not get through the {wall} strip in 30 s, stopped at x={trace[^1].Position.X:0.0}");

        var passTime = (leftAt - enteredAt) * TickTime;
        await TestContext.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"{wall}: through a {stripEnd - stripStart + 1}-tile strip in {passTime:0.0} s, slowest {slowest:0.0} tiles/s"));

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(slowest, Is.LessThanOrEqualTo(burrowSpeed + 0.05f), "the walls must slow it down");
                Assert.That(passTime, Is.LessThan(12f), "it must not get stuck in them");
                // The head turns east after spawning, so the tunnel lies wherever it actually went.
                Assert.That(FindBlockersNear(trace[enteredAt].Position, trace[leftAt].Position, crushRadius + 0.4f),
                    Is.Empty,
                    "nothing solid may be left on the line the head flew along");
                Assert.That(trace[^1].Speed, Is.GreaterThan(burrowSpeed + 1f), "picks the speed back up in the open");
            });
        });
    }

#pragma warning disable CS0618 // The test reads a damage total, there is no other way to check an amount.
    [Test]
    public async Task ArmorAndSegmentDamage()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));
        var segments = new List<EntityUid>();

        float laser = 0, rifle = 0, pellet = 0;
        await Server.WaitPost(() =>
        {
            segments.AddRange(SComp<LeviathanBodyComponent>(head).Segments);
            var damageable = SEntMan.System<DamageableSystem>();

            damageable.TryChangeDamage(head, Damage(Heat, 14f));
            laser = damageable.GetTotalDamage(head).Float();
            damageable.ClearAllDamage(head);

            damageable.TryChangeDamage(head, Damage(Piercing, 75f));
            rifle = damageable.GetTotalDamage(head).Float();
            damageable.ClearAllDamage(head);

            damageable.TryChangeDamage(head, Damage(Piercing, 10f));
            pellet = damageable.GetTotalDamage(head).Float();
            damageable.ClearAllDamage(head);
        });

        Assert.Multiple(() =>
        {
            Assert.That(laser, Is.EqualTo(1f).Within(0.01f), "laser rifle: (14 - 12) / 2");
            Assert.That(rifle, Is.EqualTo(31.5f).Within(0.01f), "anti-materiel rifle: (75 - 12) / 2");
            Assert.That(pellet, Is.Zero, "a shotgun pellet does not get through");
        });

        // One hit on one segment.
        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(segments[4], Damage(Blunt, 100f)));
        await RunTicksSync(2);
        var single = await ReadAndClearDamage(head);

        // The same hit on ten segments within one tick, as an explosion would do.
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            for (var i = 0; i < 10; i++)
                damageable.TryChangeDamage(segments[i], Damage(Blunt, 100f));
        });
        await RunTicksSync(2);
        var area = await ReadAndClearDamage(head);

        // Two hits on one segment within one tick.
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            damageable.TryChangeDamage(segments[7], Damage(Blunt, 100f));
            damageable.TryChangeDamage(segments[7], Damage(Blunt, 100f));
        });
        await RunTicksSync(2);
        var twice = await ReadAndClearDamage(head);

        float segmentDamage = -1;
        await Server.WaitPost(() => segmentDamage = SEntMan.System<DamageableSystem>().GetTotalDamage(segments[7]).Float());

        Assert.Multiple(() =>
        {
            Assert.That(single, Is.EqualTo(44f).Within(0.01f), "a segment has the same armor as the head: (100 - 12) / 2");
            Assert.That(area, Is.EqualTo(single).Within(0.01f), "ten segments hit in one tick count once");
            Assert.That(twice, Is.EqualTo(single * 2f).Within(0.01f), "hits on one segment add up");
            Assert.That(segmentDamage, Is.Zero, "segments keep no damage of their own");
        });
    }
#pragma warning restore CS0618

    [Test]
    public async Task MindIsMovedOut()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));

        Entity<MindComponent> mind = default;
        await Server.WaitPost(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            mind = minds.CreateMind(null);
            minds.TransferTo(mind, head, mind: mind);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(mind.Comp.OwnedEntity, Is.Not.EqualTo(head), "the mind must not stay in the leviathan");
                Assert.That(mind.Comp.OwnedEntity, Is.Not.Null, "the mind is given a ghost instead");
                Assert.That(STryComp<MindContainerComponent>(head, out var container) && container.HasMind, Is.False);
                Assert.That(SEntMan.HasComponent<Content.Shared.Movement.Components.InputMoverComponent>(head), Is.False,
                    "nothing a player could steer with");
            });
        });
    }

    /// <summary>
    /// What a creature is given to make it playable, by the admin verb or by a ghost role, is taken back with
    /// the mind: a player's movement, and a body that would collide with the walls it is meant to fly through.
    /// </summary>
    [Test]
    public async Task MadePlayableItIsMadeScriptedAgain([Values] bool segment)
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));

        var part = head;
        Entity<MindComponent> mind = default;
        await Server.WaitPost(() =>
        {
            if (segment)
            {
                var segments = SComp<LeviathanBodyComponent>(head).Segments;
                part = segments[5];
            }

            var minds = SEntMan.System<SharedMindSystem>();
            minds.MakeSentient(part);
            mind = minds.CreateMind(null);
            minds.TransferTo(mind, part, mind: mind);
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(mind.Comp.OwnedEntity, Is.Not.EqualTo(part), "the mind is moved out");
                Assert.That(SEntMan.HasComponent<InputMoverComponent>(part), Is.False, "nothing a player could steer with is left");
                Assert.That(SEntMan.HasComponent<MobMoverComponent>(part), Is.False);
                Assert.That(SComp<PhysicsComponent>(part).BodyType, Is.EqualTo(BodyType.Kinematic), "and it does not collide with walls");
            });
        });
    }

    /// <summary>
    /// A shuttle that speeds up under the head must not leave the head with the shuttle's velocity: flying on
    /// and off a moving grid hands a body that grid's velocity, and nothing would ever take it away again.
    /// </summary>
    [Test]
    public async Task AMovingGridDoesNotCarryItAway()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));
        var transform = SEntMan.System<SharedTransformSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();

        EntityUid grid = default;
        await Server.WaitPost(() =>
        {
            Locomotion.SetCourse(head, new Vector2(1f, 0f), 5f);

            // A floor across its way, tall enough to stay under it while it slides sideways.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            var floor = mapSystem.CreateGridEntity(TestMap!.MapId);
            for (var x = 215; x <= 222; x++)
            {
                for (var y = 140; y <= 250; y++)
                    mapSystem.SetTile(floor, new Vector2i(x, y), plating);
            }

            grid = floor;
        });

        // Until the head is over the floor.
        var over = false;
        for (var i = 0; i < 300 && !over; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => over = SEntMan.GetComponent<TransformComponent>(head).GridUid == grid);
        }

        Assert.That(over, "the head must get onto the floor");

        // The floor takes off sideways with the head on it.
        await Server.WaitPost(() => physics.SetLinearVelocity(grid, new Vector2(0f, 8f)));

        for (var i = 0; i < 300 && over; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => over = SEntMan.GetComponent<TransformComponent>(head).GridUid == grid);
        }

        Assert.That(over, Is.False, "the head must fly off the floor again");

        var left = Vector2.Zero;
        await Server.WaitPost(() => left = transform.GetWorldPosition(head));
        await RunSeconds(3f);

        await Server.WaitAssertion(() =>
        {
            var now = transform.GetWorldPosition(head);
            Assert.Multiple(() =>
            {
                Assert.That(SComp<PhysicsComponent>(head).LinearVelocity, Is.EqualTo(Vector2.Zero), "it keeps no velocity of its own");
                Assert.That(MathF.Abs(now.Y - left.Y), Is.LessThan(1f), "and flies on along its course instead of sliding off sideways");
                Assert.That(now.X - left.X, Is.InRange(13f, 17f), "at its own speed");
            });
        });
    }

    /// <summary>
    /// What cannot be broken at all is not flown through either: a dash ends in front of it and the head turns
    /// aside.
    /// </summary>
    [Test]
    public async Task WhatCannotBeBrokenStopsADash()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));
        var transform = SEntMan.System<SharedTransformSystem>();

        await Server.WaitPost(() => Locomotion.SetCourse(head, new Vector2(1f, 0f), 5f));
        await RunSeconds(6f);

        Vector2 start = default, boulder = default;
        await Server.WaitPost(() =>
        {
            start = transform.GetWorldPosition(head);
            boulder = start + new Vector2(20f, 0f);
            SSpawnAtPosition(Boulder, new EntityCoordinates(TestMap!.MapUid, boulder));
            Locomotion.StartLunge(head, new Vector2(1f, 0f), 26f, 45f);
        });

        var trace = new List<Sample>();
        await Record(head, (int) (4f / TickTime), trace);
        DumpTrace("boulder", trace);

        var closest = float.MaxValue;
        var reached = 0f;
        foreach (var sample in trace)
        {
            closest = MathF.Min(closest, Vector2.Distance(sample.Position, boulder));
            reached = MathF.Max(reached, sample.Position.X - start.X);
        }

        Assert.Multiple(() =>
        {
            Assert.That(closest, Is.GreaterThan(1f), "the head does not pass through what it cannot break");
            Assert.That(trace[^1].Lunging, Is.False, "the dash is over");
            Assert.That(reached, Is.LessThan(30f), "well short of the 45 tiles it was given");
        });
    }

    /// <summary>
    /// Neither a shuttle nor a singularity removes it from the round at a touch.
    /// </summary>
    [Test]
    public async Task ShuttlesAndSingularitiesCannotRemoveIt()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f));

        await Server.WaitAssertion(() =>
        {
            var segments = SComp<LeviathanBodyComponent>(head).Segments;
            var bystander = SSpawnAtPosition(null, new EntityCoordinates(TestMap!.MapUid, new Vector2(220f, 220f)));

            foreach (var part in new[] { head, segments[0], segments[^1] })
            {
                // The event carries the singularity's own component only for those who want to read it.
                var attempt = new EventHorizonAttemptConsumeEntityEvent(part, bystander, null!);
                SEntMan.EventBus.RaiseLocalEvent(part, ref attempt);

                Assert.Multiple(() =>
                {
                    Assert.That(attempt.Cancelled, "a singularity does not swallow it");
                    Assert.That(SEntMan.HasComponent<NoFTLComponent>(part), "a shuttle does not carry it off into FTL");
                    Assert.That(SEntMan.HasComponent<FTLSmashImmuneComponent>(part), "nor erase it by arriving on top of it");
                });
            }

            var control = new EventHorizonAttemptConsumeEntityEvent(bystander, bystander, null!);
            SEntMan.EventBus.RaiseLocalEvent(bystander, ref control);
            Assert.That(control.Cancelled, Is.False, "anything else it does swallow");
        });
    }

    private async Task<EntityUid> SpawnLeviathan(Vector2 position, bool createMap = true)
    {
        if (createMap)
            await CreateTestMap();

        EntityUid head = default;
        await Server.WaitPost(() =>
        {
            head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, position));
            // These tests fly the head themselves.
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(head, false);
        });
        await RunTicksSync(2);
        return head;
    }

    /// <summary>
    /// Runs the given number of ticks and appends the head state after each of them.
    /// </summary>
    private async Task Record(EntityUid head, int ticks, List<Sample> trace, bool withSegments = false)
    {
        var transform = SEntMan.System<SharedTransformSystem>();

        for (var i = 0; i < ticks; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                var locomotion = SComp<LeviathanLocomotionComponent>(head);
                var segments = System.Array.Empty<Vector2>();

                if (withSegments)
                {
                    var bodySegments = SComp<LeviathanBodyComponent>(head).Segments;
                    segments = new Vector2[bodySegments.Count];
                    for (var s = 0; s < segments.Length; s++)
                        segments[s] = transform.GetWorldPosition(bodySegments[s]);
                }

                trace.Add(new Sample(
                    transform.GetWorldPosition(head),
                    locomotion.Heading,
                    locomotion.Speed,
                    locomotion.AngularVelocity,
                    locomotion.Lunging,
                    locomotion.Mode,
                    segments));
            });
        }
    }

    /// <summary>
    /// Distance from a point to the path the head has flown up to the given tick.
    /// </summary>
    private static float DistanceToPath(List<Sample> trace, int upTo, Vector2 point)
    {
        var best = float.MaxValue;
        for (var i = Math.Max(1, upTo - 900); i <= upTo; i++)
        {
            var a = trace[i - 1].Position;
            var b = trace[i].Position;
            var ab = b - a;
            var lengthSquared = ab.LengthSquared();
            var t = lengthSquared < 1e-9f ? 0f : Math.Clamp(Vector2.Dot(point - a, ab) / lengthSquared, 0f, 1f);
            best = MathF.Min(best, Vector2.Distance(point, a + ab * t));
        }

        return best;
    }

    private int CountSegments()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<LeviathanSegmentComponent>();
        while (query.MoveNext(out _))
            count++;

        return count;
    }

    /// <summary>
    /// Lists entities a flying creature could not pass that lie within <paramref name="width"/> of a segment.
    /// </summary>
    private List<string> FindBlockersNear(Vector2 from, Vector2 to, float width)
    {
        const int blocking = (int) (CollisionGroup.Impassable | CollisionGroup.HighImpassable);
        var transform = SEntMan.System<SharedTransformSystem>();
        var found = new List<string>();

        var query = SEntMan.EntityQueryEnumerator<FixturesComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fixtures, out var body, out var xform))
        {
            if (!body.CanCollide || xform.MapID != TestMap!.MapId || SEntMan.HasComponent<MapGridComponent>(uid))
                continue;

            var solid = false;
            foreach (var fixture in fixtures.Fixtures.Values)
                solid |= fixture.Hard && (fixture.CollisionLayer & blocking) != 0;

            if (!solid)
                continue;

            var position = transform.GetWorldPosition(xform);
            var along = to - from;
            var t = Math.Clamp(Vector2.Dot(position - from, along) / along.LengthSquared(), 0f, 1f);
            if (Vector2.Distance(position, from + along * t) <= width)
                found.Add(SEntMan.ToPrettyString(uid).ToString());
        }

        return found;
    }

#pragma warning disable CS0618
    private async Task<float> ReadAndClearDamage(EntityUid head)
    {
        float total = 0;
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            total = damageable.GetTotalDamage(head).Float();
            damageable.ClearAllDamage(head);
        });

        return total;
    }
#pragma warning restore CS0618

    private DamageSpecifier Damage(ProtoId<DamageTypePrototype> type, float amount)
    {
        return new DamageSpecifier(SProtoMan.Index(type), amount);
    }

    private static void DumpTrace(string name, List<Sample> trace)
    {
        var directory = Environment.GetEnvironmentVariable("LEVIATHAN_TRACE_DIR");
        if (string.IsNullOrEmpty(directory))
            return;

        var text = new StringBuilder("tick,x,y,heading,speed,turn_rate,lunging,segments\n");
        for (var i = 0; i < trace.Count; i++)
        {
            var sample = trace[i];
            text.Append(CultureInfo.InvariantCulture,
                $"{i},{sample.Position.X:0.###},{sample.Position.Y:0.###},{sample.Heading:0.####},{sample.Speed:0.###},{sample.AngularVelocity:0.####},{(sample.Lunging ? 1 : 0)},");

            foreach (var segment in sample.Segments)
                text.Append(CultureInfo.InvariantCulture, $"{segment.X:0.###} {segment.Y:0.###} ");

            text.Append('\n');
        }

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".csv"), text.ToString());
    }

    private readonly record struct Sample(
        Vector2 Position,
        float Heading,
        float Speed,
        float AngularVelocity,
        bool Lunging,
        LeviathanMoveMode Mode,
        Vector2[] Segments);
}
