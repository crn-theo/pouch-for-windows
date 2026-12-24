using System;
using System.Linq;

namespace Pouch;

/// <summary>How things move: the curves handed to Windows.</summary>
static class MotionTests
{
    public static void TestWays()
    {
        var w = new Way(0.92, 1, 240); Tests.Check(w.At(-5) == 0.92 && w.At(0) == 0.92 && w.At(240) == 1 && w.At(9999) == 1 && w.End == 240, "a way begins and ends where it should"); var last = 0.0; var on = true; for (var t = 0; t <= 240; t++) { on &= w.At(t) >= last; last = w.At(t); } Tests.Check(on, "without ever going back");
        var late = new Way(1, 0, 90, t => t, 250); Tests.Check(late.At(249) == 1 && Math.Abs(late.At(295) - 0.5) < 1e-9 && late.At(340) == 0 && late.End == 340, "it can begin later"); Tests.Check(Way.Still(3).End == 0 && Way.Still(3).At(0) == 3, "or stay");
        var past = Way.Past(0.12); Tests.Check(Math.Abs(past(0)) < 1e-9 && Math.Abs(past(1) - 1) < 1e-9 && Enumerable.Range(1, 99).Max(n => past(n / 100.0)) is > 1.001 and < 1.1, "a little too far, then back"); foreach (var f in new Func<double, double>[] { Way.Settle, Way.Leave, Way.Slow, Way.Both }) Tests.Check(Math.Abs(f(0)) < 1e-9 && Math.Abs(f(1) - 1) < 1e-9, "every curve goes from 0 to 1");
        Tests.Check(Pose.Rest is { Size: 1, Seen: 1, Lean: 0, X: 0, Y: 0 }, "in its place, whole");
    }
}
