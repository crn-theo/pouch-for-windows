using System;
using System.Collections.Generic;
using System.Linq;

namespace Pouch;

/// <summary>Where the pocket stands in the taskbar, and when it moves. No window and no waiting: the neighbours and the clock are made up.</summary>
static class PlaceTests
{
    const int Wide = 56;
    static Strip Bar(int buttons, int clock, params (int, int)[] others) => new(buttons, clock, Wide, 1, others);

    public static void TestPlaceBest()
    {
        // Two widgets of other programs beside the clock area.
        Tests.Same(Bar(900, 1539).Best(), 1505, "alone: beside the clock, with room for one more icon"); Tests.Same(Bar(900, 1539, (1508, 1537), (1423, 1506)).Best(), 1389, "left of both neighbours");
        Tests.Same(Bar(900, 1539, (1508, 1537), (1365, 1448)).Best(), 1331, "not in the narrow hole between them, although it fits"); Tests.Same(Bar(900, 1539, (1508, 1537), (1332, 1415)).Best(), 1474, "but in a roomy one"); Tests.Same(Bar(900, 1539, (1508, 1537), (1333, 1416)).Best(), 1474, "roomy to the pixel"); Tests.Same(Bar(900, 1539, (1508, 1537), (1334, 1417)).Best(), 1300, "and not one less");
        Tests.Same(Bar(1335, 1539, (1508, 1537), (1423, 1506)).Best(), 1399, "with less air when the app buttons come close"); Tests.Same(Bar(1357, 1539, (1508, 1537), (1423, 1506)).Best(), 1421, "with none"); Tests.Same(Bar(1358, 1539, (1508, 1537), (1423, 1506)).Best(), null, "then nowhere");
        Tests.Same(Bar(1350, 1539, (1508, 1537), (1365, 1440)).Best(), 1498, "or in the narrow hole, when it is all there is"); Tests.Same(new Strip(1350, 2308, 84, 1.5, new[] { (2262, 2305) }).Best(), 2211, "larger at a larger scale");
        Tests.Same(Bar(900, 1539, (100, 183)).Best(), 1505, "a widget at the other end counts for nothing"); Tests.Same(Bar(900, 1539, (1450, 1537), (1500, 1530)).Best(), 1416, "nor do two on top of each other confuse it");
    }

    public static void TestPlaceSays()
    {
        var s = Bar(900, 1539, (1423, 1506), (1000, 1100)); Tests.Check(!s.Covered(1423) && s.Covered(1424) && !s.Covered(1156) && s.Covered(1155) && s.Covered(1540), "covered from the first pixel"); Tests.Check(Bar(900, 1539).Covered(957) && !Bar(900, 1539).Covered(958), "the app buttons take their place");
        Tests.Check(!s.Tight(1389) && Bar(900, 1539, (1508, 1537), (1365, 1448)).Tight(1506), "a narrow hole is told from a roomy one"); Tests.Check(!Bar(900, 1539).Deserted(1399) && Bar(900, 1539).Deserted(1398), "a large part of the crowd has left"); Tests.Same(s.Room(1389), 287, "grows up to the neighbour on its left"); Tests.Same(Bar(900, 1539, (1423, 1506)).Room(1389), 481, "or up to the app buttons"); Tests.Same(Bar(900, 1539, (1300, 1350)).Room(1389), Wide, "never less than itself");
        Tests.Check(!s.Crosses(1430, 1389), "slides out from under the one that came over it"); Tests.Check(s.Crosses(1530, 1389) && s.Crosses(1389, 1530), "but not through somebody"); Tests.Check(!s.Crosses(1389, 1300) && !s.Crosses(1300, 1389), "free way");
    }

    // ---- a recording: an icon came beside the clock for five seconds

    static readonly (long T, int Clock, int Follower, int Jumper)[] Seen =
    {
        (0, 1539, 1508, 1365), (6, 1507, 1508, 1365), (35, 1507, 1508, 1422), (275, 1507, 1476, 1422), (859, 1507, 1476, 1391), (5013, 1539, 1476, 1391), (5269, 1539, 1508, 1391), (5728, 1539, 1508, 1423),
    };

