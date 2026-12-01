using System;
using System.Numerics;
using Content.Server._Tinystation.Leviathan;
using NUnit.Framework;

namespace Content.Tests.Server._Tinystation.Leviathan;

[TestFixture, TestOf(typeof(LeviathanSteering))]
public sealed class LeviathanSteeringTest
{
    private const float SlowSpeed = 5f;
    private const float SlowRate = 60f * MathF.PI / 180f;
    private const float FastSpeed = 11f;
    private const float FastRate = 40f * MathF.PI / 180f;

    [TestCase(0f, 0.5f, 0.5f)]
    [TestCase(3f, -3f, 0.2831853f)] // across the ±π seam the short way is forward
    [TestCase(-3f, 3f, -0.2831853f)]
    [TestCase(0f, MathF.PI * 4f + 1f, 1f)]
    public void ShortestAngleTakesTheShortWay(float from, float to, float expected)
    {
        Assert.That(LeviathanSteering.ShortestAngle(from, to), Is.EqualTo(expected).Within(1e-4f));
    }

    [Test]
    public void TurnRateDropsWithSpeed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeviathanSteering.TurnRate(1f, SlowSpeed, SlowRate, FastSpeed, FastRate), Is.EqualTo(SlowRate));
            Assert.That(LeviathanSteering.TurnRate(30f, SlowSpeed, SlowRate, FastSpeed, FastRate), Is.EqualTo(FastRate));
            Assert.That(
                LeviathanSteering.TurnRate(8f, SlowSpeed, SlowRate, FastSpeed, FastRate),
                Is.EqualTo((SlowRate + FastRate) / 2f).Within(1e-4f));
        });
    }

    [Test]
    public void MaxSpeedForRadiusFitsTheRadius([Values(1f, 3f, 6f, 10f, 20f, 100f)] float radius)
    {
        const float min = 1.5f;
        const float max = 26f;

        var speed = LeviathanSteering.MaxSpeedForRadius(radius, min, max, SlowSpeed, SlowRate, FastSpeed, FastRate);
        var turnRadius = LeviathanSteering.TurnRadius(speed, SlowSpeed, SlowRate, FastSpeed, FastRate);

        Assert.That(speed, Is.InRange(min, max));

        // Either the circle fits, or even the slowest speed turns too wide and the minimum is returned.
        if (speed > min)
            Assert.That(turnRadius, Is.LessThanOrEqualTo(radius + 1e-3f));

        // And it is the fastest such speed: a little more would no longer fit.
        if (speed < max)
        {
            var faster = LeviathanSteering.TurnRadius(speed + 0.05f, SlowSpeed, SlowRate, FastSpeed, FastRate);
            Assert.That(faster, Is.GreaterThan(radius - 0.05f));
        }
    }

    [Test]
    public void RadiusToReachMatchesGeometry()
    {
        // A point straight to the side at distance d lies on a circle of radius d / 2.
        Assert.That(LeviathanSteering.RadiusToReach(10f, MathF.PI / 2f), Is.EqualTo(5f).Within(1e-4f));
        // Dead ahead needs no turning at all.
        Assert.That(LeviathanSteering.RadiusToReach(10f, 0f), Is.EqualTo(float.MaxValue));
        // 30° off: d / (2 sin 30°) = d.
        Assert.That(LeviathanSteering.RadiusToReach(10f, MathF.PI / 6f), Is.EqualTo(10f).Within(1e-3f));
    }

    [Test]
    public void OrbitHeadingFollowsTheRing([Values] bool clockwise)
    {
        var center = new Vector2(10f, -4f);
        const float radius = 20f;
        const float maxApproach = 75f * MathF.PI / 180f;

        // On the ring, straight east of the center: the heading is the tangent.
        var onRing = LeviathanSteering.OrbitHeading(center + new Vector2(radius, 0f), center, radius, clockwise, 6f, maxApproach, 0f);
        var tangent = clockwise ? -MathF.PI / 2f : MathF.PI / 2f;
        Assert.That(LeviathanSteering.ShortestAngle(tangent, onRing), Is.EqualTo(0f).Within(1e-4f));

        // Far outside it points mostly at the center, inside it points away from it.
        var outside = LeviathanSteering.Direction(
            LeviathanSteering.OrbitHeading(center + new Vector2(radius * 5f, 0f), center, radius, clockwise, 6f, maxApproach, 0f));
        var inside = LeviathanSteering.Direction(
            LeviathanSteering.OrbitHeading(center + new Vector2(radius * 0.2f, 0f), center, radius, clockwise, 6f, maxApproach, 0f));

        Assert.Multiple(() =>
        {
            Assert.That(outside.X, Is.LessThan(-0.8f));
            Assert.That(inside.X, Is.GreaterThan(0.5f));
        });
    }
}
