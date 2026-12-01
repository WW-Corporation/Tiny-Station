using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Tinystation.Leviathan.Commands;

// Commands that act on a leviathan directly, whatever the director thinks of it.

/// <summary>
/// Spawns a leviathan that the director knows nothing about: it roams where it is put and reacts to what it notices.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleSpawnCommand : WhaleCommandBase
{
    private static readonly EntProtoId LeviathanPrototype = "MobSpaceLeviathan";

    public override string Command => "whalespawn";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!TryGetPoint(shell, args, 0, out var point))
            return;

        EntityManager.Spawn(LeviathanPrototype, point);
        shell.WriteLine(Loc.GetString("cmd-whalespawn-done", ("position", Format(point.Position))));
    }
}

/// <summary>
/// Orders the full strike at a place: run-up, warning, dash.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleStrikeCommand : WhaleCommandBase
{
    [Dependency] private LeviathanBrainSystem _brain = default!;

    public override string Command => "whalestrike";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!TryGetPoint(shell, args, 0, out var point) || !TryGetLeviathan(shell, out var leviathan))
            return;

        _brain.SetEnabled(leviathan, true);
        _brain.OrderStrike(leviathan, point.Position);
        shell.WriteLine(Loc.GetString("cmd-whalestrike-done", ("position", Format(point.Position))));
    }
}

/// <summary>
/// Makes a noise the leviathan hears from anywhere, to see how it reacts.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleNoiseCommand : WhaleCommandBase
{
    [Dependency] private LeviathanSensesSystem _senses = default!;

    /// <summary>
    /// Interest of the noise when none is given: enough to be struck.
    /// </summary>
    private const float DefaultInterest = 100f;

    public override string Command => "whalenoise";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        // "whalenoise", "whalenoise <interest>", "whalenoise <x> <y>" or "whalenoise <x> <y> <interest>".
        var interest = DefaultInterest;
        var hasInterest = args.Length is 1 or 3;
        if (hasInterest && !TryParseNumber(shell, args[^1], out interest))
            return;

        if (!TryGetPoint(shell, hasInterest ? args[..^1] : args, 0, out var point))
            return;

        _senses.ReportNoise(point, float.MaxValue, interest);
        shell.WriteLine(Loc.GetString("cmd-whalenoise-done",
            ("position", Format(point.Position)),
            ("interest", Format(interest))));
    }
}

/// <summary>
/// Kills every leviathan through damage, so that the trophies drop.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleKillCommand : WhaleCommandBase
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private IPrototypeManager _prototype = default!;

    private static readonly ProtoId<DamageTypePrototype> DamageType = "Blunt";

    /// <summary>
    /// Far more than any leviathan has health.
    /// </summary>
    private const float LethalDamage = 1000000f;

    public override string Command => "whalekill";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var damage = new DamageSpecifier(_prototype.Index(DamageType), LethalDamage);
        var count = 0;

        var query = EntityManager.EntityQueryEnumerator<LeviathanComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            _damageable.TryChangeDamage(uid, damage, ignoreResistances: true);
            count++;
        }

        shell.WriteLine(Loc.GetString("cmd-whalekill-done", ("count", count)));
    }
}

/// <summary>
/// Takes the caller to the leviathan.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleGotoCommand : WhaleCommandBase
{
    public override string Command => "whalegoto";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } player)
        {
            shell.WriteError(Loc.GetString("cmd-whale-no-player"));
            return;
        }

        if (!TryGetLeviathan(shell, out var leviathan))
            return;

        Transform.SetMapCoordinates(player, Transform.GetMapCoordinates(leviathan));
        shell.WriteLine(Loc.GetString("cmd-whalegoto-done"));
    }
}

/// <summary>
/// Brings the leviathan, the whole body of it, to the caller.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleBringCommand : WhaleCommandBase
{
    [Dependency] private LeviathanBodySystem _body = default!;

    public override string Command => "whalebring";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (!TryGetPoint(shell, [], 0, out var point) || !TryGetLeviathan(shell, out var leviathan))
            return;

        if (Transform.GetMapId(leviathan) != point.MapId)
            Transform.SetMapCoordinates(leviathan, point);
        else
            Transform.SetWorldPosition(leviathan, point.Position);

        // The body is laid out anew behind the head instead of being dragged across the map.
        _body.ResetTrail(leviathan);
        shell.WriteLine(Loc.GetString("cmd-whalebring-done", ("position", Format(point.Position))));
    }
}