    public static void TestPlaceRecorded()
    {
        int moves = 0, was = 0; var p = new Patience(); int? at = null; long now = 0;
        void Until(long t, Func<Strip> bar) { for (; now < t; now += 5) { var x = p.Look(bar(), now, false); if (at != x) { if (at != null) moves++; at = x; } } }
        Until(30_000, () => Bar(1100, 1539, (1508, 1537), (1365, 1448))); was = at ?? 0; Tests.Same(was, 1331, "left of both"); Tests.Same(moves, 0, "at once");
        for (var again = 0; again < 20; again++) { var from = now; Until(from + 90_000, () => { var e = Seen.Last(x => x.T <= now - from); return Bar(1100, e.Clock, (e.Follower, e.Follower + 29), (e.Jumper, e.Jumper + 83)); }); }
        Tests.Same(moves, 0, "the icon comes and goes twenty times, and the pocket never moves"); Tests.Same(at, was, "from its place");
        // The same with the rule before.
        var old = new Before(); now = 0; at = null; moves = 0; for (; now < 12_000; now += 5) { var e = Seen.Last(x => x.T <= now); var x = old.Look(1100, e.Clock, new[] { (e.Follower, e.Follower + 29), (e.Jumper, e.Jumper + 83) }, now); if (at != x) { if (at != null) moves++; at = x; } } Tests.Same(moves, 3, "the rule before moved it as often as it was seen to");
    }

    /// <summary>The rule before, to compare: the rightmost hole, to the left at once, to the right after a second and a half.</summary>
    sealed class Before
    {
        int? current; long since = -1; public long Next = long.MaxValue;
        public int? Look(int buttons, int clock, IEnumerable<(int L, int R)> others, long now)
        {
            var x = Place(buttons + 8, clock, current - Wide, others, out var later); if (!later) since = -1; else if (since < 0) since = now; else if (now - since >= 1500) { x = Place(buttons + 8, clock, null, others, out _); since = -1; }
            Next = since >= 0 ? since + 1500 : long.MaxValue; return current = x + Wide;
        }
        static int? Place(int low, int clock, int? current, IEnumerable<(int L, int R)> others, out bool later)
        {
            later = false; int? best = null; var edge = clock; var free = current is int c && c >= low && c + Wide <= clock - 2;
            foreach (var o in others.Where(o => o.R > low && o.L < clock).OrderByDescending(o => o.R)) { if (best == null && edge - 2 - Wide >= Math.Max(low, o.R + 2)) best = edge - 2 - Wide; edge = Math.Min(edge, o.L); if (free && current < o.R && current + Wide > o.L) free = false; }
            if (best == null && edge - 2 - Wide >= low) best = edge - 2 - Wide; if (best != null && free && best > current) { later = true; return current; } return best;
        }
    }

    // ---- a whole day

    /// <summary>
    /// A busy taskbar for ten hours. The follower goes after the clock area, 0.25 s later. The jumper jumps after 35 ms into any free place further right, and goes back beside its right neighbour
    /// after 0.7 s, over whoever stands there ("rude") or into the rightmost free place. Icons come for a few seconds, programs open and close.
    /// </summary>
    sealed class Day
    {
        readonly Random rnd; readonly bool rude, old; readonly SortedDictionary<(long, int), Action> plan = new(); int number;
        public long Now; int icons, blinking, apps = 6; int follower = -1, followerWide = 29, jumper = -1; int? pocket; bool up; readonly Patience patience = new(); readonly Before before = new();
        public int Early, Late, Wrong; public long Longest, Beyond; long coveredFrom = -1, limit;
        public readonly List<string> Said = new();

        int Clock => 1555 - 32 * (icons + blinking); int Buttons => 850 + 22 * apps;
        List<(int L, int R)> Others { get { var l = new List<(int, int)>(); if (follower >= 0) l.Add((follower, follower + followerWide)); if (jumper >= 0) l.Add((jumper, jumper + 83)); return l; } }
        void At(long after, Action go) => plan[(Now + after, number++)] = go;
        long Some(double minutes) => (long)(-Math.Log(1 - rnd.NextDouble()) * minutes * 60_000) + 200;

