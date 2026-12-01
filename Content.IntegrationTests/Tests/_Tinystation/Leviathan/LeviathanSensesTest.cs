using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Server.Shuttles.Systems;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// What the leviathan notices and what it does not. The head is frozen in place facing south, so "in front"
/// is towards negative Y.
/// </summary>
[TestFixture]
[TestOf(typeof(LeviathanSensesSystem))]
public sealed class LeviathanSensesTest : GameTest
{
    private static readonly EntProtoId Leviathan = "MobSpaceLeviathan";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";

    private const string Prey = "LeviathanTestPrey";
    private const string Holder = "LeviathanTestHolder";
    private const string Weapon = "LeviathanTestWeapon";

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

- type: entity
  id: {Holder}
  components:
  - type: ContainerContainer

- type: entity
  id: {Weapon}
  components:
  - type: Item
";

    public override PoolSettings PoolSettings => PsDisconnected;

    private LeviathanSensesSystem Senses => SEntMan.System<LeviathanSensesSystem>();

    [Test]
    public async Task SeesPreyInFrontAndMovementFaster()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid still = default, moving = default;
        await Server.WaitPost(() =>
        {
            still = SpawnPrey(new Vector2(200f, 180f));
            moving = SpawnPrey(new Vector2(190f, 185f));
        });

