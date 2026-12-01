using System;
using System.Numerics;
using Content.Server._Tinystation.Leviathan;
using NUnit.Framework;

namespace Content.Tests.Server._Tinystation.Leviathan;

[TestFixture, TestOf(typeof(LeviathanTrail))]
public sealed class LeviathanTrailTest
{
    [Test]
    public void ResetLaysAStraightLineBehindTheHead()
    {
        var trail = new LeviathanTrail();
        var head = new Vector2(5f, 5f);
        trail.Reset(head, new Vector2(-1f, 0f), 10f, 0.1f);

        Span<float> distances = [0.5f, 3f, 9.5f];
        Span<Vector2> positions = stackalloc Vector2[3];
        Span<Vector2> forward = stackalloc Vector2[3];
        trail.Sample(head, distances, positions, forward);

        for (var i = 0; i < 3; i++)
        {
            Assert.That(positions[i].X, Is.EqualTo(5f - distances[i]).Within(1e-3f));
            Assert.That(positions[i].Y, Is.EqualTo(5f).Within(1e-3f));
            Assert.That(forward[i].X, Is.EqualTo(1f).Within(1e-3f), "travel points from the tail to the head");
        }
    }

    [Test]
    public void SegmentsFollowACorner()
    {
        // The head flies 10 tiles east, then 6 tiles north: an L-shaped path.
        var trail = new LeviathanTrail();
        var head = Vector2.Zero;
        trail.Reset(head, new Vector2(-1f, 0f), 2f, 0.1f);

        for (var i = 1; i <= 100; i++)
        {
            head = new Vector2(i * 0.1f, 0f);
            trail.Push(head, 0.1f);
        }

        for (var i = 1; i <= 60; i++)
        {
            head = new Vector2(10f, i * 0.1f);
            trail.Push(head, 0.1f);
        }

        // Arrays, not spans: the results are read inside a lambda below.
        float[] distances = [2f, 6f, 9f];
        var positions = new Vector2[3];
        var forward = new Vector2[3];
        trail.Sample(head, distances, positions, forward);

        Assert.Multiple(() =>
        {
            // 2 tiles back: still on the northward leg.
            Assert.That(Vector2.Distance(positions[0], new Vector2(10f, 4f)), Is.LessThan(0.02f));
            Assert.That(forward[0].Y, Is.EqualTo(1f).Within(1e-3f));

            // 6 tiles back is the corner itself, 9 tiles back is on the eastward leg: the body does not cut it.
            // A sharp corner is rounded by at most one recording step.
            Assert.That(Vector2.Distance(positions[1], new Vector2(10f, 0f)), Is.LessThan(0.15f));
            Assert.That(Vector2.Distance(positions[2], new Vector2(7f, 0f)), Is.LessThan(0.15f));
            Assert.That(forward[2].X, Is.EqualTo(1f).Within(1e-3f));
        });
    }

    [Test]
    public void SamplingPastTheEndContinuesStraight()
    {
        var trail = new LeviathanTrail();
        var head = Vector2.Zero;
        trail.Reset(head, new Vector2(0f, -1f), 1f, 0.1f);

        Span<float> distances = [4f];
        Span<Vector2> positions = stackalloc Vector2[1];
        Span<Vector2> forward = stackalloc Vector2[1];
        trail.Sample(head, distances, positions, forward);

        Assert.That(Vector2.Distance(positions[0], new Vector2(0f, -4f)), Is.LessThan(0.02f));
    }

    [Test]
    public void TrimKeepsEnoughPathAndBoundsMemory()
    {
        var trail = new LeviathanTrail();
        var head = Vector2.Zero;
        trail.Reset(head, new Vector2(-1f, 0f), 5f, 0.1f);

        for (var i = 1; i <= 5000; i++)
        {
            head = new Vector2(i * 0.1f, 0f);
            trail.Push(head, 0.1f);
            trail.Trim(8f);
        }

        // 8 tiles of path with a point every 0.1 to 0.2 tiles, plus the one point that crosses the limit.
        Assert.That(trail.Count, Is.InRange(40, 84));

        Span<float> distances = [7.9f];
        Span<Vector2> positions = stackalloc Vector2[1];
        Span<Vector2> forward = stackalloc Vector2[1];
        trail.Sample(head, distances, positions, forward);
        Assert.That(Vector2.Distance(positions[0], head - new Vector2(7.9f, 0f)), Is.LessThan(0.02f));
    }

    [Test]
    public void PushIgnoresTinySteps()
    {
        var trail = new LeviathanTrail();
        trail.Reset(Vector2.Zero, new Vector2(-1f, 0f), 1f, 0.1f);
        var before = trail.Count;

        trail.Push(new Vector2(0.01f, 0f), 0.1f);
        Assert.That(trail.Count, Is.EqualTo(before));

        trail.Push(new Vector2(0.2f, 0f), 0.1f);
        Assert.That(trail.Count, Is.EqualTo(before + 1));
    }
}