        public Day(int seed, int order, bool rude, bool old)
        {
            rnd = new Random(seed); this.rude = rude; this.old = old; var turn = new[] { "FJP", "FPJ", "JFP", "JPF", "PFJ", "PJF" }[order]; long t = 0;
            foreach (var who in turn) { var w = who; At(t, () => { if (w == 'P') up = true; else if (w == 'F') { followerWide = rnd.Next(2) == 0 ? 29 : 58; follower = Clock - 2 - followerWide; } else jumper = Jump(-1) ?? -1; }); t += 300 + rnd.Next(5000); }
            At(1500, () => { icons++; Follow(); }); At(Some(5), Blink); At(Some(40), Device); At(Some(6), Apps); At(Some(500), Restart);
        }
        void Blink() { var n = rnd.Next(10) == 0 ? 2 : 1; blinking += n; Follow(); At(2000 + rnd.Next(13_000), () => { blinking -= n; Follow(); }); At(Some(5), Blink); }
        void Device() { if (follower >= 0) { var r = follower + followerWide; followerWide = 87 - followerWide; follower = r - followerWide; } At(Some(40), Device); }
        void Apps() { apps = Math.Max(4, Math.Min(19, apps + (rnd.Next(2) == 0 ? 1 : -1))); At(Some(6), Apps); }
        void Restart() { follower = -1; At(30_000 + rnd.Next(200_000), () => follower = Clock - 2 - followerWide); At(Some(500), Restart); }
        void Follow() => At(250, () => { if (follower >= 0) follower = Clock - 2 - followerWide; });

        /// <summary>The rightmost free place that holds the jumper, further right than "from".</summary>
        int? Jump(int from)
        {
            var taken = new List<(int L, int R)> { (Clock, 3000) }; if (follower >= 0) taken.Add((follower, follower + followerWide)); if (pocket is int p) taken.Add((p - Wide, p)); taken.Sort((a, b) => b.R.CompareTo(a.R));
            foreach (var t in taken) { var x = t.L - 2 - 83; if (x > from && x > 600 && !taken.Any(o => o.L < x + 83 && o.R > x)) return x; } return null;
        }
        void Jumper()
        {
            if (jumper < 0) return; if (Jump(jumper) != null) At(35, () => { if (jumper >= 0) jumper = Jump(jumper) ?? jumper; });
            int Beside() { var right = Clock; if (follower > jumper) right = Math.Min(right, follower); if (pocket is int p && p - Wide > jumper) right = Math.Min(right, p - Wide); return right - 2 - 83; }
            if (Beside() != jumper) At(700, () => { if (jumper >= 0 && Beside() != jumper) jumper = rude ? Beside() : Jump(-1) ?? jumper; });
        }

        public Day Run(long until = 36_000_000)
        {
            string state = null; var next = long.MaxValue;
            while (true)
            {
                var first = plan.First().Key; if (Math.Min(first.Item1, next) > until) return this;
                if (next < first.Item1) Now = Math.Max(Now, next); else { Now = first.Item1; var go = plan[first]; plan.Remove(first); go(); }
                if (up)
                {
                    var s = Bar(Buttons, Clock, Others.ToArray()); var at = old ? before.Look(Buttons, Clock, Others, Now) : patience.Look(s, Now, false); next = Math.Max(Now + 1, old ? before.Next : patience.Next);
                    if (at != pocket) { if (pocket != null) { if (Now < 60_000) Early++; else Late++; Said.Add($"{Now / 1000.0:0.0} s: {pocket} to {at}, clock {Clock}, follower {follower}+{followerWide}, jumper {jumper}, buttons {Buttons}"); } pocket = at; }
                    if (at is int x)
                    {
                        if (s.Covered(x)) { if (coveredFrom < 0) { coveredFrom = Now; limit = 0; } limit = Math.Max(limit, patience.Limit); Longest = Math.Max(Longest, Now - coveredFrom); Beyond = Math.Max(Beyond, Now - coveredFrom - limit); } else { if (coveredFrom >= 0) { Longest = Math.Max(Longest, Now - coveredFrom); Beyond = Math.Max(Beyond, Now - coveredFrom - limit); } coveredFrom = -1; if (x > Clock || x - Wide < Buttons) Wrong++; }
                    }
                }
                var seen = $"{Clock} {follower} {followerWide} {jumper} {pocket} {Buttons}"; if (seen != state) { state = seen; Jumper(); }
            }
        }
    }

