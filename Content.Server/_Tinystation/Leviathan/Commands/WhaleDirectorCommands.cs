using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Damage.Systems;
using Robust.Shared.Console;

namespace Content.Server._Tinystation.Leviathan.Commands;

// Commands that act on the leviathan's place in the round: asleep, awake, visiting, gone.

/// <summary>
/// Prints where the leviathan stands in the round and what it is doing right now.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleStatusCommand : WhaleCommandBase
{
    [Dependency] private LeviathanSensesSystem _senses = default!;
    [Dependency] private LeviathanAttacksSystem _attacks = default!;
    [Dependency] private DamageableSystem _damageable = default!;

    public override string Command => "whalestatus";

#pragma warning disable CS0618 // A health readout needs the damage as a number.
    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var visit = Director.GetVisitStatus();
        shell.WriteLine(Loc.GetString("cmd-whalestatus-stage",
            ("stage", Director.Stage.ToString()),
            ("call", Format(Director.Call)),
            ("ring", Format(visit.RingRadius)),
            ("killed", visit.Killed)));

        if (Director.Stage == LeviathanStage.Visit)
        {
            shell.WriteLine(Loc.GetString("cmd-whalestatus-visit",
                ("patience", Format(visit.Patience)),
                ("meals", Format(visit.Meals)),
                ("mealsNeeded", visit.MealsNeeded),
                ("pain", Format(visit.Pain)),
                ("painLimit", Format(visit.PainLimit))));
        }

        if (!TryGetLeviathan(shell, out var leviathan, false))
            return;

        var locomotion = EntityManager.GetComponent<LeviathanLocomotionComponent>(leviathan);
        var speed = locomotion.Speed;
        var lunging = locomotion.Lunging;
        shell.WriteLine(Loc.GetString("cmd-whalestatus-body",
            ("entity", EntityManager.ToPrettyString(leviathan).ToString()),
            ("position", Format(Transform.GetWorldPosition(leviathan))),
            ("speed", Format(speed)),
            ("lunging", lunging),
            ("damage", Format(_damageable.GetTotalDamage(leviathan).Float())),
            ("stomach", _attacks.GetStomachCount(leviathan))));

        if (EntityManager.TryGetComponent<LeviathanBrainComponent>(leviathan, out var brain))
        {
            var behavior = brain.Behavior;
            var phase = brain.Phase;
            shell.WriteLine(Loc.GetString("cmd-whalestatus-behavior",
                ("auto", brain.Enabled),
                ("behavior", behavior.ToString()),
                ("phase", phase.ToString())));
        }

        if (_senses.TryGetAttention(leviathan, out var attention))
        {
            shell.WriteLine(Loc.GetString("cmd-whalestatus-attention",
                ("target", attention.Entity is { } entity
                    ? EntityManager.ToPrettyString(entity).ToString()
                    : Loc.GetString("cmd-whalestatus-place")),
                ("position", Format(attention.Position)),
                ("interest", Format(attention.Interest)),
                ("visible", attention.Visible)));
        }
        else
        {
            shell.WriteLine(Loc.GetString("cmd-whalestatus-calm"));
        }

        if (_senses.TryGetRetaliation(leviathan, out var offender, out _))
            shell.WriteLine(Loc.GetString("cmd-whalestatus-retaliation", ("target", EntityManager.ToPrettyString(offender).ToString())));
    }
#pragma warning restore CS0618
}

/// <summary>
/// Wakes the leviathan as a provocation would.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleWakeCommand : WhaleCommandBase
{
    public override string Command => "whalewake";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (Director.TryAwaken("admin command", force: true))
            shell.WriteLine(Loc.GetString("cmd-whalewake-done"));
        else
            shell.WriteError(Loc.GetString("cmd-whalewake-failed"));
    }
}

/// <summary>
/// Sets the call: how strongly an awake leviathan is drawn to the station.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleCallCommand : WhaleCommandBase
{
    public override string Command => "whalecall";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteLine(Help);
            return;
        }

        if (!TryParseNumber(shell, args[0], out var call))
            return;

        Director.SetCall(call);
        shell.WriteLine(Loc.GetString("cmd-whalecall-done", ("call", Format(Director.Call))));
    }
}

/// <summary>
/// Sends the leviathan to the station, waking it first if need be.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleVisitCommand : WhaleCommandBase
{
    public override string Command => "whalevisit";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var skipOmen = args.Length > 0 && args[0] == "now";

        if (Director.Stage == LeviathanStage.Asleep)
            Director.TryAwaken("admin command", force: true);

        if (Director.TryStartVisit(skipOmen))
            shell.WriteLine(Loc.GetString(skipOmen ? "cmd-whalevisit-now" : "cmd-whalevisit-done"));
        else
            shell.WriteError(Loc.GetString("cmd-whalevisit-failed", ("stage", Director.Stage.ToString())));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(["now"], Loc.GetString("cmd-whalevisit-hint"))
            : CompletionResult.Empty;
    }
}

/// <summary>
/// Makes the leviathan end its visit and fly away.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleLeaveCommand : WhaleCommandBase
{
    [Dependency] private LeviathanBrainSystem _brain = default!;

    public override string Command => "whaleleave";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (Director.TryOrderLeave())
        {
            shell.WriteLine(Loc.GetString("cmd-whaleleave-done"));
            return;
        }

        // A leviathan spawned by hand has no visit to end: it is simply sent off the way it is facing.
        if (!TryGetLeviathan(shell, out var leviathan, false) || leviathan == Director.Leviathan)
        {
            shell.WriteError(Loc.GetString("cmd-whaleleave-failed"));
            return;
        }

        _brain.SetEnabled(leviathan, true);
        _brain.OrderLeave(leviathan, Transform.GetWorldRotation(leviathan).ToWorldVec());
        shell.WriteLine(Loc.GetString("cmd-whaleleave-done"));
    }
}

/// <summary>
/// Removes every leviathan and puts the director back to the start of a round.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleResetCommand : WhaleCommandBase
{
    public override string Command => "whalereset";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        Director.Reset();

        var count = 0;
        var query = EntityManager.EntityQueryEnumerator<LeviathanComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            EntityManager.QueueDeleteEntity(uid);
            count++;
        }

        shell.WriteLine(Loc.GetString("cmd-whalereset-done", ("count", count)));
    }
}
