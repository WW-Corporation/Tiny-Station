using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// The behaviour scripts, end to end: a stimulus is given and the leviathan is left to itself. Nothing in these
/// tests steers it.
/// </summary>
/// <remarks>
/// Set the environment variable LEVIATHAN_TRACE_DIR to get a CSV of every run for plotting.
/// </remarks>
[TestFixture]
[TestOf(typeof(LeviathanBrainSystem))]
public sealed class LeviathanBrainTest : GameTest
{
    private static readonly EntProtoId Leviathan = "MobSpaceLeviathan";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";

    private const string Prey = "LeviathanBrainTestPrey";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Prey}
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 50
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Critical
      200: Dead
";

    private static readonly Vector2 Home = new(200f, 200f);

    public override PoolSettings PoolSettings => PsDisconnected;

    private float TickTime => (float) SGameTiming.TickPeriod.TotalSeconds;

    private LeviathanSensesSystem Senses => SEntMan.System<LeviathanSensesSystem>();

    [Test]
    public async Task CirclesItsAnchorWhenNothingInterestsIt()
    {
        var head = await SpawnLeviathan();
        var trace = new List<Sample>();

        await Record(head, Seconds(25f), trace);
        var settled = trace.Count;
        await Record(head, Seconds(40f), trace);
        DumpTrace(nameof(CirclesItsAnchorWhenNothingInterestsIt), trace);

        float radius = 0;
        await Server.WaitPost(() => radius = SComp<LeviathanBrainComponent>(head).RoamRadius);

        Assert.Multiple(() =>
        {
            for (var i = settled; i < trace.Count; i++)
            {
                Assert.That(trace[i].Behavior, Is.EqualTo(LeviathanBehavior.Roam), $"tick {i}");
                Assert.That(Vector2.Distance(trace[i].Position, Home), Is.InRange(radius - 3f, radius + 3f), $"tick {i}: stays on its ring");
                Assert.That(trace[i].Lunging, Is.False);
            }
        });
    }

    [Test]
    public async Task WeakNoiseIsIgnored()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(3f);

        // One gunshot's worth of noise is below suspicion.
        await Server.WaitPost(() => Senses.ReportNoise(new MapCoordinates(Home + new Vector2(60f, 0f), TestMap!.MapId), 200f, 25f));

        var trace = new List<Sample>();
        await Record(head, Seconds(10f), trace);

        Assert.That(trace, Has.All.Matches<Sample>(sample => sample.Behavior == LeviathanBehavior.Roam));
    }

    /// <summary>
    /// A noise that makes it suspicious is looked at up close and then let go. No dash is spent on it.
    /// </summary>
    [Test]
    public async Task SuspiciousNoiseIsInspectedNotStruck()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(3f);

        var place = Home + new Vector2(70f, 10f);
        await Server.WaitPost(() => Senses.ReportNoise(new MapCoordinates(place, TestMap!.MapId), 200f, 60f));

        var trace = new List<Sample>();
        await Record(head, Seconds(45f), trace);
        DumpTrace(nameof(SuspiciousNoiseIsInspectedNotStruck), trace);

        float inspectRadius = 0;
        await Server.WaitPost(() => inspectRadius = SComp<LeviathanBrainComponent>(head).InspectRadius);

        var closest = float.MaxValue;
        var inspected = false;
        foreach (var sample in trace)
        {
            closest = MathF.Min(closest, Vector2.Distance(sample.Position, place));
            inspected |= sample.Behavior == LeviathanBehavior.Inspect;
        }

        Assert.Multiple(() =>
        {
            Assert.That(inspected, "it must go and look");
            Assert.That(closest, Is.LessThan(inspectRadius + 4f), "and get close enough to see the place");
            Assert.That(trace, Has.None.Matches<Sample>(sample => sample.Lunging || sample.Behavior == LeviathanBehavior.Strike),
                "suspicion alone is not worth a strike");
            Assert.That(trace[^1].Behavior, Is.EqualTo(LeviathanBehavior.Roam), "finding nothing, it lets the place go");
        });
    }

    /// <summary>
    /// A loud noise is struck: run-up, warning, dash through the place. The dash never starts sooner than the
    /// warning time after the warning, which is all the notice prey gets.
    /// </summary>
    [Test]
    public async Task LoudNoiseIsStruckAfterAWarning()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(3f);

        var place = Home + new Vector2(60f, -20f);
        await Server.WaitPost(() => Senses.ReportNoise(new MapCoordinates(place, TestMap!.MapId), 200f, 100f));

        var trace = new List<Sample>();
        await Record(head, Seconds(45f), trace);
        DumpTrace(nameof(LoudNoiseIsStruckAfterAWarning), trace);

        float warningTime = 0;
        TimeSpan nextStrike = default, now = default;
        await Server.WaitPost(() =>
        {
            var brain = SComp<LeviathanBrainComponent>(head);
            warningTime = brain.StrikeWarning;
            nextStrike = brain.NextStrike;
            now = SGameTiming.CurTime;
        });

        var warnedAt = trace.FindIndex(sample => sample.Phase == LeviathanStrikePhase.Warning);
        var dashedAt = trace.FindIndex(sample => sample.Lunging);

        var closest = float.MaxValue;
        var closestSpeed = 0f;
        foreach (var sample in trace)
        {
            var distance = Vector2.Distance(sample.Position, place);
            if (distance >= closest)
                continue;

            closest = distance;
            closestSpeed = sample.Speed;
        }

        Assert.That(warnedAt, Is.GreaterThanOrEqualTo(0), "the strike must be announced");
        Assert.That(dashedAt, Is.GreaterThan(warnedAt), "and the dash comes after the warning");

        Assert.Multiple(() =>
        {
            Assert.That((dashedAt - warnedAt) * TickTime, Is.GreaterThanOrEqualTo(warningTime - 0.1f), "prey gets the full warning time");
            Assert.That(closest, Is.LessThan(2f), "the dash goes through the place");
            Assert.That(closestSpeed, Is.GreaterThan(15f), "at dash speed");
            Assert.That(trace[^1].Behavior, Is.Not.EqualTo(LeviathanBehavior.Strike), "afterwards it lets go");
            Assert.That(trace[^1].Lunging, Is.False);
            Assert.That(nextStrike, Is.GreaterThan(now - TimeSpan.FromSeconds(45)), "the strike went on cooldown");
        });
    }

    /// <summary>
    /// Prey standing in the open in front of it is noticed, run down, bitten and swallowed.
    /// </summary>
    [Test]
    public async Task VisiblePreyIsRunDownAndSwallowed()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(1f);

        EntityUid prey = default;
        await Server.WaitPost(() =>
        {
            // On the ring it is about to fly along, so it comes into its close sight on its own.
            prey = SSpawnAtPosition(Prey, new EntityCoordinates(TestMap!.MapUid, Home + new Vector2(0f, -25f)));
        });

        var trace = new List<Sample>();
        var swallowedAt = -1;
        for (var second = 0; second < 90 && swallowedAt < 0; second++)
        {
            await Record(head, Seconds(1f), trace);
            await Server.WaitPost(() =>
            {
                if (SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey))
                    swallowedAt = trace.Count;
            });
        }

        DumpTrace(nameof(VisiblePreyIsRunDownAndSwallowed), trace);

        Assert.That(swallowedAt, Is.GreaterThan(0), "prey left in the open must end up in its stomach");
        Assert.That(trace, Has.Some.Matches<Sample>(sample => sample.Behavior is LeviathanBehavior.Chase or LeviathanBehavior.Strike),
            "it must have gone for the prey on purpose");

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<LeviathanAttacksSystem>().GetStomachCount(head), Is.EqualTo(1)));
    }

    /// <summary>
    /// Whoever shoots it from far away and out of its sight becomes the target of its next strike.
    /// </summary>
    [Test]
    public async Task ShooterIsStruckBack()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(2f);

        var hideout = Home + new Vector2(-80f, 30f);
        EntityUid shooter = default;
        await Server.WaitPost(() =>
        {
            shooter = SSpawnAtPosition(Prey, new EntityCoordinates(TestMap!.MapUid, hideout));
            SEntMan.System<DamageableSystem>().TryChangeDamage(
                head,
                new DamageSpecifier(SProtoMan.Index(Piercing), 75f),
                origin: shooter);
        });

        var trace = new List<Sample>();
        await Record(head, Seconds(1f), trace);

        await Server.WaitAssertion(() =>
        {
            var brain = SComp<LeviathanBrainComponent>(head);
            Assert.Multiple(() =>
            {
                Assert.That(brain.Behavior, Is.EqualTo(LeviathanBehavior.Strike), "pain is answered with a strike at once");
                Assert.That(brain.Target, Is.EqualTo(shooter));
            });
        });

        await Record(head, Seconds(40f), trace);
        DumpTrace(nameof(ShooterIsStruckBack), trace);

        var closest = float.MaxValue;
        foreach (var sample in trace)
            closest = MathF.Min(closest, Vector2.Distance(sample.Position, hideout));

