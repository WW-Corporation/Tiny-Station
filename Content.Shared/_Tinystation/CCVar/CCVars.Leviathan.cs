using Robust.Shared.Configuration;

// Tinystation added - space leviathan director CVars, kept out of vanilla CCVars to avoid merge conflicts
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>
    ///     Falls back to the old space whale (its brain, body, threat and spawn logic) instead of the leviathan
    ///     director. Kept until the new boss has been proven in play.
    /// </summary>
    public static readonly CVarDef<bool> WhaleLegacy =
        CVarDef.Create("whale.legacy", false, CVar.SERVERONLY);

    /// <summary>
    ///     An explosion at least this strong, in open space and far enough from the station, wakes the leviathan.
    ///     High on purpose: a grenade is 150 to 400, a syndicate bomb is 4000.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeExplosionForce =
        CVarDef.Create("whale.wake_explosion_force", 3000f, CVar.SERVERONLY);

    /// <summary>
    ///     How far from the station, in tiles, an explosion has to be to wake the leviathan. Closer ones never do,
    ///     so nothing blown up next to an airlock can call it by accident.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeExplosionDistance =
        CVarDef.Create("whale.wake_explosion_distance", 100f, CVar.SERVERONLY);

    /// <summary>
    ///     This many ship gun shots within <see cref="WhaleWakeCannonadeWindow"/> wake the leviathan. All shots
    ///     fired within the same second count as one, whatever the number of guns and their rate of fire, so
    ///     this is really the number of seconds the guns have to keep firing.
    /// </summary>
    public static readonly CVarDef<int> WhaleWakeCannonadeShots =
        CVarDef.Create("whale.wake_cannonade_shots", 30, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds over which ship gun shots are counted for <see cref="WhaleWakeCannonadeShots"/>.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeCannonadeWindow =
        CVarDef.Create("whale.wake_cannonade_window", 120f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds into the round before the leviathan may wake on its own.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeRandomAfter =
        CVarDef.Create("whale.wake_random_after", 3600f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds between two rolls for the leviathan waking on its own.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeRandomInterval =
        CVarDef.Create("whale.wake_random_interval", 600f, CVar.SERVERONLY);

    /// <summary>
    ///     Chance of each such roll, 0 to 1. At 0.01 it wakes on its own in about 6 % of two-hour rounds and
    ///     11 % of three-hour ones.
    /// </summary>
    public static readonly CVarDef<float> WhaleWakeRandomChance =
        CVarDef.Create("whale.wake_random_chance", 0.01f, CVar.SERVERONLY);

    /// <summary>
    ///     How much the call grows every second while the leviathan is awake, noise or no noise. With it a woken
    ///     leviathan always comes in the end; silence only delays it.
    /// </summary>
    public static readonly CVarDef<float> WhaleCallGrowth =
        CVarDef.Create("whale.call_growth", 0.2f, CVar.SERVERONLY);

    /// <summary>
    ///     From this call on the leviathan raids things out in space: moving shuttles, wrecks with crew, loners.
    /// </summary>
    public static readonly CVarDef<float> WhaleCallRaidAt =
        CVarDef.Create("whale.call_raid_at", 150f, CVar.SERVERONLY);

    /// <summary>
    ///     At this call the station is warned by its long-range sensors.
    /// </summary>
    public static readonly CVarDef<float> WhaleCallWarningAt =
        CVarDef.Create("whale.call_warning_at", 200f, CVar.SERVERONLY);

    /// <summary>
    ///     At this call the leviathan comes to the station.
    /// </summary>
    public static readonly CVarDef<float> WhaleCallVisitAt =
        CVarDef.Create("whale.call_visit_at", 400f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds between two raids on things out in space.
    /// </summary>
    public static readonly CVarDef<float> WhaleRaidInterval =
        CVarDef.Create("whale.raid_interval", 360f, CVar.SERVERONLY);

    /// <summary>
    ///     Radius of the circle around the station the leviathan flies right after waking, tiles.
    /// </summary>
    public static readonly CVarDef<float> WhaleRingFar =
        CVarDef.Create("whale.ring_far", 450f, CVar.SERVERONLY);

    /// <summary>
    ///     Radius of that circle just before the visit, tiles. The circle shrinks from far to near as the call grows.
    /// </summary>
    public static readonly CVarDef<float> WhaleRingNear =
        CVarDef.Create("whale.ring_near", 150f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds between the announcement of a visit and the visit itself.
    /// </summary>
    public static readonly CVarDef<float> WhaleVisitOmen =
        CVarDef.Create("whale.visit_omen", 90f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds the leviathan stays at the station if nothing there catches its attention.
    /// </summary>
    public static readonly CVarDef<float> WhaleVisitPatience =
        CVarDef.Create("whale.visit_patience", 360f, CVar.SERVERONLY);

    /// <summary>
    ///     Seconds of patience every new thing that catches its attention adds.
    /// </summary>
    public static readonly CVarDef<float> WhaleVisitPatienceBonus =
        CVarDef.Create("whale.visit_patience_bonus", 30f, CVar.SERVERONLY);

    /// <summary>
    ///     The longest a visit may last, seconds.
    /// </summary>
    public static readonly CVarDef<float> WhaleVisitMax =
        CVarDef.Create("whale.visit_max", 720f, CVar.SERVERONLY);

    /// <summary>
    ///     The leviathan leaves sated after one humanoid per this many living players, at least one and at most four.
    /// </summary>
    public static readonly CVarDef<int> WhaleVisitPlayersPerMeal =
        CVarDef.Create("whale.visit_players_per_meal", 8, CVar.SERVERONLY);

    /// <summary>
    ///     Damage taken during one visit that makes the leviathan throw up what it has swallowed and leave.
    /// </summary>
    public static readonly CVarDef<float> WhaleVisitPain =
        CVarDef.Create("whale.visit_pain", 1500f, CVar.SERVERONLY);

    /// <summary>
    ///     How many times the leviathan visits the station per awakening before it goes back to sleep.
    /// </summary>
    public static readonly CVarDef<int> WhaleVisitsPerAwakening =
        CVarDef.Create("whale.visits_per_awakening", 1, CVar.SERVERONLY);
}
