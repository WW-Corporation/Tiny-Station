using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._Goobstation.SpaceWhale.Threat;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.Console;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// When the leviathan enters the round, what brings it to the station and what sends it away. A bare floor
/// marked as a station stands in for the real one; every wait that takes minutes in play is cut to seconds.
/// </summary>
[TestFixture]
[TestOf(typeof(LeviathanDirectorSystem))]
public sealed class LeviathanDirectorTest : GameTest
{
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<DamageTypePrototype> Structural = "Structural";

    private const string Prey = "LeviathanDirectorTestPrey";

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

    /// <summary>
    /// The stand-in station is a square floor of this many tiles a side, centered on this point.
    /// </summary>
    private const int StationSize = 40;

    private static readonly Vector2 StationCenter = new(20f, 20f);

    [SidedDependency(Side.Server)] private readonly IConsoleHost _console = default!;

    public override PoolSettings PoolSettings => PsDisconnected;

    private LeviathanDirectorSystem Director => SEntMan.System<LeviathanDirectorSystem>();

    private float StationRadius => StationSize * MathF.Sqrt(2f) * 0.5f;

    [Test]
    public async Task OnlyAHeavyBlastInDeepSpaceWakesIt()
    {
        await BuildStation();
        var map = TestMap!.MapId;

        await Server.WaitAssertion(() =>
        {
            // A grenade far out in space.
            Explode(new Vector2(300f, 20f), 400f);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "a grenade is not enough");

            // A syndicate bomb 50 tiles from the hull.
            Explode(StationCenter + new Vector2(StationRadius + 50f, 0f), 4000f);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "a bomb near the station does not count");

            // The same bomb on the station itself.
            Explode(StationCenter, 4000f);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "a bomb on the station does not count");

