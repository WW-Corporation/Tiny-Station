using System.Globalization;
using System.Numerics;
using Content.Server._Tinystation.Leviathan.Components;
using Content.Server._Tinystation.Leviathan.Systems;
using Robust.Shared.Console;
using Robust.Shared.Map;

namespace Content.Server._Tinystation.Leviathan.Commands;

/// <summary>
/// What the leviathan debug commands share: finding the leviathan, reading a point and reading numbers.
/// </summary>
public abstract partial class WhaleCommandBase : LocalizedEntityCommands
{
    [Dependency] protected SharedTransformSystem Transform = default!;
    [Dependency] protected LeviathanDirectorSystem Director = default!;

    /// <summary>
    /// Reads "x y" from the arguments starting at <paramref name="index"/>, or falls back to where the caller
    /// stands. Writes the reason to the shell when neither is available.
    /// </summary>
    protected bool TryGetPoint(IConsoleShell shell, string[] args, int index, out MapCoordinates point)
    {
        point = MapCoordinates.Nullspace;
        var own = GetCallerPosition(shell);

        if (args.Length < index + 2)
        {
            if (own.MapId == MapId.Nullspace)
            {
                shell.WriteError(Loc.GetString("cmd-whale-no-player"));
                return false;
            }

            point = own;
            return true;
        }

        if (!TryParseNumber(shell, args[index], out var x) || !TryParseNumber(shell, args[index + 1], out var y))
            return false;

        // The server console stands nowhere: its points are on the map of the station.
        var map = own.MapId;
        if (map == MapId.Nullspace && !Director.TryGetStationMap(out map))
        {
            shell.WriteError(Loc.GetString("cmd-whale-no-player"));
            return false;
        }

        point = new MapCoordinates(new Vector2(x, y), map);
        return true;
    }

    /// <summary>
    /// Finds the leviathan a command is about: the one nearest to the caller on the caller's map. For a caller
    /// with none on their map, or who stands nowhere, it is the one the director has woken, or else any.
    /// </summary>
    /// <param name="required">False if the command still makes sense without a leviathan: no error is written then.</param>
    protected bool TryGetLeviathan(IConsoleShell shell, out EntityUid leviathan, bool required = true)
    {
        leviathan = default;
        var own = GetCallerPosition(shell);
        var best = float.MaxValue;
        var found = false;

        var query = EntityManager.EntityQueryEnumerator<LeviathanComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            float score;
            if (own.MapId != MapId.Nullspace && xform.MapID == own.MapId)
                score = (Transform.GetWorldPosition(xform) - own.Position).LengthSquared();
            else
                score = uid == Director.Leviathan ? float.MaxValue / 4f : float.MaxValue / 2f;

            if (found && score >= best)
                continue;

            best = score;
            leviathan = uid;
            found = true;
        }

        if (!found && required)
            shell.WriteError(Loc.GetString("cmd-whale-none"));

        return found;
    }

    /// <summary>
    /// Where the caller stands, or nullspace for the server console and for a player without a body.
    /// </summary>
    private MapCoordinates GetCallerPosition(IConsoleShell shell)
    {
        return shell.Player?.AttachedEntity is { } player
            ? Transform.GetMapCoordinates(player)
            : MapCoordinates.Nullspace;
    }

    /// <summary>
    /// Accepts both "1.5" and "1,5", whatever culture the server runs in.
    /// </summary>
    protected bool TryParseNumber(IConsoleShell shell, string text, out float value)
    {
        if (float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value))
        {
            return true;
        }

        shell.WriteError(Loc.GetString("cmd-whale-bad-number", ("value", text)));
        return false;
    }

    protected static string Format(Vector2 position)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{position.X:0.#}; {position.Y:0.#}");
    }

    protected static string Format(float number)
    {
        return number.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
