using System;
using System.Collections.Generic;

namespace DeskMe;

/// <summary>The release classification contains no rendering or dialogue.</summary>
public sealed record DragRelease(string Kind, double SpeedDipPerSecond, long HeldMs);

/// <summary>
/// Recognizes intentional shaking during an already-started drag. Coordinates
/// are desktop DIPs and timestamps use a monotonic millisecond clock. Each axis
/// needs substantial alternating travel; diagonal movement never counts twice.
/// </summary>
public sealed class DragGestureBrain
{
    public const double MinimumSwingDip = 28;
    public const int MaximumSwingMs = 450;
    public const int ShakeWindowMs = 1800;
    public const int WarningReversals = 2;
    public const int DizzyReversals = 4;
    public const int DanglingAfterMs = 1800;
    public const int LongHoldMs = 3000;
    public const double BriskReleaseSpeed = 550;

    private readonly Axis horizontal = new();
    private readonly Axis vertical = new();
    private readonly List<Sample> speedSamples = new();
    private long started, clock, lastMoveAt, lastMotionAt;
    private double lastX, lastY, measuredSpeed, recentDistance;
    private bool warned, dangled;
    private readonly record struct Sample(double X, double Y, long At);

    public bool Active { get; private set; }
    public bool IsDizzy { get; private set; }
    public int ReversalCount => Math.Max(horizontal.Count, vertical.Count);
    public double LastSpeedDipPerSecond => Active
        ? measuredSpeed * Math.Clamp(1 - (clock - lastMoveAt) / 160d, 0, 1)
        : 0;

    public void Begin(double x, double y, long now)
    {
        Reset();
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        Active = true;
        started = clock = lastMoveAt = lastMotionAt = Math.Max(0, now);
        lastX = x; lastY = y;
        horizontal.Reset(x, clock); vertical.Reset(y, clock);
        speedSamples.Add(new(x, y, clock));
    }

    public string? Move(double x, double y, long now)
    {
        if (!Active || !double.IsFinite(x) || !double.IsFinite(y)) return null;
        now = Math.Max(0, now);
        if (now < clock) { Begin(x, y, now); return null; }
        Advance(now);
        // Duplicate timestamps must not manufacture reversals or infinite speed.
        if (now <= lastMoveAt) return null;
        double distance = Math.Sqrt(Math.Pow(x - lastX, 2) + Math.Pow(y - lastY, 2));
        if (distance >= .5) lastMotionAt = now;
        horizontal.Move(x, now); vertical.Move(y, now);
        lastX = x; lastY = y; lastMoveAt = now;
        speedSamples.Add(new(x, y, now));
        while (speedSamples.Count > 2 && now - speedSamples[0].At > 120) speedSamples.RemoveAt(0);
        while (speedSamples.Count > 128) speedSamples.RemoveAt(0);
        Sample from = speedSamples[0];
        recentDistance = Math.Sqrt(Math.Pow(x - from.X, 2) + Math.Pow(y - from.Y, 2));
        measuredSpeed = recentDistance * 1000 / Math.Max(16, now - from.At);
        if (IsDizzy) return null;
        if (ReversalCount >= DizzyReversals) { IsDizzy = true; return "dizzy"; }
        if (!warned && ReversalCount >= WarningReversals) { warned = true; return "shake_warning"; }
        return null;
    }

    public string? Tick(long now)
    {
        if (!Active) return null;
        if (Math.Max(0, now) < clock) { Begin(lastX, lastY, now); return null; }
        Advance(Math.Max(0, now));
        if (!IsDizzy && !warned && !dangled && clock - started >= DanglingAfterMs && LastSpeedDipPerSecond < 120)
        { dangled = true; return "dangling"; }
        return null;
    }

    public DragRelease Release(long now)
    {
        if (!Active) return new("gentle", 0, 0);
        if (Math.Max(0, now) < clock) Begin(lastX, lastY, now);
        Advance(Math.Max(0, now));
        double speed = LastSpeedDipPerSecond;
        long held = clock - started;
        string kind = IsDizzy ? "dizzy"
            : speed >= BriskReleaseSpeed && recentDistance >= MinimumSwingDip ? "brisk"
            : held >= LongHoldMs ? "long_hold" : "gentle";
        var result = new DragRelease(kind, speed, held);
        Reset();
        return result;
    }

    public void Reset()
    {
        Active = IsDizzy = warned = dangled = false;
        started = clock = lastMoveAt = lastMotionAt = 0;
        lastX = lastY = measuredSpeed = recentDistance = 0;
        horizontal.Reset(0, 0); vertical.Reset(0, 0); speedSamples.Clear();
    }

    private void Advance(long now)
    {
        clock = now;
        horizontal.Expire(now); vertical.Expire(now);
        if (now - lastMotionAt > MaximumSwingMs)
        {
            // A stationary pause ends the shake streak, not an existing dizzy state.
            horizontal.Reset(lastX, now); vertical.Reset(lastY, now);
            measuredSpeed = recentDistance = 0;
            speedSamples.Clear(); speedSamples.Add(new(lastX, lastY, lastMoveAt));
        }
    }

    private sealed class Axis
    {
        private double origin, extreme;
        private int direction;
        private long legStarted;
        private readonly Queue<long> reversals = new();
        public int Count => reversals.Count;
        public void Reset(double value, long now)
        { origin = extreme = value; direction = 0; legStarted = now; reversals.Clear(); }
        public void Expire(long now)
        {
            while (reversals.Count > 0 && now - reversals.Peek() > ShakeWindowMs) reversals.Dequeue();
            if (now - legStarted > MaximumSwingMs) reversals.Clear();
        }
        public void Move(double value, long now)
        {
            Expire(now);
            if (direction == 0)
            {
                if (Math.Abs(value - origin) < MinimumSwingDip) return;
                direction = value > origin ? 1 : -1;
                extreme = value;
                return;
            }
            if ((value - extreme) * direction >= 0) { extreme = value; return; }
            if ((extreme - value) * direction < MinimumSwingDip) return;
            if (now - legStarted <= MaximumSwingMs) reversals.Enqueue(now);
            else reversals.Clear();
            direction = -direction; extreme = value; legStarted = now;
        }
    }
}
