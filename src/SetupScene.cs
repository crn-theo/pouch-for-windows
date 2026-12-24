using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pouch;

/// <summary>What is behind the setup page: the light of the presentation picture, and one large quiet disc.</summary>
public sealed class Backdrop : FrameworkElement
{
    static Color C(string c) => (Color)ColorConverter.ConvertFromString(c);
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; var r = new Rect(0, 0, w, h); if (Look.HighContrast) { dc.DrawRectangle(SystemColors.WindowBrush, null, r); return; }
        var dark = Look.Dark; var fall = new LinearGradientBrush(new GradientStopCollection { new(C(dark ? "#10161D" : "#DBE8F5"), 0), new(C(dark ? "#141518" : "#E7E8EA"), 0.5), new(C(dark ? "#1C1817" : "#F0E8E3"), 1) }, new Point(0, 0), new Point(1, 1)); fall.Freeze(); dc.DrawRectangle(fall, null, r);
        var size = Math.Max(h * 0.62, w * 0.3); dc.PushClip(new RectangleGeometry(r)); dc.DrawEllipse(new SolidColorBrush(C(dark ? "#16222F" : "#CFDFEE")), null, new Point(w * 0.98, h * 1.12), size, size); dc.Pop();
    }
}

/// <summary>A number that a spring pulls to its place. It keeps its speed when the place changes, so nothing ever starts again from nothing.</summary>
sealed class Spring
{
    public double At, To, Speed; readonly double pull, hold;
    /// <summary>"pull" is how fast, "hold" how much it is held back: under 1 it goes a little too far.</summary>
    public Spring(double at, double pull, double hold = 1) { At = To = at; this.pull = pull; this.hold = hold; }
    public void Step(double dt) { Speed += (pull * pull * (To - At) - 2 * hold * pull * Speed) * dt; At += Speed * dt; if (Rests) { At = To; Speed = 0; } }
    public bool Rests => Math.Abs(To - At) < 0.002 && Math.Abs(Speed) < 0.02;
    public void Rest() { At = To; Speed = 0; }
    public void Set(double at) { At = To = at; Speed = 0; }
}

/// <summary>
/// The living drawing of the setup page. The pocket is one and the same all along: large, then in the taskbar of a small screen, then under the wall it opens.
/// It has weight: what falls into it presses it down, and it comes back. Nothing is drawn while nothing moves.
/// </summary>
sealed class SetupScene : FrameworkElement
{
    public const double Wide = 640, High = 340, CardWide = 100, CardHigh = 74; const double Bar = 30, Foot = 330;
    /// <summary>The small screen.</summary>
    static readonly Rect Screen = new(64, 20, 512, High - 20);

    readonly Spring[] open = Enumerable.Range(0, 6).Select(_ => new Spring(0, 15, 0.72)).ToArray(), seen = { new(0, 19), new(0, 19), new(0, 19) }; int step = -1;
    readonly Spring px = new(320, 12, 0.86), py = new(Foot, 12, 0.86), pk = new(5.2, 12, 0.9), press = new(0, 25, 0.3), tilt = new(0, 15, 0.42), single = new(0, 13), here = new(0, 15, 0.7);
    readonly Spring cx = new(0, 14, 0.74), cy = new(0, 14, 0.74), ck = new(0, 14, 0.8), dim = new(0, 14); bool cardOut, homing, show = true; FloatCorner corner; double jump, jumpSpeed; bool jumping; Action landed;
    readonly Held[] held = { new("shot"), new("pdf"), new(FileIcons.Folder) }; int turn;

    /// <summary>Something that lives in the pocket. "Up" is how far above its place it is, in the measures of the pocket.</summary>
    sealed class Held { public readonly string Kind; public bool On, Falls; public readonly Spring Up = new(0, 17, 0.55), X = new(0, 13, 0.8), Lean = new(0, 13, 0.7), Seen = new(0, 20); public Held(string kind) => Kind = kind; }

