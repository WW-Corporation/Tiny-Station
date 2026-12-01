using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Tinystation.Leviathan.Commands;

/// <summary>
/// Flies a leviathan by hand, to judge how it moves. Steering turns its behaviour scripts off until "auto".
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed partial class WhaleSteerCommand : WhaleCommandBase
{
    [Dependency] private LeviathanLocomotionSystem _locomotion = default!;
    [Dependency] private LeviathanBrainSystem _brain = default!;

    private const float GoSpeed = 6f;
    private const float OrbitSpeed = 5f;
    private const float DefaultOrbitRadius = 20f;
    private const float LungeSpeed = 26f;

    /// <summary>
    /// How far behind the target point a lunge keeps going, tiles.
    /// </summary>
    private const float LungeOvershoot = 15f;

    private static readonly string[] Subcommands = ["go", "orbit", "lunge", "speed", "freeze", "auto"];

    public override string Command => "whalesteer";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0)
        {
            shell.WriteLine(Help);
            return;
        }

        if (!TryGetLeviathan(shell, out var leviathan))
            return;

        switch (args[0])
        {
            case "go":
                if (!TryGetPoint(shell, args, 1, out var destination))
                    return;

                TakeControl(shell, leviathan);
                _locomotion.SetSeek(leviathan, destination.Position, GoSpeed);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-go", ("position", Format(destination.Position))));
                break;

            case "orbit":
                var radius = DefaultOrbitRadius;
                if (args.Length > 1 && !TryParseNumber(shell, args[1], out radius))
                    return;

                if (!TryGetPoint(shell, args, 2, out var center))
                    return;

                TakeControl(shell, leviathan);
                _locomotion.SetOrbit(leviathan, center.Position, radius, false, OrbitSpeed);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-orbit",
                    ("position", Format(center.Position)),
                    ("radius", Format(radius))));
                break;

            case "lunge":
                if (!TryGetPoint(shell, args, 1, out var target))
                    return;

                TakeControl(shell, leviathan);
                _locomotion.SetAimedLunge(leviathan, target.Position, GoSpeed, LungeSpeed, LungeOvershoot);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-lunge", ("position", Format(target.Position))));
                break;

            case "speed":
                if (args.Length < 2)
                {
                    shell.WriteLine(Help);
                    return;
                }

                if (!TryParseNumber(shell, args[1], out var speed))
                    return;

                TakeControl(shell, leviathan);
                _locomotion.SetDesiredSpeed(leviathan, speed);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-speed", ("speed", Format(speed))));
                break;

            case "freeze":
                var frozen = !EntityManager.GetComponent<LeviathanLocomotionComponent>(leviathan).Frozen;
                _locomotion.SetFrozen(leviathan, frozen);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-frozen", ("state", frozen)));
                break;

            case "auto":
                _brain.SetEnabled(leviathan, true);
                shell.WriteLine(Loc.GetString("cmd-whalesteer-auto"));
                break;

            default:
                shell.WriteLine(Help);
                break;
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromOptions(Subcommands)
            : CompletionResult.Empty;
    }

    /// <summary>
    /// Steering by hand turns the behaviour scripts off, or they would take the head back at once.
    /// </summary>
    private void TakeControl(IConsoleShell shell, EntityUid leviathan)
    {
        if (!EntityManager.TryGetComponent<LeviathanBrainComponent>(leviathan, out var brain) || !brain.Enabled)
            return;

        _brain.SetEnabled(leviathan, false);
        shell.WriteLine(Loc.GetString("cmd-whalesteer-manual"));
    }
}