    public static void TestPlaceDays()
    {
        int days = 0, early = 0, late = 0, oldMoves = 0, oldLeast = int.MaxValue, still = 0, worst = 0; long longest = 0;
        for (var order = 0; order < 6; order++) foreach (var rude in new[] { true, false }) for (var seed = 1; seed <= 8; seed++)
        {
            var d = new Day(seed, order, rude, false).Run(); var b = new Day(seed, order, rude, true).Run(); days++; early += d.Early; late += d.Late; if (d.Late == 0) still++; worst = Math.Max(worst, d.Early + d.Late); longest = Math.Max(longest, d.Longest); oldMoves += b.Early + b.Late; oldLeast = Math.Min(oldLeast, b.Early + b.Late);
            var name = $"day {seed}, order {order}, {(rude ? "rude" : "polite")}"; Tests.Check(d.Early <= 2 && d.Early + d.Late <= 8, $"{name}: {d.Early} + {d.Late} moves\n   " + string.Join("\n   ", d.Said)); Tests.Check(d.Beyond <= 0, $"{name}: covered for {d.Longest} ms, {d.Beyond} longer than its patience"); Tests.Same(d.Wrong, 0, name + ": outside its limits");
        }
        Console.WriteLine($"the pocket in {days} days of ten hours: {early / (double)days:0.0} moves in the first minute and {late / (double)days:0.0} later, {still} days without any later one, {worst} on the worst day, covered for {longest} ms at most; the rule before: {oldMoves / (double)days:0} moves a day, {oldLeast} on the best one");
        Tests.Check(late <= days * 3 && late * 20 < oldMoves, $"it stands still: {late} moves after the first minute in {days} days, {oldMoves} with the rule before");
    }

    /// <summary>Plays a taskbar that is asked for again and again, and says each change: "time:place".</summary>
    sealed class Play
    {
        public readonly Patience Patience = new(); public long Now; public int? At; public int Moves; public bool Busy; public string Said = ""; public long Longest; long from = -1;
        public void For(long ms, Func<Strip> bar)
        {
            for (var end = Now + ms; Now < end; Now += 5)
            {
                var s = bar(); var x = Patience.Look(s, Now, Busy); if (!Patience.Waiting && x != At) { if (Said.Length > 0) Moves++; Said += $" {Now}:{(x is int v ? v.ToString() : "none")}"; At = x; }
                if (At is int p && s.Covered(p)) { if (from < 0) from = Now; Longest = Math.Max(Longest, Now - from); } else from = -1;
            }
        }
    }

