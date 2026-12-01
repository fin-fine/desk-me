using DeskMe;

int passed = 0;
void Check(bool valid, string message) { if (!valid) throw new Exception(message); passed++; }
DragGestureBrain Fresh() { var brain = new DragGestureBrain(); brain.Begin(0, 0, 0); return brain; }
List<string> Shake(DragGestureBrain brain, bool vertical = false, bool diagonal = false, long start = 0)
{
    var events = new List<string>();
    for (int i = 0; i < 7; i++)
    {
        double point = i % 2 == 0 ? 64 : -64;
        string? reaction = brain.Move(vertical ? 0 : point, vertical || diagonal ? point : 0, start + (i + 1) * 100);
        if (reaction != null) events.Add(reaction);
    }
    return events;
}

foreach (var (vertical, diagonal) in new[] { (false, false), (true, false), (false, true) })
{
    var brain = Fresh();
    var events = Shake(brain, vertical, diagonal);
    Check(events.SequenceEqual(new[] { "shake_warning", "dizzy" }), $"one warning and one dizzy for direction {vertical}/{diagonal}");
    Check(brain.IsDizzy && brain.ReversalCount >= 4, "intentional repeated swings are dizzy");
    Check(brain.Tick(2000) == null && brain.IsDizzy, "pause never erases dizzy before release");
    Check(brain.Release(2000).Kind == "dizzy", "release preserves dizziness classification");
    Check(!brain.Active && !brain.IsDizzy && brain.ReversalCount == 0, "release clears session state");
}
var straight = Fresh();
for (int i = 1; i <= 60; i++) Check(straight.Move(i * 60, i * 10, i * 20) == null, "fast long straight carry does not shake");
Check(!straight.IsDizzy && straight.Release(1200).Kind == "brisk", "straight fast release is brisk, not dizzy");
var slow = Fresh();
for (int i = 0; i < 8; i++) Check(slow.Move(i % 2 == 0 ? 64 : -64, 0, (i + 1) * 600) == null, "slow oscillations never build shake streak");
Check(slow.Release(5000).Kind == "long_hold", "slow long carry is long hold");
var jitter = Fresh();
for (int i = 1; i <= 200; i++) Check(jitter.Move(i % 2 == 0 ? 12 : -12, i % 3 == 0 ? 9 : -9, i * 10) != "dizzy", "small pointer jitter never causes dizziness");
Check(jitter.ReversalCount == 0 && jitter.Release(2020).Kind == "gentle", "jitter does not create a brisk release");
var paused = Fresh();
paused.Move(64, 0, 100); paused.Move(-64, 0, 200); paused.Move(64, 0, 300);
Check(paused.ReversalCount == 2, "has partial streak");
paused.Tick(900);
Check(paused.ReversalCount == 0, "stationary pause clears partial streak");
paused.Move(-64, 0, 950); paused.Move(64, 0, 1050);
Check(!paused.IsDizzy && paused.ReversalCount == 1, "new streak starts after pause");
var lingering = Fresh(); lingering.Move(200, 0, 100);
Check(lingering.LastSpeedDipPerSecond >= 550, "fast motion exposes speed for rendering");
lingering.Tick(300);
Check(lingering.LastSpeedDipPerSecond == 0 && lingering.Release(300).Kind == "gentle", "stopping before release removes stale speed");
var sparseSlow = Fresh(); sparseSlow.Move(100, 0, 1000);
Check(sparseSlow.Release(1000).Kind == "gentle", "a slow sparse sample after pause does not invent high release speed");
var resumedFast = Fresh(); resumedFast.Tick(1000); resumedFast.Move(60, 0, 1010); resumedFast.Move(90, 0, 1025);
Check(resumedFast.Release(1025).Kind == "brisk", "fresh rapid samples regain speed after a stationary hold");
var dangling = Fresh();
Check(dangling.Tick(1799) == null && dangling.Tick(1800) == "dangling", "long stationary hold emits dangling at threshold");
Check(dangling.Tick(2000) == null && dangling.Tick(3500) == null, "dangling emits only once");
Check(dangling.Release(3500).Kind == "long_hold", "long hold has its own landing");
var duplicate = Fresh();
for (int i = 0; i < 10; i++) Check(duplicate.Move(i % 2 == 0 ? 80 : -80, 0, 0) == null, "same-millisecond duplicate events cannot shake");
Check(duplicate.Release(0).Kind == "gentle", "zero-time jumps have no release velocity");
var rollback = Fresh(); Shake(rollback);
Check(rollback.Move(0, 0, 100) == null && !rollback.IsDizzy && rollback.ReversalCount == 0, "clock rollback starts a clean session");
Check(rollback.Release(50).HeldMs == 0, "release rollback never yields negative held time");
var cancelled = Fresh(); Shake(cancelled); cancelled.Reset();
Check(!cancelled.Active && cancelled.Move(80, 0, 1000) == null && cancelled.Tick(5000) == null, "cancel blocks stale move and hold callbacks");
Check(cancelled.Release(5000) == new DragRelease("gentle", 0, 0), "inactive release is harmless");
var invalid = Fresh();
Check(invalid.Move(double.NaN, 1, 50) == null && double.IsFinite(invalid.LastSpeedDipPerSecond), "non-finite sample ignored");
invalid.Begin(double.PositiveInfinity, 0, 100);
Check(!invalid.Active, "invalid begin stays inactive");

// Same triangular trajectory with dense and sparse event delivery must agree.
foreach (int step in new[] { 5, 10, 20, 50, 100 })
{
    var brain = Fresh(); var emitted = new List<string>();
    for (int t = step; t <= 650; t += step)
    {
        int leg = t / 100;
        double fraction = (t % 100) / 100d;
        double x = leg == 0 ? fraction * 64 : leg % 2 == 1 ? 64 - fraction * 128 : -64 + fraction * 128;
        var reaction = brain.Move(x, 0, t);
        if (reaction != null) emitted.Add(reaction);
    }
    Check(brain.IsDizzy && emitted.SequenceEqual(new[] { "shake_warning", "dizzy" }), $"sampling interval {step}ms preserves gesture");
}
Console.WriteLine($"PASS: {passed} checks; shaking, release types, jitter rejection, pause reset, sample-rate independence, cancellation, clock rollback.");