            // And 150 tiles out in open space.
            Explode(StationCenter + new Vector2(StationRadius + 150f, 0f), 4000f);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Awake), "a heavy bomb in deep space wakes it");
        });

        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.Leviathan, Is.Not.Null);
            var leviathan = Director.Leviathan!.Value;
            var distance = Vector2.Distance(SEntMan.System<SharedTransformSystem>().GetWorldPosition(leviathan), StationCenter);

            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.HasComponent<LeviathanDirectedComponent>(leviathan));
                Assert.That(distance, Is.GreaterThan(400f), "it appears on its far circle, not at the station");
                Assert.That(Director.Call, Is.LessThan(5f), "the call starts from nothing");
                Assert.That(SEntMan.System<SharedTransformSystem>().GetMapId(leviathan), Is.EqualTo(map));
            });
        });
    }

    [Test]
    public async Task ACannonadeWakesItABurstDoesNot()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleWakeCannonadeShots, 5);

        EntityUid gun = default, elsewhere = default;
        await Server.WaitAssertion(() =>
        {
            gun = SSpawnAtPosition(null, new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 200f)));

            // A gun on a map that has no station to come to.
            var other = SEntMan.System<SharedMapSystem>().CreateMap(out _);
            elsewhere = SSpawnAtPosition(null, new EntityCoordinates(other, Vector2.Zero));

            // Any amount of small arms fire in space: nothing. A long burst of a rapid-fire ship gun, or a
            // whole battery fired at once: all of it within a second is one.
            for (var i = 0; i < 200; i++)
            {
                Director.ReportGunshot(gun, false, true);
                Director.ReportGunshot(gun, true, true);
            }

            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "a burst, however many rounds, is not a cannonade");
        });

        // Guns that keep firing where there is no station are nobody's cannonade.
        for (var second = 0; second < 6; second++)
        {
            await RunSeconds(1.1f);
            await Server.WaitPost(() => Director.ReportGunshot(elsewhere, true, true));
        }

        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "fire on another map does not count"));

        // The first burst still counts as one second of fire: the window is two minutes. Three more seconds.
        for (var second = 0; second < 3; second++)
        {
            await RunSeconds(1.1f);
            await Server.WaitPost(() => Director.ReportGunshot(gun, true, true));
        }

        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "four seconds of fire are one short"));

        await RunSeconds(1.1f);
        await Server.WaitAssertion(() =>
        {
            Director.ReportGunshot(gun, true, true);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Awake), "the fifth second of a cannonade wakes it");
            SEntMan.DeleteEntity(SEntMan.GetComponent<TransformComponent>(elsewhere).MapUid);
        });
    }

    [Test]
    public async Task WakesOnItsOwnOnlyLateAndOnlyByChance()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomInterval, 1f);
        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomChance, 1f);

        // Certain to wake on every roll, but the round is too young for a roll.
        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomAfter, 1000000f);
        await RunSeconds(4f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "not before its time"));

        // Old enough, but the chance is zero.
        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomAfter, 0f);
        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomChance, 0f);
        await RunSeconds(4f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "not without the roll"));

        await OverrideCVar(Side.Server, CCVars.WhaleWakeRandomChance, 1f);
        await RunSeconds(4f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Awake), "late in the round and the roll came up"));
    }

    [Test]
    public async Task TheOldWhaleSwitchSilencesTheDirector()
    {
        await BuildStation();

        EntityUid leviathan = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.TryAwaken("test"));
            leviathan = Director.Leviathan!.Value;
        });

        await OverrideCVar(Side.Server, CCVars.WhaleLegacy, true);
        await RunSeconds(2.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "switched off mid-story, it is taken out of the round");
                Assert.That(SEntMan.Deleted(leviathan), "and does not stay behind");
                Assert.That(Director.GetVisitStatus().Killed, Is.False, "which is not a kill");
            });

            Explode(StationCenter + new Vector2(StationRadius + 150f, 0f), 4000f);
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "with the old whale on, the director wakes nothing");
                Assert.That(Director.TryAwaken("test", true), Is.False, "not even when told to");
            });

            // The blast has woken the old whale's own threat scale on this shared server: put it back.
            SEntMan.System<WhaleThreatSystem>().ResetAll("test");
        });
    }

    /// <summary>
    /// The call grows by itself, pulls the circle in, warns the station, and at its peak announces the visit.
    /// </summary>
    [Test]
    public async Task TheCallBringsItCloserAndThenToTheStation()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleVisitOmen, 3f);

        await Server.WaitAssertion(() => Assert.That(Director.TryAwaken("test")));
        await RunSeconds(3f);

        float farRing = 0, callAfterWaiting = 0;
        await Server.WaitPost(() =>
        {
            farRing = Director.GetVisitStatus().RingRadius;
            callAfterWaiting = Director.Call;
        });

        Assert.That(callAfterWaiting, Is.InRange(0.3f, 2f), "the call grows on its own while it is awake");

        await Server.WaitPost(() => Director.SetCall(275f));
        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            var ring = Director.GetVisitStatus().RingRadius;
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Awake));
                Assert.That(ring, Is.LessThan(farRing - 100f), "half way to the visit the circle has closed in");
                Assert.That(ring, Is.GreaterThan(StationRadius + 150f));
            });
        });

        await Server.WaitPost(() => Director.SetCall(400f));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Omen), "at its peak the call announces the visit"));

        // The omen is over in three seconds, but the visit only begins once it has flown in.
        await RunSeconds(4f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Omen), "still on its way"));

        await RunSeconds(40f);
        await Server.WaitAssertion(() =>
        {
            var leviathan = Director.Leviathan!.Value;
            var distance = Vector2.Distance(SEntMan.System<SharedTransformSystem>().GetWorldPosition(leviathan), StationCenter);
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Visit), "the visit begins when it arrives");
                Assert.That(distance, Is.LessThan(StationRadius + 85f));
            });
        });
    }

    /// <summary>
    /// A visit that finds nothing ends by itself: the leviathan flies off and is gone, asleep until woken anew.
    /// </summary>
    [Test]
    public async Task AVisitThatFindsNothingEndsAndItSleepsAgain()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleVisitPatience, 4f);
        await OverrideCVar(Side.Server, CCVars.WhaleVisitMax, 4f);
        await OverrideCVar(Side.Server, CCVars.WhaleRingFar, 60f);
        await OverrideCVar(Side.Server, CCVars.WhaleRingNear, 40f);

        await StartVisit();
        EntityUid leviathan = default;
        await Server.WaitPost(() => leviathan = Director.Leviathan!.Value);

        await RunSeconds(5f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Leaving), "patience ran out"));

        await RunSeconds(25f);
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "one awakening is one visit");
                Assert.That(Director.Leviathan, Is.Null);
                Assert.That(SEntMan.Deleted(leviathan), "it is gone from the round");
                Assert.That(Director.Call, Is.Zero);
            });

            Assert.That(Director.TryAwaken("test"), "and can be woken again");
        });
    }

    [Test]
    public async Task ASatedLeviathanLeaves()
    {
        await BuildStation();
        await StartVisit();

        await Server.WaitPost(() =>
        {
            // With nobody playing one meal is enough. The meal is handed to it directly.
            var crew = SSpawnAtPosition("MobHuman", new EntityCoordinates(TestMap!.MapUid, StationCenter));
            var ev = new LeviathanSwallowedEvent(crew);
            SEntMan.EventBus.RaiseLocalEvent(Director.Leviathan!.Value, ref ev);
        });

        await RunSeconds(2f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Leaving), "fed, it goes"));
    }

    /// <summary>
    /// Enough pain during a visit makes it give up whatever it has swallowed and go.
    /// </summary>
    [Test]
    public async Task PainMakesItThrowUpItsPreyAndLeave()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleVisitPain, 300f);
        await StartVisit();

        EntityUid leviathan = default, prey = default;
        await Server.WaitPost(() =>
        {
            leviathan = Director.Leviathan!.Value;
            SEntMan.System<LeviathanLocomotionSystem>().SetFrozen(leviathan, true);
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(leviathan, false);

            // A body right in front of its maw. An animal is a third of a meal, so the visit goes on.
            var transform = SEntMan.System<SharedTransformSystem>();
            var position = transform.GetWorldPosition(leviathan) + transform.GetWorldRotation(leviathan).ToWorldVec() * 2f;
            prey = SSpawnAtPosition(Prey, new EntityCoordinates(TestMap!.MapUid, position));
            SEntMan.System<DamageableSystem>().TryChangeDamage(prey, Damage(150f));
        });

        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey), "the body is swallowed");
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Visit));
        });

        // Pain is the health it has actually lost: a hit of a kind its body does not take at all, and hits its
        // hide soaks up, are not pain.
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            damageable.TryChangeDamage(leviathan, new DamageSpecifier(SProtoMan.Index(Structural), 5000f));
            for (var i = 0; i < 100; i++)
                damageable.TryChangeDamage(leviathan, Damage(10f));
        });

        await RunSeconds(2f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Visit), "what does not hurt does not drive it off"));

        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(leviathan, Damage(350f), ignoreResistances: true));
        await RunSeconds(2f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Leaving), "hurt enough, it goes");
                Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey), Is.False, "and gives up what it swallowed");
                Assert.That(SEntMan.Deleted(prey), Is.False);
            });
        });
    }

