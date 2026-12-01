using System.Numerics;

namespace Content.Server._Tinystation.Leviathan;

/// <summary>
/// The path the leviathan head has travelled, newest point first. Body segments are placed on this path at
/// fixed distances behind the head, so the body repeats every turn of the head instead of cutting corners.
/// </summary>
public sealed class LeviathanTrail
{
    private Vector2[] _points = new Vector2[256];
    private int _start;
    private int _count;

    /// <summary>
    /// Number of recorded points, not counting the live head position.
    /// </summary>
    public int Count => _count;

    /// <summary>
    /// Replaces the trail with a straight line that starts at <paramref name="head"/> and runs along
    /// <paramref name="backward"/>.
    /// </summary>
    public void Reset(Vector2 head, Vector2 backward, float length, float step)
    {
        _start = 0;
        _count = 0;

        if (backward.LengthSquared() < 1e-6f)
            backward = new Vector2(0f, 1f);
        else
            backward = Vector2.Normalize(backward);

        step = MathF.Max(step, 0.05f);
        var steps = (int) MathF.Ceiling(length / step);

        // Recorded points are stored newest first, so the far end goes in first.
        for (var i = steps; i >= 0; i--)
            PushFront(head + backward * (i * step));
    }

    /// <summary>
    /// Records the head position once it has moved at least <paramref name="minStep"/> from the last record.
    /// </summary>
    public void Push(Vector2 head, float minStep)
    {
        if (_count > 0 && (head - this[0]).LengthSquared() < minStep * minStep)
            return;

        PushFront(head);
    }

    /// <summary>
    /// Drops the oldest points that lie further than <paramref name="maxLength"/> behind the newest record.
    /// </summary>
    public void Trim(float maxLength)
    {
        if (_count < 3)
            return;

        var length = 0f;
        for (var i = 1; i < _count; i++)
        {
            length += (this[i] - this[i - 1]).Length();
            if (length <= maxLength)
                continue;

            _count = i + 1;
            return;
        }
    }

    /// <summary>
    /// Finds the points that lie on the trail at the given distances behind the live head position.
    /// </summary>
    /// <param name="head">Current head position, the start of the path.</param>
    /// <param name="distances">Distances along the path, sorted ascending.</param>
    /// <param name="positions">Receives the point for each distance.</param>
    /// <param name="forward">Receives the unit direction of travel at each point.</param>
    public void Sample(Vector2 head, ReadOnlySpan<float> distances, Span<Vector2> positions, Span<Vector2> forward)
    {
        var segmentStart = head;
        var next = 0;
        var walked = 0f;
        var lastDirection = new Vector2(0f, -1f);
        var haveDirection = false;

        for (var i = 0; i < distances.Length; i++)
        {
            var target = distances[i];

            while (true)
            {
                if (next >= _count)
                {
                    // Past the recorded path: continue straight along the last known direction.
                    positions[i] = segmentStart - lastDirection * (target - walked);
                    forward[i] = lastDirection;
                    break;
                }

                var segmentEnd = this[next];
                var delta = segmentEnd - segmentStart;
                var length = delta.Length();

                if (length < 1e-5f)
                {
                    next++;
                    continue;
                }

                // Travel goes from the older point towards the newer one.
                lastDirection = -delta / length;
                haveDirection = true;

                if (walked + length >= target)
                {
                    var t = (target - walked) / length;
                    positions[i] = segmentStart + delta * t;
                    forward[i] = lastDirection;
                    break;
                }

                walked += length;
                segmentStart = segmentEnd;
                next++;
            }

            if (!haveDirection)
                forward[i] = lastDirection;
        }
    }

    private Vector2 this[int index] => _points[(_start + index) % _points.Length];

    private void PushFront(Vector2 point)
    {
        if (_count == _points.Length)
            Grow();

        _start = (_start - 1 + _points.Length) % _points.Length;
        _points[_start] = point;
        _count++;
    }

    private void Grow()
    {
        var grown = new Vector2[_points.Length * 2];
        for (var i = 0; i < _count; i++)
            grown[i] = this[i];

        _points = grown;
        _start = 0;
    }
}
