using System.Numerics;

namespace Content.Server._Tinystation.Leviathan;

/// <summary>
/// Pure steering math of the leviathan head. Headings are plain radians where 0 points along +X and positive
/// angles turn counter-clockwise, so a heading maps to a direction as (cos, sin).
/// </summary>
public static class LeviathanSteering
{
    /// <summary>
    /// Signed shortest rotation from <paramref name="from"/> to <paramref name="to"/>, in [-π, π].
    /// </summary>
    public static float ShortestAngle(float from, float to)
    {
        var delta = (to - from) % MathF.Tau;
        if (delta > MathF.PI)
            delta -= MathF.Tau;
        else if (delta < -MathF.PI)
            delta += MathF.Tau;

        return delta;
    }

    /// <summary>
    /// Wraps a heading into (-π, π].
    /// </summary>
    public static float WrapHeading(float heading)
    {
        return ShortestAngle(0f, heading);
    }

    public static Vector2 Direction(float heading)
    {
        return new Vector2(MathF.Cos(heading), MathF.Sin(heading));
    }

    public static float Heading(Vector2 direction)
    {
        return MathF.Atan2(direction.Y, direction.X);
    }

    /// <summary>
    /// Turn rate (rad/s) available at a given speed: the faster the body moves, the wider it turns.
    /// Linear between the slow and the fast point, clamped outside of them.
    /// </summary>
    public static float TurnRate(float speed, float slowSpeed, float slowRate, float fastSpeed, float fastRate)
    {
        if (fastSpeed <= slowSpeed || speed <= slowSpeed)
            return slowRate;

        if (speed >= fastSpeed)
            return fastRate;

        var t = (speed - slowSpeed) / (fastSpeed - slowSpeed);
        return slowRate + (fastRate - slowRate) * t;
    }

    /// <summary>
    /// Turning radius at a given speed.
    /// </summary>
    public static float TurnRadius(float speed, float slowSpeed, float slowRate, float fastSpeed, float fastRate)
    {
        var rate = TurnRate(speed, slowSpeed, slowRate, fastSpeed, fastRate);
        return rate <= 0f ? float.MaxValue : speed / rate;
    }

    /// <summary>
    /// The highest speed in [<paramref name="minSpeed"/>, <paramref name="maxSpeed"/>] whose turning radius still
    /// fits into <paramref name="radius"/>. Returns <paramref name="minSpeed"/> when even that is too wide.
    /// </summary>
    public static float MaxSpeedForRadius(
        float radius,
        float minSpeed,
        float maxSpeed,
        float slowSpeed,
        float slowRate,
        float fastSpeed,
        float fastRate)
    {
        if (maxSpeed <= minSpeed)
            return minSpeed;

        if (TurnRadius(maxSpeed, slowSpeed, slowRate, fastSpeed, fastRate) <= radius)
            return maxSpeed;

        if (TurnRadius(minSpeed, slowSpeed, slowRate, fastSpeed, fastRate) >= radius)
            return minSpeed;

        // The turning radius grows with speed, so a plain bisection is enough.
        var low = minSpeed;
        var high = maxSpeed;
        for (var i = 0; i < 12; i++)
        {
            var mid = (low + high) * 0.5f;
            if (TurnRadius(mid, slowSpeed, slowRate, fastSpeed, fastRate) <= radius)
                low = mid;
            else
                high = mid;
        }

        return low;
    }

    /// <summary>
    /// Radius of the circle that starts at the body, is tangent to its current heading and passes through a
    /// point at <paramref name="distance"/> under the bearing error <paramref name="angleError"/>.
    /// A body that turns wider than this cannot hit the point without slowing down.
    /// </summary>
    public static float RadiusToReach(float distance, float angleError)
    {
        var error = MathF.Abs(angleError);
        if (error >= MathF.PI * 0.5f)
            return distance * 0.5f;

        var sin = MathF.Sin(error);
        return sin < 0.02f ? float.MaxValue : distance / (2f * sin);
    }

    /// <summary>
    /// Heading that keeps the body on a circle around <paramref name="center"/>. Far outside it spirals in,
    /// inside it drifts out, on the ring it follows the tangent.
    /// </summary>
    /// <param name="lookAhead">Radial error (tiles) at which the approach angle reaches about half of its maximum.</param>
    /// <param name="maxApproach">Largest angle (rad) between the tangent and the heading.</param>
    public static float OrbitHeading(
        Vector2 position,
        Vector2 center,
        float radius,
        bool clockwise,
        float lookAhead,
        float maxApproach,
        float fallbackHeading)
    {
        var offset = position - center;
        var distance = offset.Length();
        if (distance < 0.01f)
            return fallbackHeading;

        var outward = offset / distance;
        var tangent = clockwise
            ? new Vector2(outward.Y, -outward.X)
            : new Vector2(-outward.Y, outward.X);

        var error = (distance - radius) / MathF.Max(lookAhead, 0.1f);
        var approach = maxApproach * (2f / MathF.PI) * MathF.Atan(error * 1.5f);
        var direction = tangent * MathF.Cos(approach) - outward * MathF.Sin(approach);
        return Heading(direction);
    }
}
