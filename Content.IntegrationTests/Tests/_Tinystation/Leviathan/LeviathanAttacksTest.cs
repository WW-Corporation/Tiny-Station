using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._Goobstation.SpaceWhale;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Shared._Tinystation.Leviathan;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// The attacks of the leviathan, each provoked on purpose. The head is frozen facing south unless a test
/// needs it to move.
/// </summary>
[TestFixture]
[TestOf(typeof(LeviathanAttacksSystem))]
public sealed class LeviathanAttacksTest : GameTest
{
    private static readonly EntProtoId Leviathan = "MobSpaceLeviathan";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    private const string Prey = "LeviathanAttackTestPrey";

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

    public override PoolSettings PoolSettings => PsDisconnected;

    private LeviathanAttacksSystem Attacks => SEntMan.System<LeviathanAttacksSystem>();

    private LeviathanLocomotionSystem Locomotion => SEntMan.System<LeviathanLocomotionSystem>();

    private SharedTransformSystem Xform => SEntMan.System<SharedTransformSystem>();

    [Test]
    public async Task BiteDownsPreyAndItIsSwallowed()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        EntityUid prey = default;
        await Server.WaitPost(() => prey = SpawnPrey(new Vector2(200f, 197.5f)));

        await RunTicksSync(3);
        var afterBite = await ReadDamage(prey);
        Assert.That(afterBite, Is.EqualTo(130f).Within(0.5f), "one bite: 70 blunt and 60 slash");