#pragma warning disable CS0618 // Reads a damage total, there is no other way to check an amount.
        await Server.WaitAssertion(() =>
        {
            var swallowed = SEntMan.System<SharedContainerSystem>().IsEntityInContainer(shooter);
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(shooter).Float();
            Assert.Multiple(() =>
            {
                Assert.That(closest, Is.LessThan(4f), "the strike goes to where the shooter stands");
                Assert.That(swallowed || damage >= 80f, "and the shooter does not get away with it");
            });
        });
#pragma warning restore CS0618
    }

    [Test]
    public async Task LeavesWhenOrdered()
    {
        var head = await SpawnLeviathan();
        await RunSeconds(2f);

        await Server.WaitPost(() =>
        {
            var brain = SEntMan.System<LeviathanBrainSystem>();
            brain.OrderLeave(head, new Vector2(0f, 1f));
            // Even a target-worthy noise does not turn it back.
            Senses.ReportNoise(new MapCoordinates(Home + new Vector2(40f, -40f), TestMap!.MapId), 200f, 100f);
        });

        var trace = new List<Sample>();
        await Record(head, Seconds(20f), trace);

        Assert.Multiple(() =>
        {
            Assert.That(trace[^1].Position.Y - Home.Y, Is.GreaterThan(120f), "it flies off along the ordered direction");
            Assert.That(trace, Has.All.Matches<Sample>(sample => sample.Behavior == LeviathanBehavior.Leave));
        });
    }

    /// <summary>
    /// A strike at something hundreds of tiles away is flown all the way there: the time a strike is allowed
    /// for lining up only starts once it is within range. This is how raids on far-off wrecks get there.
    /// </summary>
    [Test]
    public async Task AStrikeFarAwayIsNotGivenUpOnTheWay()
    {
        var head = await SpawnLeviathan();
        var place = Home + new Vector2(330f, 0f);

        await Server.WaitPost(() => SEntMan.System<LeviathanBrainSystem>().OrderStrike(head, place));

        var trace = new List<Sample>();
        await Record(head, Seconds(22f), trace);

        Assert.Multiple(() =>
        {
            Assert.That(trace, Has.All.Matches<Sample>(sample =>
                    sample.Behavior == LeviathanBehavior.Strike && sample.Phase == LeviathanStrikePhase.Align),
                "after 22 seconds it is still on its way");
            Assert.That(Vector2.Distance(trace[^1].Position, place), Is.LessThan(150f), "with most of the distance behind it");
        });

        await Record(head, Seconds(22f), trace);
        DumpTrace("brain-far-strike", trace);

        Assert.That(trace.Exists(sample => sample.Lunging && Vector2.Distance(sample.Position, place) < 5f),
            "and in the end it dashes through the place");
    }

    /// <summary>
    /// Around a station it follows the outline instead of a circle: along the long sides it flies no further
    /// out than at the ends, so no side stays beyond its senses.
    /// </summary>
    [Test]
    public async Task FollowsTheOutlineOfALongStation()
    {
        var head = await SpawnLeviathan();

        const float halfLong = 70f;
        const float halfShort = 20f;
        const float margin = 25f;
        var center = Home + new Vector2(0f, 70f);

        await Server.WaitPost(() =>
            SEntMan.System<LeviathanBrainSystem>().SetAnchorBox(head, center, new Vector2(1f, 0f), halfLong, halfShort, margin));

        var trace = new List<Sample>();
        await Record(head, Seconds(150f), trace);
        DumpTrace("brain-box", trace);

        // How far outside the box each sample is, once it has had time to get to its distance.
        var nearest = float.MaxValue;
        var furthest = 0f;
        var reach = new Vector2(float.MaxValue, float.MaxValue);
        var reachMax = new Vector2(float.MinValue, float.MinValue);
        for (var i = Seconds(25f); i < trace.Count; i++)
        {
            var offset = trace[i].Position - center;
            var outside = new Vector2(
                MathF.Max(MathF.Abs(offset.X) - halfLong, 0f),
                MathF.Max(MathF.Abs(offset.Y) - halfShort, 0f)).Length();

            nearest = MathF.Min(nearest, outside);
            furthest = MathF.Max(furthest, outside);
            reach = Vector2.Min(reach, offset);
            reachMax = Vector2.Max(reachMax, offset);
        }

        Assert.Multiple(() =>
        {
            Assert.That(nearest, Is.GreaterThan(18f), "it keeps its distance from every side");
            Assert.That(furthest, Is.LessThan(40f), "and nowhere strays far from them: a circle would be 78 tiles off the long sides");
            Assert.That(reach.X, Is.LessThan(-halfLong - 5f), "it has been around the far end");
            Assert.That(reachMax.X, Is.GreaterThan(halfLong + 5f), "and the near one");
            Assert.That(reach.Y, Is.LessThan(-halfShort - 5f), "past one long side");
            Assert.That(reachMax.Y, Is.GreaterThan(halfShort + 5f), "and the other");
        });
    }

    private int Seconds(float seconds)
    {
        return (int) (seconds / TickTime);
    }

    private async Task<EntityUid> SpawnLeviathan()
    {
        await CreateTestMap();

        EntityUid head = default;
        await Server.WaitPost(() => head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, Home)));
        await RunTicksSync(2);
        return head;
    }

    private async Task Record(EntityUid head, int ticks, List<Sample> trace)
    {
        var transform = SEntMan.System<SharedTransformSystem>();

        for (var i = 0; i < ticks; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                var locomotion = SComp<LeviathanLocomotionComponent>(head);
                var brain = SComp<LeviathanBrainComponent>(head);
                trace.Add(new Sample(
                    transform.GetWorldPosition(head),
                    locomotion.Heading,
                    locomotion.Speed,
                    locomotion.Lunging,
                    brain.Behavior,
                    brain.Phase));
            });
        }
    }

    private static void DumpTrace(string name, List<Sample> trace)
    {
        var directory = Environment.GetEnvironmentVariable("LEVIATHAN_TRACE_DIR");
        if (string.IsNullOrEmpty(directory))
            return;

        var text = new StringBuilder("tick,x,y,heading,speed,turn_rate,lunging,segments,behavior,phase\n");
        for (var i = 0; i < trace.Count; i++)
        {
            var sample = trace[i];
            text.Append(CultureInfo.InvariantCulture,
                $"{i},{sample.Position.X:0.###},{sample.Position.Y:0.###},{sample.Heading:0.####},{sample.Speed:0.###},0,{(sample.Lunging ? 1 : 0)},,{sample.Behavior},{sample.Phase}\n");
        }

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".csv"), text.ToString());
    }

    private readonly record struct Sample(
        Vector2 Position,
        float Heading,
        float Speed,
        bool Lunging,
        LeviathanBehavior Behavior,
        LeviathanStrikePhase Phase);
}