        // The velocity is refreshed every tick: a body left alone is slowed down by friction.
        for (var i = 0; i < 60; i++)
        {
            await Server.WaitPost(() => SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(moving, new Vector2(1f, 0f)));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            var stillInterest = Senses.GetInterest(head, still);
            var movingInterest = Senses.GetInterest(head, moving);

            Assert.Multiple(() =>
            {
                // 15 per second standing still, 40 per second moving.
                Assert.That(stillInterest, Is.InRange(22f, 36f), "a still creature is noticed slowly");
                Assert.That(movingInterest, Is.InRange(65f, 90f), "a moving creature is noticed fast");
                Assert.That(Senses.TryGetAttention(head, out var attention) && attention.Entity == moving,
                    "the mover holds its attention");
            });
        });
    }

    [Test]
    public async Task SeesOnlyInsideItsConeAndRange()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid farBehind = default, closeBehind = default, beyondRange = default, sideInCone = default, sideOutOfCone = default;
        await Server.WaitPost(() =>
        {
            farBehind = SpawnPrey(new Vector2(200f, 220f));
            closeBehind = SpawnPrey(new Vector2(200f, 208f));
            beyondRange = SpawnPrey(new Vector2(200f, 155f));
            // 60 degrees off the heading is inside the 140 degree cone, 80 degrees is outside of it.
            sideInCone = SpawnPrey(new Vector2(200f, 200f) + Direction(-90f + 60f) * 25f);
            sideOutOfCone = SpawnPrey(new Vector2(200f, 200f) + Direction(-90f + 80f) * 25f);
        });

        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Senses.GetInterest(head, farBehind), Is.Zero, "20 tiles behind the head is out of sight");
                Assert.That(Senses.GetInterest(head, closeBehind), Is.GreaterThan(15f), "within 12 tiles it sees all around");
                Assert.That(Senses.GetInterest(head, beyondRange), Is.Zero, "45 tiles ahead is beyond its sight");
                Assert.That(Senses.GetInterest(head, sideInCone), Is.GreaterThan(15f), "inside the cone");
                Assert.That(Senses.GetInterest(head, sideOutOfCone), Is.Zero, "outside the cone");
            });
        });
    }

    [Test]
    public async Task WallsHidePreyWindowsDoNot([Values("WallSolid", "ReinforcedWindow")] string barrier)
    {
        await CreateTestMap();
        await BuildBarrier(barrier);

        var head = await SpawnFrozenLeviathan(new Vector2(50.5f, 25.5f), false);
        EntityUid prey = default;
        await Server.WaitPost(() => prey = SpawnPrey(new Vector2(50.5f, 5.5f)));

        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            var interest = Senses.GetInterest(head, prey);
            if (barrier == "WallSolid")
                Assert.That(interest, Is.Zero, "a wall hides whoever stands behind it");
            else
                Assert.That(interest, Is.GreaterThan(15f), "a window does not");
        });
    }

    /// <summary>
    /// Behind a wall, under eight tiles from the head: walking is quiet, running is felt. Right next to the head
    /// everything alive is felt on top of being seen.
    /// </summary>
    [Test]
    public async Task LifeSenseFeelsRunnersThroughWalls()
    {
        await CreateTestMap();
        await BuildBarrier("WallSolid");

        var head = await SpawnFrozenLeviathan(new Vector2(50.5f, 15.5f), false);
        EntityUid walker = default, runner = default, hugger = default, bystander = default;
        await Server.WaitPost(() =>
        {
            walker = SpawnPrey(new Vector2(47.5f, 8.5f));
            runner = SpawnPrey(new Vector2(53.5f, 8.5f));
            // Both of these stand still on the head's side of the wall and are seen: one within reach of the
            // sense of life, the other not. Neither stands in front of the maw, where it would be bitten.
            hugger = SpawnPrey(new Vector2(53f, 15.5f));
            bystander = SpawnPrey(new Vector2(57f, 21f));
        });

        // The velocities are refreshed every tick: on a floor a body is slowed down by friction.
        for (var i = 0; i < 45; i++)
        {
            await Server.WaitPost(() =>
            {
                var physics = SEntMan.System<SharedPhysicsSystem>();
                var transform = SEntMan.System<SharedTransformSystem>();
                transform.SetWorldPosition(walker, new Vector2(47.5f, 8.5f));
                transform.SetWorldPosition(runner, new Vector2(53.5f, 8.5f));
                physics.SetLinearVelocity(walker, new Vector2(2.4f, 0f));
                physics.SetLinearVelocity(runner, new Vector2(4.5f, 0f));
            });
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Senses.GetInterest(head, walker), Is.Zero, "walking behind a wall goes unnoticed");
                Assert.That(Senses.GetInterest(head, runner), Is.GreaterThan(20f), "running behind a wall is felt");
                Assert.That(Senses.GetInterest(head, hugger), Is.GreaterThan(50f), "within three tiles a creature is both seen and felt");
                Assert.That(Senses.GetInterest(head, bystander), Is.InRange(12f, 35f), "further away it is only seen");
            });
        });
    }

    [Test]
    public async Task PreyInsideAContainerIsNotNoticed()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid hidden = default, exposed = default;
        await Server.WaitPost(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            var holder = SSpawnAtPosition(Holder, new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 190f)));
            hidden = SpawnPrey(new Vector2(200f, 190f));
            Assert.That(containers.Insert(hidden, containers.EnsureContainer<Container>(holder, "hideout")));

            exposed = SpawnPrey(new Vector2(203f, 190f));
        });

        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Senses.GetInterest(head, hidden), Is.Zero, "a creature in a locker does not exist for it");
                Assert.That(Senses.GetInterest(head, exposed), Is.GreaterThan(15f));
            });
        });
    }

    [Test]
    public async Task LostPreyLeavesAMemoryOfItsPlace()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));
        var seenAt = new Vector2(200f, 185f);

        EntityUid prey = default;
        await Server.WaitPost(() => prey = SpawnPrey(seenAt));
        await RunSeconds(3f);

        float interestWhenSeen = 0;
        await Server.WaitPost(() =>
        {
            interestWhenSeen = Senses.GetInterest(head, prey);
            SEntMan.System<SharedTransformSystem>().SetWorldPosition(prey, new Vector2(200f, 400f));
        });
        Assert.That(interestWhenSeen, Is.GreaterThan(30f));

        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
            Assert.That(Senses.GetInterest(head, prey), Is.InRange(1f, interestWhenSeen), "interest fades, it does not vanish at once"));

        await RunSeconds(7f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Senses.GetInterest(head, prey), Is.Zero, "after six seconds without contact the creature is lost");
            Assert.That(Senses.TryGetAttention(head, out var attention), "but the place is remembered");
            Assert.Multiple(() =>
            {
                Assert.That(attention.Entity, Is.Null);
                Assert.That(Vector2.Distance(attention.Position, seenAt), Is.LessThan(0.5f));
            });
        });
    }

    [Test]
    public async Task HearsNoiseWithinItsRangeOnly()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));
        var near = new Vector2(200f, 220f);
        var far = new Vector2(300f, 200f);

        await Server.WaitPost(() =>
        {
            var map = TestMap!.MapId;
            // Behind the head and out of sight: hearing needs no line of sight.
            Senses.ReportNoise(new MapCoordinates(near, map), 25f, 25f);
            Senses.ReportNoise(new MapCoordinates(far, map), 25f, 25f);
        });

        await Server.WaitAssertion(() =>
        {
            var stimuli = SComp<LeviathanSensesComponent>(head).Stimuli;
            Assert.That(stimuli, Has.Count.EqualTo(1), "only the noise within range is heard");
            Assert.That(Vector2.Distance(stimuli[0].Position, near), Is.LessThan(0.01f));
        });

        // Repeated noise at the same place adds up instead of making a new entry.
        await Server.WaitPost(() => Senses.ReportNoise(new MapCoordinates(near + new Vector2(1f, 0f), TestMap!.MapId), 25f, 25f));
        await Server.WaitAssertion(() =>
        {
            var stimuli = SComp<LeviathanSensesComponent>(head).Stimuli;
            Assert.That(stimuli, Has.Count.EqualTo(1));
            Assert.That(stimuli[0].Interest, Is.GreaterThan(40f));
        });
    }

    /// <summary>
    /// A place where blood was spilled keeps drawing it back: looked at and found empty it is left alone for a
    /// minute, not forgotten. A noise looked at is forgotten for good.
    /// </summary>
    [Test]
    public async Task BloodDrawsItBackNoiseDoesNot()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));
        var kill = new Vector2(200f, 240f);
        var bang = new Vector2(240f, 240f);

        await Server.WaitPost(() =>
        {
            Senses.ReportBlood(head, kill, 60f);
            Senses.ReportNoise(new MapCoordinates(bang, TestMap!.MapId), 200f, 50f);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(Senses.TryGetAttention(head, out var attention) && Vector2.Distance(attention.Position, kill) < 0.01f,
                "blood is the stronger pull");

            // Both places are looked at and nothing is there.
            Senses.DismissStimuli(head, kill, 8f);
            Senses.DismissStimuli(head, bang, 8f);
            Assert.That(Senses.TryGetAttention(head, out _), Is.False, "for now nothing draws it");
        });

        await RunSeconds(62f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Senses.TryGetAttention(head, out var attention), "a minute later the blood draws it again");
            Assert.Multiple(() =>
            {
                Assert.That(Vector2.Distance(attention.Position, kill), Is.LessThan(0.01f));
                Assert.That(attention.Interest, Is.InRange(45f, 58f), "a little fainter than it was");
                Assert.That(SComp<LeviathanSensesComponent>(head).Stimuli, Has.Count.EqualTo(1), "the noise is gone for good");
            });
        });
    }

    [Test]
    public async Task HearsSpeechButNotWhispers()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid speaker = default, distant = default;
        await Server.WaitPost(() =>
        {
            // Both stand behind the head, where it cannot see them.
            var holderA = SSpawnAtPosition(Holder, new EntityCoordinates(TestMap!.MapUid, new Vector2(203f, 206f)));
            var holderB = SSpawnAtPosition(Holder, new EntityCoordinates(TestMap.MapUid, new Vector2(200f, 230f)));
            speaker = holderA;
            distant = holderB;

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new EntitySpokeEvent(speaker, "quiet", null, "q....t"));
        });

        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanSensesComponent>(head).Stimuli, Is.Empty, "a whisper is not heard"));

        await Server.WaitPost(() =>
        {
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new EntitySpokeEvent(distant, "far away", null, null));
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new EntitySpokeEvent(speaker, "loud", null, null));
        });

        await Server.WaitAssertion(() =>
        {
            var stimuli = SComp<LeviathanSensesComponent>(head).Stimuli;
            Assert.That(stimuli, Has.Count.EqualTo(1), "speech is heard at 8 tiles, not at 30");
            Assert.That(Vector2.Distance(stimuli[0].Position, new Vector2(203f, 206f)), Is.LessThan(0.01f));
        });
    }

    /// <summary>
    /// Whoever hurts it is known to it at once, wherever they stand, and the weapon is traced to its holder.
    /// </summary>
    [Test]
    public async Task PainPointsAtTheOffender()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid sniper = default, plinker = default;
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            // Far behind the head, where neither sight nor the sense of life reaches.
            sniper = SpawnPrey(new Vector2(200f, 260f));
            plinker = SpawnPrey(new Vector2(260f, 260f));

            // The sniper fires a weapon: the damage reports the weapon, which lies in the sniper's hands.
            var weapon = SEntMan.SpawnAttachedTo(Weapon, new EntityCoordinates(sniper, Vector2.Zero));
            damageable.TryChangeDamage(head, Damage(75f), origin: weapon);

            // The plinker's shot is absorbed by the armor entirely and still counts as an offence.
            damageable.TryChangeDamage(head, Damage(8f), origin: plinker);
        });

        await RunTicksSync(12);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Senses.TryGetRetaliation(head, out var offender, out var position), "it must know who hurt it");
            Assert.Multiple(() =>
            {
                Assert.That(offender, Is.EqualTo(sniper), "the one who hurt it more, traced from the weapon to its holder");
                Assert.That(Vector2.Distance(position, new Vector2(200f, 260f)), Is.LessThan(0.5f));
                Assert.That(Senses.GetInterest(head, sniper), Is.EqualTo(100f), "pain needs no line of sight");
                var pain = SComp<LeviathanSensesComponent>(head).Pain;
                Assert.That(pain.ContainsKey(plinker), "an absorbed hit is remembered too");
            });
        });
    }

    /// <summary>
    /// Sight is blocked by what blocks it for the crew. Another creature or a locker in the way stops a bullet
    /// but hides nobody.
    /// </summary>
    [Test]
    public async Task CreaturesAndFurnitureDoNotHidePrey()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        EntityUid prey = default;
        await Server.WaitPost(() =>
        {
            // In front of the head, in one line: a creature, a locker, and the prey behind both.
            SpawnPrey(new Vector2(200f, 192f));
            SSpawnAtPosition("LockerSteel", new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 188f)));
            prey = SpawnPrey(new Vector2(200f, 184f));
        });

        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That(Senses.GetInterest(head, prey), Is.GreaterThan(15f), "standing behind someone else is not hiding"));
    }

    /// <summary>
    /// It hears engines, not movement. A shuttle under thrust grows more interesting wherever it flies, and the
    /// place the leviathan cares about moves with it. A wreck adrift is silent however fast it drifts.
    /// </summary>
    [Test]
    public async Task HearsShuttlesUnderThrustNotDriftingWrecks()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        // Both behind the head, where it sees nothing.
        EntityUid shuttle = default, wreck = default;
        await Server.WaitPost(() =>
        {
            shuttle = BuildFloor(new Vector2(190f, 250f));
            wreck = BuildFloor(new Vector2(240f, 250f));

            var physics = SEntMan.System<SharedPhysicsSystem>();
            physics.SetLinearVelocity(shuttle, new Vector2(6f, 0f));
            physics.SetLinearVelocity(wreck, new Vector2(0f, 6f));
            SEntMan.System<ThrusterSystem>().EnableLinearThrustDirection(SComp<ShuttleComponent>(shuttle), DirectionFlag.North);
        });

        await RunSeconds(6.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Senses.TryGetAttention(head, out var attention), "it has heard something");

            var transform = SEntMan.System<SharedTransformSystem>();
            var center = transform.GetWorldPosition(shuttle) + new Vector2(1.5f, 1.5f);
            var stimuli = SComp<LeviathanSensesComponent>(head).Stimuli;

            Assert.Multiple(() =>
            {
                Assert.That(attention.Source, Is.EqualTo(shuttle), "and what it listens to is the shuttle itself");
                Assert.That(attention.Interest, Is.GreaterThan(30f), "seconds of engine noise add up although the shuttle flies on");
                Assert.That(Vector2.Distance(attention.Position, center), Is.LessThan(8f), "and the place moves with the shuttle");
                Assert.That(stimuli, Has.Count.EqualTo(1), "the drifting wreck made no sound");
                Assert.That(Senses.CountThrustingShuttles(TestMap!.MapId), Is.EqualTo(1));
                Assert.That(Senses.TryGetNoisePosition(head, shuttle, out var heard) && Vector2.Distance(heard, center) < 8f);
            });
        });
    }

    [Test]
    public async Task AGhostIsNeverTheOffender()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));

        await Server.WaitPost(() =>
        {
            // An admin who damages it while ghosting is not something it can strike back at.
            var ghost = SSpawnAtPosition("MobObserver", new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 260f)));
            SEntMan.System<DamageableSystem>().TryChangeDamage(head, Damage(75f), origin: ghost);
        });

        await RunTicksSync(12);
        await Server.WaitAssertion(() => Assert.That(Senses.TryGetRetaliation(head, out _, out _), Is.False));
    }

    /// <summary>
    /// More blood in the same place is still only a place to come back to: it never adds up to a target.
    /// </summary>
    [Test]
    public async Task BloodDoesNotPileUp()
    {
        var head = await SpawnFrozenLeviathan(new Vector2(200f, 200f));
        var kill = new Vector2(200f, 240f);

        await Server.WaitAssertion(() =>
        {
            Senses.ReportBlood(head, kill, 60f);
            Senses.ReportBlood(head, kill + new Vector2(1f, 0f), 60f);
            Senses.ReportBlood(head, kill + new Vector2(0f, 1f), 60f);

            Assert.That(Senses.TryGetAttention(head, out var attention));
            Assert.That(attention.Interest, Is.LessThan(SComp<LeviathanSensesComponent>(head).TargetThreshold),
                "three kills in one room do not make the room a target");
        });
    }

    /// <summary>
    /// A three by three floor adrift in space, centered on the given point.
    /// </summary>
    private EntityUid BuildFloor(Vector2 center)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        var grid = mapSystem.CreateGridEntity(TestMap!.MapId);
        SEntMan.System<SharedTransformSystem>().SetWorldPosition(grid, center - new Vector2(1.5f, 1.5f));

        for (var x = 0; x < 3; x++)
        {
            for (var y = 0; y < 3; y++)
                mapSystem.SetTile(grid, new Vector2i(x, y), plating);
        }

        return grid;
    }

    private async Task<EntityUid> SpawnFrozenLeviathan(Vector2 position, bool createMap = true)
    {
        if (createMap)
            await CreateTestMap();

        EntityUid head = default;
        await Server.WaitPost(() =>
        {
            head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, position));
            SEntMan.System<LeviathanLocomotionSystem>().SetFrozen(head, true);
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(head, false);
        });

        await RunTicksSync(2);
        return head;
    }

    private EntityUid SpawnPrey(Vector2 position)
    {
        return SSpawnAtPosition(Prey, new EntityCoordinates(TestMap!.MapUid, position));
    }

    /// <summary>
    /// A floor from x 40 to 60, y 0 to 30, with a row of the given structure across it at y 10.
    /// </summary>
    private async Task BuildBarrier(string prototype)
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            var grid = mapSystem.CreateGridEntity(TestMap!.MapId);

            for (var x = 40; x <= 60; x++)
            {
                for (var y = 0; y <= 30; y++)
                    mapSystem.SetTile(grid, new Vector2i(x, y), plating);
            }

            for (var x = 40; x <= 60; x++)
                SSpawnAtPosition(prototype, new EntityCoordinates(grid, new Vector2(x + 0.5f, 10.5f)));
        });

        await RunTicksSync(2);
    }

    private DamageSpecifier Damage(float amount)
    {
        return new DamageSpecifier(SProtoMan.Index(Piercing), amount);
    }

    private static Vector2 Direction(float degrees)
    {
        var radians = degrees * MathF.PI / 180f;
        return new Vector2(MathF.Cos(radians), MathF.Sin(radians));
    }
}