        await RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(SComp<MobStateComponent>(prey).CurrentState, Is.Not.EqualTo(MobState.Alive), "the bite puts prey down");
                Assert.That(containers.IsEntityInContainer(prey), "prey that is down in front of the maw is swallowed");
                Assert.That(Attacks.GetStomachCount(head), Is.EqualTo(1));
                Assert.That(SEntMan.HasComponent<WhaleEatenCorpseComponent>(prey), "swallowed prey is marked for digestion");
            });

            Assert.That(Attacks.Regurgitate(head), Is.EqualTo(1));

            Assert.Multiple(() =>
            {
                Assert.That(containers.IsEntityInContainer(prey), Is.False, "thrown up prey lies in the open");
                Assert.That(SEntMan.HasComponent<WhaleEatenCorpseComponent>(prey), Is.False, "and is no longer digested");
                Assert.That(Attacks.GetStomachCount(head), Is.Zero);
            });
        });

        // The body now lies right at the maw. It must not go straight back in.
        await RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey), Is.False, "what was thrown up is left alone for a while"));
    }

    [Test]
    public async Task BiteAndMawOnlyReachForward()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        EntityUid beside = default, downBehind = default;
        await Server.WaitPost(() =>
        {
            // Within bite range, but to the side and behind the head.
            beside = SpawnPrey(new Vector2(203f, 201f));
            downBehind = SpawnPrey(new Vector2(200f, 202.5f));
            SEntMan.System<DamageableSystem>().TryChangeDamage(downBehind, Damage(150f));
        });

        await RunSeconds(2f);

        var besideDamage = await ReadDamage(beside);
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(besideDamage, Is.Zero, "prey beside the head is out of the bite");
                Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(downBehind), Is.False,
                    "a body behind the head is not swallowed");
            });
        });
    }

    [Test]
    public async Task LungeThrowsWhatItHits()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), false);

        await Server.WaitPost(() => Locomotion.SetCourse(head, new Vector2(1f, 0f), 5f));
        await RunSeconds(6f);

        EntityUid first = default, rammed = default, aside = default;
        Vector2 start = default;
        await Server.WaitPost(() =>
        {
            start = Xform.GetWorldPosition(head);
            // Two creatures in the way, one right on the line and one a little off it, and one well aside.
            first = SpawnPrey(start + new Vector2(16f, 0f));
            rammed = SpawnPrey(start + new Vector2(19f, 0.6f));
            aside = SpawnPrey(start + new Vector2(18f, 9f));
            Locomotion.StartLunge(head, new Vector2(1f, 0f), 26f, 40f);
        });

        await RunSeconds(2.5f);

        var firstDamage = await ReadDamage(first);
        var ram = await ReadDamage(rammed);
        var missed = await ReadDamage(aside);
        await Server.WaitAssertion(() =>
        {
            var landed = Xform.GetWorldPosition(rammed);
            Assert.Multiple(() =>
            {
                Assert.That(firstDamage, Is.EqualTo(80f).Within(0.5f), "what is in the way of a dash is rammed, not bitten as well");
                Assert.That(ram, Is.EqualTo(80f).Within(0.5f), "and so is the next one");
                Assert.That(missed, Is.Zero, "and nothing nine tiles off the line: a lunge can be sidestepped");
                Assert.That(Vector2.Distance(landed, start + new Vector2(19f, 0.6f)), Is.GreaterThan(2f), "the rammed one is thrown");
            });
        });
    }

    [Test]
    public async Task MovingBodyKnocksPreyAway()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), false);

        // Straight flight for a while, so the body lies stretched out behind the head.
        await Server.WaitPost(() => Locomotion.SetCourse(head, new Vector2(1f, 0f), 5f));
        await RunSeconds(8f);

        EntityUid prey = default;
        await Server.WaitPost(() =>
        {
            var segments = SComp<LeviathanBodyComponent>(head).Segments;
            prey = SpawnPrey(Xform.GetWorldPosition(segments[12]) + new Vector2(0f, 0.8f));
        });

        await RunSeconds(0.7f);

        var touched = await ReadDamage(prey);
        Assert.That(touched, Is.EqualTo(15f).Within(0.5f), "the moving body hits once, then leaves the creature alone for a second");

        // A frozen leviathan does not hurt by touch.
        EntityUid safe = default;
        await Server.WaitPost(() =>
        {
            Locomotion.SetFrozen(head, true);
            var segments = SComp<LeviathanBodyComponent>(head).Segments;
            safe = SpawnPrey(Xform.GetWorldPosition(segments[6]) + new Vector2(0f, 0.8f));
        });

        await RunSeconds(1f);
        Assert.That(await ReadDamage(safe), Is.Zero, "a body that does not move does not hurt");
    }

    [Test]
    public async Task TailWhipWarnsThenHits()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        EntityUid first = default, second = default, tailSegment = default;
        float warning = 0;
        await Server.WaitPost(() =>
        {
            var segments = SComp<LeviathanBodyComponent>(head).Segments;
            warning = SComp<LeviathanAttacksComponent>(head).WhipWarning;
            tailSegment = segments[26];

            // Two creatures standing at the tail are enough to provoke it.
            first = SpawnPrey(Xform.GetWorldPosition(segments[24]) + new Vector2(1.5f, 0f));
            second = SpawnPrey(Xform.GetWorldPosition(segments[27]) + new Vector2(1.5f, 0f));
        });

        await RunSeconds(0.6f);

        var duringWarning = await ReadDamage(first);
        await Server.WaitAssertion(() =>
        {
            var appearance = SEntMan.System<SharedAppearanceSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(SComp<LeviathanAttacksComponent>(head).WhipSwingAt, Is.Not.Null, "the whip is announced");
                Assert.That(appearance.TryGetData<bool>(tailSegment, LeviathanVisuals.Warning, out var glowing) && glowing,
                    "the tail glows while the whip is announced");
                Assert.That(duringWarning, Is.Zero, "nothing is hit during the warning");
            });
        });

        await RunSeconds(warning + 1f);

        var firstDamage = await ReadDamage(first);
        var secondDamage = await ReadDamage(second);
        await Server.WaitAssertion(() =>
        {
            var appearance = SEntMan.System<SharedAppearanceSystem>();
            var attacks = SComp<LeviathanAttacksComponent>(head);
            Assert.Multiple(() =>
            {
                Assert.That(firstDamage, Is.EqualTo(50f).Within(0.5f), "the whip hits everyone at the tail once");
                Assert.That(secondDamage, Is.EqualTo(50f).Within(0.5f));
                Assert.That(appearance.TryGetData<bool>(tailSegment, LeviathanVisuals.Warning, out var glowing) && glowing,
                    Is.False,
                    "the glow ends with the swing");
                Assert.That(attacks.NextWhip, Is.GreaterThan(SGameTiming.CurTime), "the whip goes on cooldown");
                Assert.That(attacks.WhipSwingAt, Is.Null);
            });
        });
    }

    [Test]
    public async Task HitOnTheTailProvokesAWhip()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        await Server.WaitPost(() =>
        {
            var segments = SComp<LeviathanBodyComponent>(head).Segments;
            var attacker = SpawnPrey(Xform.GetWorldPosition(segments[25]) + new Vector2(6f, 0f));
            SEntMan.System<DamageableSystem>().TryChangeDamage(segments[25], Damage(40f), origin: attacker);
        });

        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanAttacksComponent>(head).WhipSwingAt, Is.Not.Null, "striking the tail provokes a whip"));

        // A hit near the head does not.
        var other = await SpawnLeviathan(new Vector2(260f, 200f), true, false);
        await Server.WaitPost(() =>
        {
            var segments = SComp<LeviathanBodyComponent>(other).Segments;
            SEntMan.System<DamageableSystem>().TryChangeDamage(segments[3], Damage(40f));
        });

        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanAttacksComponent>(other).WhipSwingAt, Is.Null, "the front of the body has no whip"));
    }

    [Test]
    public async Task RoarStunsACrowdButNotALoner()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        // One creature near the head is not a crowd. It stands behind and to the side, out of the bite.
        EntityUid loner = default;
        await Server.WaitPost(() => loner = SpawnHuman(new Vector2(205f, 204f)));
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanAttacksComponent>(head).NextRoar, Is.LessThanOrEqualTo(SGameTiming.CurTime), "no roar at one creature"));

        var crowd = new List<EntityUid> { loner };
        await Server.WaitPost(() =>
        {
            crowd.Add(SpawnHuman(new Vector2(194f, 204f)));
            crowd.Add(SpawnHuman(new Vector2(200f, 207f)));
        });

        await RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<LeviathanAttacksComponent>(head).NextRoar, Is.GreaterThan(SGameTiming.CurTime), "three creatures provoke a roar");
            foreach (var human in crowd)
                Assert.That(SEntMan.HasComponent<StunnedComponent>(human), $"{SEntMan.ToPrettyString(human)} must be stunned by the roar");
        });
    }

    [Test]
    public async Task BurstOfDamageProvokesARoar()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        await Server.WaitPost(() =>
            SEntMan.System<DamageableSystem>().TryChangeDamage(head, Damage(100f), ignoreResistances: true));
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanAttacksComponent>(head).NextRoar, Is.LessThanOrEqualTo(SGameTiming.CurTime), "100 damage is below the trigger"));

        await Server.WaitPost(() =>
            SEntMan.System<DamageableSystem>().TryChangeDamage(head, Damage(100f), ignoreResistances: true));
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<LeviathanAttacksComponent>(head).NextRoar, Is.GreaterThan(SGameTiming.CurTime), "200 damage within three seconds provokes a roar"));
    }

    [Test]
    public async Task SwallowedAreReleasedWhenItDies()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        EntityUid prey = default;
        await Server.WaitPost(() =>
        {
            prey = SpawnPrey(new Vector2(200f, 198f));
            SEntMan.System<DamageableSystem>().TryChangeDamage(prey, Damage(150f));
        });

        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey), "a body in front of the maw is swallowed"));

        await Server.WaitPost(() =>
            SEntMan.System<DamageableSystem>().TryChangeDamage(head, Damage(6000f), ignoreResistances: true));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.Deleted(head), "6000 damage kills it");
                Assert.That(SEntMan.Deleted(prey), Is.False, "what it had swallowed survives its death");
                Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(prey), Is.False);
                Assert.That(SEntMan.HasComponent<WhaleEatenCorpseComponent>(prey), Is.False);
            });
        });
    }

    /// <summary>
    /// Going back to sleep it digests what it carries away: the bodies are gone and it heals for each, exactly
    /// as it would have a few minutes after the meal.
    /// </summary>
    [Test]
    public async Task DigestsWhatItCarriesAway()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);

        EntityUid prey = default;
        await Server.WaitPost(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            prey = SpawnPrey(new Vector2(200f, 198f));
            damageable.TryChangeDamage(prey, Damage(150f));
            damageable.TryChangeDamage(head, Damage(1000f), ignoreResistances: true);
        });

        await RunSeconds(1f);
        var hurt = await ReadDamage(head);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Attacks.GetStomachCount(head), Is.EqualTo(1), "the body in front of the maw is swallowed");
            Assert.That(Attacks.Digest(head), Is.EqualTo(1));
        });

        await RunTicksSync(3);
        var healed = await ReadDamage(head);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.Deleted(prey), "the body is gone");
                Assert.That(Attacks.GetStomachCount(head), Is.Zero);
                Assert.That(hurt - healed, Is.EqualTo(300f).Within(1f), "and the leviathan has healed for the meal");
            });
        });
    }

    /// <summary>
    /// A thing with a player's mind in it that a swallowed creature carries, a brain in a jar or a personal AI,
    /// is left where the creature lay instead of being digested with it.
    /// </summary>
    [Test]
    public async Task CarriedMindsAreLeftBehind()
    {
        var head = await SpawnLeviathan(new Vector2(200f, 200f), true);
        var place = new Vector2(200f, 198f);

        EntityUid prey = default, carried = default, trinket = default;
        await Server.WaitPost(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            var minds = SEntMan.System<SharedMindSystem>();

            prey = SpawnPrey(place);
            var pocket = containers.EnsureContainer<Container>(prey, "pocket");

            carried = SSpawnAtPosition(null, new EntityCoordinates(TestMap!.MapUid, place));
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, carried, mind: mind);

            trinket = SSpawnAtPosition(null, new EntityCoordinates(TestMap.MapUid, place));

            Assert.That(containers.Insert(carried, pocket));
            Assert.That(containers.Insert(trinket, pocket));
            SEntMan.System<DamageableSystem>().TryChangeDamage(prey, Damage(150f));
        });

        await RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(Attacks.GetStomachCount(head), Is.EqualTo(1), "the body is swallowed");
                Assert.That(containers.IsEntityInContainer(carried), Is.False, "what has a mind in it is not");
                Assert.That(Vector2.Distance(Xform.GetWorldPosition(carried), place), Is.LessThan(1f), "it lies where the body lay");
                Assert.That(containers.IsEntityInContainer(trinket), "everything else the body carried goes with it");
            });
        });
    }

    private async Task<EntityUid> SpawnLeviathan(Vector2 position, bool frozen, bool createMap = true)
    {
        if (createMap)
            await CreateTestMap();

        EntityUid head = default;
        await Server.WaitPost(() =>
        {
            head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, position));
            // The tests place the head and the prey themselves; the scripts would fly it elsewhere.
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(head, false);
            if (frozen)
                Locomotion.SetFrozen(head, true);
        });

        await RunTicksSync(2);
        return head;
    }

    private EntityUid SpawnPrey(Vector2 position)
    {
        return SSpawnAtPosition(Prey, new EntityCoordinates(TestMap!.MapUid, position));
    }

    private EntityUid SpawnHuman(Vector2 position)
    {
        return SSpawnAtPosition("MobHuman", new EntityCoordinates(TestMap!.MapUid, position));
    }

#pragma warning disable CS0618 // The tests read damage totals, there is no other way to check an amount.
    private async Task<float> ReadDamage(EntityUid uid)
    {
        float total = 0;
        await Server.WaitPost(() => total = SEntMan.System<DamageableSystem>().GetTotalDamage(uid).Float());
        return total;
    }
#pragma warning restore CS0618

    private DamageSpecifier Damage(float amount)
    {
        return new DamageSpecifier(SProtoMan.Index(Blunt), amount);
    }
}