    public static void TestPlacePatience()
    {
        Strip Free() => Bar(900, 1539); Strip Pushed() => Bar(900, 1539, (1470, 1537));
        var p = new Play(); p.For(5000, Free); Tests.Same(p.Said, " 0:1505", "at the start it shows up at once"); p.For(200, Pushed); p.For(5000, Free); Tests.Same(p.Moves, 0, "who only passes by does not move it"); p.For(1000, Pushed); Tests.Same(p.Said, " 0:1505 10500:1436", "who stays does, once everything has been still for a moment");
        // A widget whose width changes with each number it shows.
        p = new Play(); p.For(5000, Free); p.For(3000, () => Bar(900, 1539, (1470 - (int)(p.Now / 50 % 3), 1537))); Tests.Check(p.Moves == 1 && p.Longest is > 1000 and <= 1205, $"somebody who never stands still is not waited for longer than that: {p.Moves}, {p.Longest} ms");
        p = new Play(); p.For(2000, Free); p.For(60_000, () => Bar(900, 1539, (1100, 1200), (1290, 1390))); Tests.Same(p.Moves, 0, "neighbours on its left do not move it"); p.For(1000, () => Bar(1500, 1539)); Tests.Check(p.At == null, "nothing fits: it goes"); p.For(1000, Free); Tests.Same(p.At, 1505, "and is back when something does");

        // Shut in between two of them as Windows starts, then much later.
        Strip In() => Bar(900, 1539, (1508, 1537), (1365, 1447)); p = new Play(); p.For(4000, Free); p.For(5000, In); Tests.Check(p.Moves == 1 && p.At == 1331, "shut in right after the start, it steps out:" + p.Said); p = new Play(); p.For(40_000, Free); p.For(60_000, In); Tests.Same(p.Moves, 0, "later it stays, as long as nobody needs its place");

        // The user is at it.
        p = new Play(); p.For(5000, Free); p.Busy = true; p.For(20_000, Pushed); Tests.Same(p.Moves, 0, "never while the user is at it"); p.Busy = false; p.For(250, Pushed); Tests.Same(p.Moves, 0, "nor the instant after"); p.For(200, Pushed); Tests.Same(p.At, 1436, "then it does what is due"); p = new Play(); p.For(5000, Free); p.Busy = true; p.For(5000, Pushed); p.For(500, Free); p.Busy = false; p.For(5000, Free); Tests.Same(p.Moves, 0, "or nothing, when it is over");

        // Back to the right, only when many have left and for good.
        Strip Full() => Bar(900, 1539, (1508, 1537), (1423, 1506), (1300, 1421)); p = new Play(); p.For(5000, Full); Tests.Same(p.At, 1266, "left of three"); p.For(120_000, () => Bar(900, 1539, (1406, 1537))); Tests.Same(p.Moves, 0, "a hole of the usual size is left alone"); p.For(50_000, Free); p.For(1000, Full); p.For(59_000, Free); Tests.Same(p.Moves, 0, "a large one too, for a minute"); p.For(2000, Free); Tests.Check(p.Moves == 1 && p.At == 1473, "then it comes back:" + p.Said);
        p = new Play(); p.For(5000, Free); p.For(2000, () => Bar(900, 1539, (1390, 1537))); Tests.Same(p.At, 1356, "pushed"); p.For(1_800_000, Free); Tests.Same(p.Moves, 1, "by somebody who will be back: it stays out of the way"); p = new Play(); p.For(5000, Free); p.For(2000, () => Bar(900, 1539, (1200, 1537))); p.For(62_000, Free); Tests.Same(p.Moves, 2, "unless the hole is a very large one");

        // Another screen, another scale, another taskbar.
        p = new Play(); p.For(5000, Free); p.Patience.Afresh(); p.For(200, () => Bar(900, 1920 + (int)p.Now % 7)); Tests.Same(p.At, 1505, "a new taskbar: nothing is decided while it changes"); p.For(400, () => Bar(900, 1920)); Tests.Same(p.At, 1886, "then it takes its place"); p.Busy = true; p.Patience.Afresh(); p.For(400, Free); Tests.Same(p.At, 1505, "even when the user is at it");
    }

    public static void TestPlaceNoFight()
    {
        // Somebody who wants to be the leftmost, and jumps there as soon as he is not.
        var p = new Play(); int him = 1454; long due = -1; Strip Leftmost() { if (p.At is int a && a < him) { if (due < 0) due = p.Now + 35; if (p.Now >= due) { him = a - Wide - 2 - 83; due = -1; } } return Bar(700, 1539, (him, him + 83)); }
        p.For(3_600_000, Leftmost); Tests.Check(p.Moves <= 1, "no leapfrog with one who wants to be the leftmost:" + p.Said);
        // Somebody who always comes and stands exactly on us.
        p = new Play(); him = 1300; due = -1; Strip On() { if (p.At is int a && him != a - 70) { if (due < 0) due = p.Now + 35; if (p.Now >= due) { him = a - 70; due = -1; } } return Bar(700, 1539, (him, him + 83)); }
        p.For(600_000, On); var first = p.Moves; p.For(3_000_000, On); Tests.Check(first <= 12 && p.Moves - first <= 20, $"nor with one who sits down on us: {first} moves in ten minutes, {p.Moves - first} in the next fifty");
        // Two pockets with the same rule, and an icon that comes and goes.
        Play a1 = new(), b1 = new(); int Icon(long t) => t / 7000 % 3 == 1 ? 1507 : 1539; for (var n = 0; n < 600_000 / 5; n++) { a1.For(5, () => b1.At is int o ? Bar(700, Icon(a1.Now), (o - Wide, o)) : Bar(700, Icon(a1.Now))); b1.For(5, () => a1.At is int o ? Bar(700, Icon(b1.Now), (o - Wide, o)) : Bar(700, Icon(b1.Now))); } Tests.Check(a1.Moves + b1.Moves <= 2, $"two pockets live side by side:{a1.Said},{b1.Said}");
    }
}