#pragma warning disable CS0618 // The test reads a damage total, there is no other way to check an amount.
    [Test]
    public async Task ItKeepsItsWoundsBetweenVisits()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleRingFar, 60f);
        await OverrideCVar(Side.Server, CCVars.WhaleRingNear, 40f);
        await StartVisit();

        await Server.WaitPost(() =>
        {
            SEntMan.System<DamageableSystem>().TryChangeDamage(Director.Leviathan!.Value, Damage(700f), ignoreResistances: true);
            Assert.That(Director.TryOrderLeave());
        });

        await RunSeconds(25f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep)));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.TryAwaken("test"));
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(Director.Leviathan!.Value).Float();
            Assert.That(damage, Is.EqualTo(700f).Within(1f), "it comes back as hurt as it left");
        });
    }
#pragma warning restore CS0618

    [Test]
    public async Task AKilledLeviathanDoesNotComeBack()
    {
        await BuildStation();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.TryAwaken("test"));
            SEntMan.System<DamageableSystem>().TryChangeDamage(Director.Leviathan!.Value, Damage(6000f), ignoreResistances: true);
        });

        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep));
                Assert.That(Director.Leviathan, Is.Null);
                Assert.That(Director.GetVisitStatus().Killed);
                Assert.That(Director.TryAwaken("test"), Is.False, "killed, it stays gone for the round");
            });

            Explode(StationCenter + new Vector2(StationRadius + 150f, 0f), 4000f);
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep));

            Director.Reset();
            Assert.That(Director.TryAwaken("test"), "a new round starts clean");
        });
    }

    /// <summary>
    /// The debug commands that need no player run from the server console without errors and do what they say.
    /// </summary>
    /// <summary>
    /// Once it has been sent away, an admin who steers it by hand or orders a strike does not strand it at the
    /// station: the order to leave is given again.
    /// </summary>
    [Test]
    public async Task ItLeavesEvenIfDistracted()
    {
        await BuildStation();
        await StartVisit();

        EntityUid leviathan = default;
        await Server.WaitAssertion(() =>
        {
            leviathan = Director.Leviathan!.Value;
            Assert.That(Director.TryOrderLeave());

            var brain = SEntMan.System<LeviathanBrainSystem>();
            brain.OrderStrike(leviathan, StationCenter);
            brain.SetEnabled(leviathan, false);
        });

        await RunSeconds(2.5f);
        await Server.WaitAssertion(() =>
        {
            var brain = SComp<LeviathanBrainComponent>(leviathan);
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Leaving));
                Assert.That(brain.Enabled, "its scripts are switched back on");
                Assert.That(brain.Behavior, Is.EqualTo(LeviathanBehavior.Leave), "and it is on its way out again");
            });
        });
    }

    /// <summary>
    /// The omen is the time it takes to close in: the circle shrinks over all of it instead of jumping to the
    /// station, and the visit does not begin before it is over.
    /// </summary>
    [Test]
    public async Task ItClosesInOverTheWholeOmen()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleVisitOmen, 20f);
        await OverrideCVar(Side.Server, CCVars.WhaleRingFar, 220f);

        var far = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.TryAwaken("test"));
            far = Director.GetVisitStatus().RingRadius;
            Assert.That(Director.TryStartVisit(false));
        });

        await RunSeconds(10.5f);
        await Server.WaitAssertion(() =>
        {
            var radius = Director.GetVisitStatus().RingRadius;
            var arrival = StationRadius + 25f;
            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Omen));
                Assert.That(radius, Is.InRange(arrival + 60f, far - 60f), "halfway through the omen the circle is halfway in");
            });
        });
    }

    /// <summary>
    /// A visit that has found nothing by half of its patience starts looking into the hull: it comes to a place
    /// just outside the station, on the side it is on. Being sent there by the director is not a discovery and
    /// buys the visit no extra time.
    /// </summary>
    [Test]
    public async Task HalfwayThroughAQuietVisitItNosesAtTheHull()
    {
        await BuildStation();
        await OverrideCVar(Side.Server, CCVars.WhaleVisitPatience, 20f);
        await OverrideCVar(Side.Server, CCVars.WhaleVisitMax, 120f);
        await OverrideCVar(Side.Server, CCVars.WhaleVisitPatienceBonus, 30f);

        await StartVisit();
        EntityUid leviathan = default;
        await Server.WaitPost(() => leviathan = Director.Leviathan!.Value);

        await RunSeconds(8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<LeviathanBrainComponent>(leviathan).Behavior, Is.EqualTo(LeviathanBehavior.Roam),
                "for the first half it only circles");
        });

        await RunSeconds(4f);
        await Server.WaitAssertion(() =>
        {
            var brain = SComp<LeviathanBrainComponent>(leviathan);
            var place = brain.TargetPosition;

            // How far outside the square floor of the station the place lies.
            var outside = new Vector2(
                MathF.Max(MathF.Max(-place.X, place.X - StationSize), 0f),
                MathF.Max(MathF.Max(-place.Y, place.Y - StationSize), 0f)).Length();

            var own = SEntMan.System<SharedTransformSystem>().GetWorldPosition(leviathan);

            Assert.Multiple(() =>
            {
                Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Visit));
                Assert.That(brain.Behavior, Is.EqualTo(LeviathanBehavior.Inspect), "past the half it goes to look at the hull");
                Assert.That(outside, Is.InRange(1f, 5f), "at a place just outside it, so it does not bite deep");
                Assert.That(Vector2.Dot(place - StationCenter, own - StationCenter), Is.GreaterThan(0f), "on its own side of the station");
                Assert.That(Director.GetVisitStatus().Patience, Is.LessThan(10f), "and that buys the visit no extra time");
            });
        });
    }

    [Test]
    public async Task ConsoleCommandsWork()
    {
        await BuildStation();

        await Server.WaitAssertion(() =>
        {
            // From the server console a point is on the map of the station.
            _console.ExecuteCommand("whalespawn 300,5 310");
            var spawned = EntityUid.Invalid;
            var query = SEntMan.EntityQueryEnumerator<LeviathanComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.MapID == TestMap!.MapId)
                    spawned = uid;
            }

            Assert.That(spawned.IsValid(), "whalespawn x y works without a player");
            Assert.That(Vector2.Distance(SEntMan.System<SharedTransformSystem>().GetWorldPosition(spawned), new Vector2(300.5f, 310f)),
                Is.LessThan(0.01f));
            SEntMan.DeleteEntity(spawned);

            _console.ExecuteCommand("whalestatus");
            _console.ExecuteCommand("whalewake");
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Awake), "whalewake");

            _console.ExecuteCommand("whalecall 123,5");
            Assert.That(Director.Call, Is.EqualTo(123.5f).Within(0.01f), "whalecall accepts a decimal comma");
            _console.ExecuteCommand("whalecall 250.5");
            Assert.That(Director.Call, Is.EqualTo(250.5f).Within(0.01f), "and a decimal point");

            _console.ExecuteCommand("whalevisit now");
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Omen), "whalevisit now: on its way, the visit begins on arrival");

            _console.ExecuteCommand("whalestatus");
            _console.ExecuteCommand("whaleleave");
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Leaving), "whaleleave");

            _console.ExecuteCommand("whalereset");
            Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Asleep), "whalereset");

            _console.ExecuteCommand("whalewake");
            _console.ExecuteCommand("whalesteer auto");
            _console.ExecuteCommand("whalekill");
        });

        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.GetVisitStatus().Killed, "whalekill");
            _console.ExecuteCommand("whalereset");
        });
    }

    /// <summary>
    /// A square floor on the test map, marked as a station so the director has something to haunt.
    /// </summary>
    private async Task BuildStation()
    {
        await CreateTestMap();

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            var grid = mapSystem.CreateGridEntity(TestMap!.MapId);

            for (var x = 0; x < StationSize; x++)
            {
                for (var y = 0; y < StationSize; y++)
                    mapSystem.SetTile(grid, new Vector2i(x, y), plating);
            }

            SEntMan.EnsureComponent<BecomesStationComponent>(grid);
            SEntMan.EnsureComponent<StationMemberComponent>(grid);

            // A previous test in this fixture may have left the director mid-story.
            Director.Reset();
        });

        await RunTicksSync(2);
    }

    /// <summary>
    /// Wakes the leviathan, puts it next to the station instead of waiting for it to fly in, and starts the visit.
    /// </summary>
    private async Task StartVisit()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Director.TryAwaken("test"));
            var leviathan = Director.Leviathan!.Value;
            SEntMan.System<SharedTransformSystem>().SetWorldPosition(leviathan, StationCenter + new Vector2(StationRadius + 30f, 0f));
            SEntMan.System<LeviathanBodySystem>().ResetTrail(leviathan);
            Assert.That(Director.TryStartVisit(true));
        });

        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(Director.Stage, Is.EqualTo(LeviathanStage.Visit), "at the station the visit begins"));
    }

    private void Explode(Vector2 position, float intensity)
    {
        SEntMan.EventBus.RaiseEvent(
            EventSource.Local,
            new SpaceWhaleExplosionEvent(new MapCoordinates(position, TestMap!.MapId), intensity, null));
    }

    private DamageSpecifier Damage(float amount)
    {
        return new DamageSpecifier(SProtoMan.Index(Blunt), amount);
    }
}