    public SetupScene() { IsHitTestVisible = false; Width = Wide; Height = High; wake.Tick += (_, _) => { wake.Stop(); Run(); }; Unloaded += (_, _) => Stop(); RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality); }

    // ---- what the page asks for

    static readonly Point[] Places = { new(364, High - Bar - 12 - CardHigh / 2), new(Screen.Right - 14 - CardWide / 2, High - Bar - 12 - CardHigh / 2), new(Screen.X + 14 + CardWide / 2, High - Bar - 12 - CardHigh / 2), new(Screen.Right - 14 - CardWide / 2, Screen.Y + 14 + CardHigh / 2) };
    public static Rect Place(FloatCorner c) { var p = Places[(int)c]; return new(p.X - CardWide / 2, p.Y - CardHigh / 2, CardWide, CardHigh); }
    /// <summary>The place under the pointer, or none.</summary>
    public FloatCorner? Pointed { get => pointed; set { pointed = value; InvalidateVisual(); } } FloatCorner? pointed;

    public void Turn(int to)
    {
        var first = step < 0; step = to; script.Clear(); for (var i = 0; i < 3; i++) seen[i].To = i == to ? 1 : 0; here.To = 1; landed = null;
        (px.To, py.To, pk.To) = to switch { 0 => (320, Foot, 5.2), 1 => (Places[0].X, High - 4.5, 0.86), _ => (320, Foot, 2.5) }; single.To = to == 0 ? 0 : 1; Open(false); foreach (var d in Keys.Down) d.To = 0; if (to == 1) cardOut = homing = false; else if (cardOut) Home();
        Arrange(); if (Look.Animate) { if (first) foreach (var h in held) { h.Seen.Set(0); h.Up.Set(-30); } Begin(first); } else Settle(); Run();
    }

    public void Keep(bool shots, bool files, bool folders)
    {
        var on = new[] { shots, files, folders }; for (var i = 0; i < 3; i++)
        {
            var h = held[i]; if (h.On == on[i]) continue; h.On = on[i]; if (step != 0) continue;
            if (h.On) Fall(h); else { h.Falls = false; h.Up.To = -14; h.Up.Speed = -60; press.Speed -= 1.6; }
        }
        Arrange(); if (!Look.Animate) Settle(); Run();
    }

    public void Show(bool on, FloatCorner where)
    {
        var moved = where != corner; corner = where; dim.To = on ? 0 : 1; if (show == on && !moved) return; show = on; if (step != 1) return; script.Clear();
        if (!on) Home(); else if (cardOut && !homing) (cx.To, cy.To) = (Places[(int)where].X, Places[(int)where].Y); else Out(); Again(1); if (!Look.Animate) Settle(); Run();
    }

    /// <summary>The keys have an element of their own, among the words. They go down here.</summary>
    public readonly SetupKeys Keys = new();
    public void SetKeys(IReadOnlyList<string> all) { Keys.Show(all); if (step == 2) { script.Clear(); Open(false); Again(2, 2.2); } Run(); }

    /// <summary>One small hop, for the end.</summary>
    public void Hop(Action then) { if (!Look.Animate) { then(); return; } script.Clear(); landed = then; press.Speed = 3.2; At(0.09, () => Jump(230)); Run(); }

    // ---- the story

    readonly List<(double At, Action Go)> script = new(); readonly Stopwatch clock = Stopwatch.StartNew(); readonly DispatcherTimer wake = new(); double now, last; bool running, still; long frame;
    void At(double after, Action go) => script.Add((now + after, go));

    void Begin(bool first)
    {
        now = clock.Elapsed.TotalSeconds; if (step == 0)
        {
            // It says hello, then what is on falls into it.
            var on = held.Where(h => h.On).ToList(); if (first) { here.Set(0); here.To = 1; At(0.42, () => { press.Speed = 5.5; tilt.Speed = 70; }); }
            for (var i = 0; i < on.Count; i++) { var h = on[i]; if (first) At(0.95 + i * 0.24, () => Fall(h)); }
        }
        Again(step, step switch { 0 => first ? 5.5 : 4, 1 => 0.42, _ => 0.6 });
    }

    /// <summary>What goes on for as long as one looks at a step: slowly, with long rests.</summary>
    void Again(int which, double after = -1)
    {
        if (!Look.Animate || still) return; now = clock.Elapsed.TotalSeconds;
        if (which == 0) At(after < 0 ? 5 : after, () => { var on = held.Where(h => h.On).ToList(); if (on.Count > 0) { var h = on[turn++ % on.Count]; h.Falls = true; h.Up.Speed = -62; press.Speed += 1.4; } Again(0); });
        else if (which == 1) { if (!show) return; if (after >= 0) { At(after, Out); At(after + 6, () => Again(1)); return; } At(5.5, Home); At(6.9, Out); At(7, () => Again(1)); }
        else { var t = after < 0 ? 2.6 : after; for (var i = 0; i < Keys.Down.Count; i++) { var d = Keys.Down[i]; At(t + i * 0.13, () => d.To = 1); At(t + Keys.Down.Count * 0.13 + 0.42, () => d.To = 0); } At(t + Keys.Down.Count * 0.13 + 0.08, () => { Open(true); press.Speed += 2.4; }); At(t + 4.8, () => Open(false)); At(t + 5, () => Again(2)); }
    }

    /// <summary>The wall comes out of the pocket, one tile after the other, and goes back the same way.</summary>
    void Open(bool on) { for (var i = 0; i < 6; i++) { var o = open[i]; var to = on ? 1 : 0; if (o.To == to) continue; if (Look.Animate) At((on ? i : 5 - i) * 0.035, () => o.To = to); else o.To = to; } if (!on && Look.Animate) At(0.3, () => press.Speed += 1.8); }
    void Fall(Held h) { h.Up.Set(-24); h.Seen.Set(0); h.Seen.To = 1; h.Falls = true; h.Up.Speed = 20; }
    void Jump(double speed) { jumping = true; jumpSpeed = -speed; }
    void Out() { if (!show) return; if (!cardOut) { cx.Set(px.At); cy.Set(High - Bar + 4); ck.Set(0.12); } cardOut = true; homing = false; (cx.To, cy.To, ck.To) = (Places[(int)corner].X, Places[(int)corner].Y, 1); press.Speed -= 2.2; }
    void Home() { if (!cardOut) return; homing = true; (cx.To, cy.To, ck.To) = (px.To, step == 1 ? High - Bar + 2 : py.To - 22 * pk.To, 0.05 * pk.To + 0.1); }

    /// <summary>Where each thing stands once it is in the pocket: side by side like flowers, or the first one alone when the pocket is small.</summary>
    void Arrange()
    {
        var on = held.Where(h => h.On).ToList(); foreach (var h in held) { var n = on.IndexOf(h); if (n < 0) { h.Seen.To = 0; continue; } var side = on.Count == 1 ? 0 : on.Count == 2 ? n * 2 - 1 : h.Kind == "shot" ? 0 : h.Kind == "pdf" ? -1 : 1; h.X.To = side * (on.Count == 2 ? 3 : 3.5); h.Lean.To = side * (on.Count == 2 ? 8 : 10); if (step == 0) { if (!h.Falls && h.Up.To < 0) h.Up.To = 0; if (h.Up.At > -20 || !Look.Animate) h.Seen.To = 1; h.Up.To = 0; } }
    }

    /// <summary>Everything where it is going, at once.</summary>
    public void Settle()
    {
        script.Clear(); foreach (var h in held) { h.Falls = false; h.Up.Set(h.On ? 0 : -14); h.Seen.Set(h.On ? 1 : 0); h.X.Rest(); h.Lean.Rest(); } foreach (var s in All) s.Rest();
        press.Set(0); tilt.Set(0); if (step == 1 && show) { cardOut = true; homing = false; cx.Set(Places[(int)corner].X); cy.Set(Places[(int)corner].Y); ck.Set(1); } else cardOut = homing = false; if (step == 2) foreach (var o in open) o.Set(1); InvalidateVisual();
    }
    IEnumerable<Spring> All => seen.Concat(new[] { px, py, pk, press, tilt, single, here, cx, cy, ck, dim }).Concat(open).Concat(Keys.Down);

    /// <summary>Nobody looks: it finishes what it was doing, then waits.</summary>
    public void Rest(bool on) { if (still == on) return; still = on; if (on) script.Clear(); else if (step >= 0) { if (step == 0) foreach (var h in held.Where(h => h.On && h.Seen.At < 0.5)) Fall(h); if (step == 1 && show && !cardOut) Out(); Again(step); Run(); } }

    void Stop() { wake.Stop(); if (running) { running = false; CompositionTarget.Rendering -= Frame; } script.Clear(); landed = null; }

    void Run()
    {
        if (!Look.Animate) { InvalidateVisual(); return; }
        if (running) return; wake.Stop(); now = last = clock.Elapsed.TotalSeconds; running = true; CompositionTarget.Rendering += Frame;
    }

    void Frame(object s, EventArgs e)
    {
        // WPF may call twice for one picture.
        if (e is System.Windows.Media.RenderingEventArgs r) { if (r.RenderingTime.Ticks == frame) return; frame = r.RenderingTime.Ticks; }
        now = clock.Elapsed.TotalSeconds; foreach (var go in script.Where(x => x.At <= now).OrderBy(x => x.At).ToList()) { script.Remove(go); go.Go(); }
        // After a pause it goes on, it does not catch up.
        var dt = Math.Min(0.05, now - last); last = now; for (var n = Math.Max(1, (int)Math.Ceiling(dt * 300)); n > 0 && dt > 0; ) { var part = dt / n; for (var i = 0; i < n; i++) Step(part); break; }
        InvalidateVisual(); if (step == 2) Keys.InvalidateVisual(); if (Moving) return;
        running = false; CompositionTarget.Rendering -= Frame; if (script.Count == 0) return; wake.Interval = TimeSpan.FromSeconds(Math.Max(0.005, script.Min(x => x.At) - now)); wake.Start();
    }

    bool Moving => jumping || held.Any(h => h.Falls || !h.Up.Rests || !h.X.Rests || !h.Lean.Rests || !h.Seen.Rests) || All.Any(s => !s.Rests);

    void Step(double dt)
    {
        foreach (var s in All) s.Step(dt);
        foreach (var h in held)
        {
            h.X.Step(dt); h.Lean.Step(dt); h.Seen.Step(dt); if (!h.Falls) { h.Up.Step(dt); continue; }
            // It falls as things do, and what it brings goes into the pocket.
            h.Up.Speed += 330 * dt; h.Up.At += h.Up.Speed * dt; if (h.Up.At < 0 || h.Up.Speed < 0) continue; press.Speed += h.Up.Speed * 0.036; h.Falls = false; h.Up.To = 0; h.Up.Speed *= 0.5;
        }
        if (homing && Math.Abs(cx.At - cx.To) < 8 && Math.Abs(cy.At - cy.To) < 11) { cardOut = homing = false; press.Speed += 4.2; }
        if (jumping) { jumpSpeed += 1500 * dt; jump += jumpSpeed * dt; if (jump >= 0 && jumpSpeed > 0) { jumping = false; jump = 0; press.Speed = 5; var next = landed; landed = null; if (next != null) At(0.12, next); } }
    }

    // ---- drawing

    static Brush B(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
    static Brush Down(string top, string end) { var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(end), 90); b.Freeze(); return b; }
    static readonly Brush[] land = { Down("#F6C99B", "#F3DCC4"), B("#FFF3DC"), B("#8FA9C6"), B("#5F7F9F"), B("#35536E") }; static readonly Geometry[] ranges = { Range(0.62, 0.42, 0.6, 0.4, 0.64, 0.46, 0.58), Range(0.7, 0.66, 0.54, 0.72, 0.56, 0.68, 0.64), Range(0.86, 0.74, 0.84, 0.76, 0.88, 0.74, 0.82) };
    static Geometry Range(params double[] p) { var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(new Point(0, 1), true, true); for (var i = 0; i < p.Length; i++) s.LineTo(new Point((double)i / (p.Length - 1), p[i]), true, true); s.LineTo(new Point(1, 1), true, true); } g.Freeze(); return g; }

    /// <summary>Hills in the evening: the picture that stands for every screenshot.</summary>
    static void Hills(DrawingContext dc, Rect r, double radius, double sunAt = 0.72)
    {
        dc.PushClip(Shapes.Soft(r, radius)); dc.DrawRectangle(land[0], null, r); var sun = Math.Min(r.Width, r.Height) * 0.075; dc.DrawEllipse(land[1], null, new Point(r.X + r.Width * sunAt, r.Y + r.Height * 0.27), sun, sun);
        dc.PushTransform(new MatrixTransform(r.Width, 0, 0, r.Height, r.X, r.Y)); for (var i = 0; i < 3; i++) dc.DrawGeometry(land[i + 2], null, ranges[i]); dc.Pop(); dc.Pop();
    }

    /// <summary>One of the three kinds, on a tile of the page: as high as asked, standing in the middle.</summary>
    public static void Sign(DrawingContext dc, string kind, Point middle, double high, double dpi)
    {
        if (kind != "shot") { FileIcons.Draw(dc, kind, new Point(middle.X - FileIcons.Width(kind, high) / 2, middle.Y - high / 2), high); return; }
        double w = high * 1.3, h = high * 0.94; var r = new Rect(middle.X - w / 2, middle.Y - h / 2, w, h); Print(dc, r, high * 0.17, high * 0.06, dpi);
    }

    static void Print(DrawingContext dc, Rect r, double radius, double mat, double dpi)
    {
        Shade.Draw(dc, r, radius, "print", dpi); dc.DrawGeometry(Brushes.White, null, Shapes.Soft(r, radius)); r.Inflate(-mat, -mat); Hills(dc, r, radius - mat);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (step < 0) return; var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; void Part(int n, Action draw) { var o = Math.Min(1, seen[n].At); if (o < 0.01) return; dc.PushOpacity(o); draw(); dc.Pop(); }
        Part(1, () => Desk(dc, dpi)); Part(2, () => Wall(dc, dpi)); Pocket(dc, dpi); Card(dc, dpi);
    }

    void Pocket(DrawingContext dc, double dpi)
    {
        double k = pk.At * (0.8 + 0.2 * here.At), q = Math.Max(-0.3, Math.Min(0.3, press.At * 0.55)), x = px.At, y = py.At + jump; dc.PushOpacity(Math.Max(0, Math.Min(1, here.At * 1.6)));
        // On the ground it throws a shadow, smaller when it is in the air.
        if (seen[1].At < 0.98 && !Look.HighContrast) { var far = 1 + jump / 90; dc.PushOpacity((1 - seen[1].At) * Math.Max(0.2, far)); dc.DrawEllipse(Floor, null, new Point(x, py.At + 0.6 * k), 15.5 * k * (1 + q * 0.6) * (0.75 + 0.25 * far), 2.6 * k); dc.Pop(); }
        // Its foot stays where it is: pressed down, it gets lower and wider.
        var m = Matrix.Identity; m.Translate(-14, -25); m.Scale(k * (1 + q * 0.7), k * (1 - q)); m.Rotate(tilt.At); m.Translate(x, y); dc.PushTransform(new MatrixTransform(m)); dc.DrawGeometry(Look.Get("PocketBack"), null, ChipView.Back);
        var one = held.FirstOrDefault(h => h.On); var small = single.At; var gone = cardOut ? 1 : step == 2 ? Math.Max(0, Math.Min(1, open[0].At * 1.5)) : 0;
        foreach (var h in new[] { held[0], held[1], held[2] }.OrderBy(h => h == one ? small : 0))
        {
            var o = Math.Max(0, Math.Min(1, h.Seen.At)) * (h == one ? 1 - gone * small : 1 - Math.Min(1, small * 1.6)); if (o < 0.01) continue; double Mix(double a, double b) => a + (b - a) * small; var alone = held.Count(z => z.On) == 1; 
            double middle = 14 + h.X.At * (1 - small), up = h.Up.At * (1 - small); dc.PushOpacity(o); dc.PushTransform(new RotateTransform(h.Lean.At * (1 - small), 14 + h.X.At * (1 - small), 22)); dc.PushTransform(new TranslateTransform(0, up));
            if (h.Kind == "shot") { double w = Mix(alone ? 21 : 15, 22), t = Mix(alone ? -8.5 : -10, -8), hi = w * Mix(alone ? 1.06 : 1.32, 0.94); var r = new Rect(middle - w / 2, t, w, hi); if (k > 1.5) Shade.Draw(dc, r, 3.1, "print", 6 * dpi); dc.DrawGeometry(Brushes.White, null, Shapes.Soft(r, 3.1)); r.Inflate(-0.9, -0.9); Hills(dc, r, 2.3); }
            else { var hi = Mix(h.Kind == "pdf" ? alone ? 21 : 19 : alone ? 20 : 14.5, 22.5); FileIcons.Draw(dc, h.Kind, new Point(middle - FileIcons.Width(h.Kind, hi) / 2, Mix(h.Kind == "pdf" ? -8 : alone ? -5.5 : -3.6, h.Kind == "pdf" ? -8 : -6)), hi, peeking: true); }
            dc.Pop(); dc.Pop(); dc.Pop();
        }
        dc.PushTransform(new TranslateTransform(0, -0.5)); dc.DrawGeometry(Shadow, null, ChipView.Front); dc.Pop(); dc.DrawGeometry(Look.Get("PocketFront"), null, ChipView.Front); if (!Look.HighContrast) dc.DrawGeometry(null, k > 1.5 ? Thread : ChipView.Hem, ChipView.Mouth); dc.Pop(); dc.Pop();
    }
    static readonly Brush Shadow = B("#2E000000"), Floor = MakeFloor(); static readonly Pen Thread = MakeThread();
    static Brush MakeFloor() { var b = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(64, 11, 18, 32), 0), new(Color.FromArgb(38, 11, 18, 32), 0.45), new(Color.FromArgb(0, 11, 18, 32), 1) }); b.Freeze(); return b; }
    static Pen MakeThread() { var p = new Pen(B("#2EFFFFFF"), 0.45) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    /// <summary>The small screen, its taskbar and the four places.</summary>
    void Desk(DrawingContext dc, double dpi)
    {
        Shade.Draw(dc, Screen, 22, "card", dpi); Hills(dc, Screen, 22, 0.3); dc.PushClip(Shapes.Soft(Screen, 22)); var bar = new Rect(Screen.X, High - Bar, Screen.Width, Bar); dc.DrawRectangle(Look.HighContrast ? Look.Get("Paper") : Look.Dark ? BarDark : BarLight, null, bar);
        // The programs in the middle, the clock at the end.
        var quiet = Look.Get("Fill"); for (var i = 0; i < 3; i++) dc.DrawGeometry(Look.Get("FillOver"), null, Shapes.Soft(new Rect(Screen.X + Screen.Width / 2 - 88 + i * 24, bar.Y + 8, 14, 14), 4)); dc.DrawRoundedRectangle(Look.Get("FillOver"), null, new Rect(Screen.Right - 50, bar.Y + 10, 34, 3.5), 1.7, 1.7); dc.DrawRoundedRectangle(Look.Get("FillOver"), null, new Rect(Screen.Right - 40, bar.Y + 17, 24, 3.5), 1.7, 1.7); dc.Pop();
        Mini.Edge(dc, Screen, 22, dpi, "PictureEdge"); var pale = 1 - 0.55 * dim.At; dc.PushOpacity(pale);
        for (var i = 0; i < 4; i++) { var r = Place((FloatCorner)i); var over = pointed == (FloatCorner)i; dc.DrawGeometry(over ? EmptyOver : Empty, new Pen(Look.HighContrast ? Look.Get("Ink") : EmptyRim, 1.25), Shapes.Soft(r, 12)); }
        dc.Pop();
    }
    static readonly Brush BarLight = B("#F0F3F7FB"), BarDark = B("#F01C1D24"), Empty = B("#38FFFFFF"), EmptyOver = B("#70FFFFFF"), EmptyRim = B("#8CFFFFFF");

    void Card(DrawingContext dc, double dpi)
    {
        if (!cardOut || ck.At < 0.02) return; dc.PushTransform(new MatrixTransform(ck.At, 0, 0, ck.At, cx.At, cy.At)); Print(dc, new Rect(-CardWide / 2, -CardHigh / 2, CardWide, CardHigh), 12, 4, dpi); dc.Pop();
    }

    /// <summary>What the keys open: the latest ones, side by side above the pocket.</summary>
    void Wall(DrawingContext dc, double dpi)
    {
        const double W = 88, H = 74, Gap = 10, Out = Foot - 62; for (var i = 5; i >= 0; i--)
        {
            var o = open[i].At; if (o < 0.02) continue; double x = 320 + (i % 3 - 1) * (W + Gap), y = Out - 22 - H / 2 - (1 - i / 3) * (H + Gap), k = 0.2 + 0.8 * o; dc.PushOpacity(Math.Min(1, o * 2)); dc.PushTransform(new MatrixTransform(k, 0, 0, k, 320 + (x - 320) * o, Out + (y - Out) * o)); var r = new Rect(-W / 2, -H / 2, W, H); Shade.Draw(dc, r, 17, "capsule", dpi);
            if (i == 0) Hills(dc, r, 17); else if (i == 2) { dc.DrawGeometry(Night, null, Shapes.Soft(r, 17)); foreach (var (at, down, w, good) in new[] { (17, 17, 36, 0), (23, 29, 28, 0), (23, 41, 46, 0), (23, 53, 30, 1) }) dc.DrawRoundedRectangle(good == 1 ? Green : Grey, null, new Rect(r.X + at, r.Y + down, w, 3.4), 1.7, 1.7); }
            else { dc.DrawGeometry(i == 3 ? Brushes.White : Look.Get("Cover"), null, Shapes.Soft(r, 17)); if (i == 3) for (var n = 0; n < 5; n++) { var h = new[] { 16, 23, 19, 32, 42 }[n]; dc.DrawRoundedRectangle(n == 4 ? Blue : Sky, null, new Rect(r.X + 19.5 + n * 10.6, r.Bottom - 16 - h, 6.8, h), 1.8, 1.8); } else { var kind = i == 1 ? "pdf" : i == 4 ? FileIcons.Folder : "zip"; FileIcons.Draw(dc, kind, new Point(-FileIcons.Width(kind, 40) / 2, -20), 40); } }
            Mini.Edge(dc, r, 17, dpi, i is 0 or 2 or 3 ? "PictureEdge" : "Rim"); dc.Pop(); dc.Pop();
        }
    }
    static readonly Brush Night = B("#15171C"), Grey = B("#8A919E"), Green = B("#5FBF7F"), Blue = B("#3B6FE0"), Sky = B("#C9D6F5");
}

