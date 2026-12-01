using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Tinystation.Leviathan;

/// <summary>
/// A player the leviathan has noticed is sent the heartbeat. Runs with a connected client so that the sound
/// really travels to it.
/// </summary>
[TestFixture]
[TestOf(typeof(LeviathanSensesSystem))]
public sealed class LeviathanHeartbeatTest : GameTest
{
    private static readonly EntProtoId Leviathan = "MobSpaceLeviathan";

    [Test]
    public async Task NoticedPlayerHearsTheHeartbeat()
    {
        await CreateTestMap();

        EntityUid head = default, noticed = default, unseen = default;
        await Server.WaitPost(() =>
        {
            head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 200f)));
            SEntMan.System<LeviathanLocomotionSystem>().SetFrozen(head, true);
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(head, false);

            // The head faces south: one creature in front of it, one far behind.
            noticed = SSpawnAtPosition("MobHuman", new EntityCoordinates(TestMap.MapUid, new Vector2(200f, 190f)));
            unseen = SSpawnAtPosition("MobHuman", new EntityCoordinates(TestMap.MapUid, new Vector2(200f, 260f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession, noticed, true);
        });

        await RunSeconds(3f);
        await RunUntilSynced();

        await Server.WaitAssertion(() =>
        {
            var comp = SComp<LeviathanSensesComponent>(head);
            var senses = SEntMan.System<LeviathanSensesSystem>();
            var tracked = comp.Tracked;
            var beats = comp.Heartbeats;

            Assert.Multiple(() =>
            {
                Assert.That(senses.GetInterest(head, noticed), Is.GreaterThanOrEqualTo(comp.SuspicionThreshold));
                Assert.That(beats.TryGetValue(noticed, out var beat) && beat.Next > SGameTiming.CurTime,
                    "a noticed player must have been sent the heartbeat");
                Assert.That(tracked.ContainsKey(unseen), Is.False, "the other one it has not noticed");
                Assert.That(beats.ContainsKey(unseen), Is.False, "and so that one hears nothing");
            });
        });
    }

    /// <summary>
    /// The leviathan does not know who made a noise, only where: whoever stands there hears the heartbeat. Once
    /// the place has become a target the quick heartbeat starts at once, without waiting for the slow one to end.
    /// </summary>
    [Test]
    public async Task PlayerAtANoticedNoiseHearsTheHeartbeat()
    {
        await CreateTestMap();

        // The head faces south; the player is far behind it, where it neither sees nor feels anything.
        var place = new Vector2(200f, 250f);
        EntityUid head = default, player = default;
        await Server.WaitPost(() =>
        {
            head = SSpawnAtPosition(Leviathan, new EntityCoordinates(TestMap!.MapUid, new Vector2(200f, 200f)));
            SEntMan.System<LeviathanLocomotionSystem>().SetFrozen(head, true);
            SEntMan.System<LeviathanBrainSystem>().SetEnabled(head, false);

            player = SSpawnAtPosition("MobHuman", new EntityCoordinates(TestMap.MapUid, place));
            Server.PlayerMan.SetAttachedEntity(ServerSession, player, true);
        });

        var senses = SEntMan.System<LeviathanSensesSystem>();
        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var beats = SComp<LeviathanSensesComponent>(head).Heartbeats;
            Assert.That(beats.ContainsKey(player), Is.False, "unnoticed, the player hears nothing");
            senses.ReportNoise(new MapCoordinates(place + new Vector2(2f, 0f), TestMap!.MapId), 200f, 40f);
        });

        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var comp = SComp<LeviathanSensesComponent>(head);
            var tracked = comp.Tracked;
            var beats = comp.Heartbeats;
            Assert.That(tracked.ContainsKey(player), Is.False, "it still does not know of the player");
            Assert.That(beats.TryGetValue(player, out var beat) && !beat.Hunted,
                "a noise it is suspicious of gives the slow heartbeat to whoever stands there");

            senses.ReportNoise(new MapCoordinates(place + new Vector2(2f, 0f), TestMap!.MapId), 200f, 45f);
        });

        await RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var beats = SComp<LeviathanSensesComponent>(head).Heartbeats;
            Assert.That(beats.TryGetValue(player, out var beat) && beat.Hunted,
                "the quick heartbeat starts as soon as the place is a target, long before the slow one has ended");
        });
    }
}