/// <summary>The keys of the shortcut, large, standing out of the page. They go down when the scene presses them.</summary>
sealed class SetupKeys : FrameworkElement
{
    /// <summary>"Face" is how high the top of a key is: what stands beside the keys is centred on it.</summary>
    const double High = 58, Gap = 8, Deep = 5; public const double Face = High - Deep; List<string> keys = new(); public readonly List<Spring> Down = new();
    public SetupKeys() { Height = High; IsHitTestVisible = false; }
    static double Wide(string k) => Math.Max(70, Math.Ceiling(Look.Text(k, 18, Brushes.Black, 1, true).Width) + 40);
    public void Show(IReadOnlyList<string> all) { keys = all.ToList(); Down.Clear(); Down.AddRange(keys.Select(_ => new Spring(0, 34, 0.7))); Width = keys.Sum(Wide) + Gap * Math.Max(0, keys.Count - 1); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double at = 0, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; for (var i = 0; i < keys.Count; i++)
        {
            double w = Wide(keys[i]), up = Deep * (1 - Math.Max(0, Math.Min(1.1, Down[i].At))); var foot = new Rect(at, Deep, w, High - Deep); Shade.Draw(dc, foot, 16, "capsule", dpi); var shape = Shapes.Soft(foot, 16); dc.DrawGeometry(Look.Get("Paper"), null, shape); dc.DrawGeometry(Side, null, shape);
            var top = foot; top.Offset(0, -up); dc.DrawGeometry(Look.Get("Paper"), null, Shapes.Soft(top, 16)); if (Look.Dark || Look.HighContrast) Mini.Edge(dc, top, 16, dpi, "Rim"); var t = Look.Text(keys[i], 18, Look.Get("Ink"), dpi, true); dc.DrawText(t, new Point(top.X + (w - t.Width) / 2, top.Y + (top.Height - t.Height) / 2)); at += w + Gap;
        }
    }
    static readonly Brush Side = MakeSide(); static Brush MakeSide() { var b = new SolidColorBrush(Color.FromArgb(30, 11, 18, 32)); b.Freeze(); return b; }
}
