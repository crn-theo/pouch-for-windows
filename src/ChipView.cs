using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>Draws the chip: a pocket with the latest picture or file sticking out of it, and a name for a moment when something new arrives.</summary>
sealed class ChipView
{
    /// <summary>The place it takes at rest, and the capsule that says a name.</summary>
    public const double Rest = 56; const double Tall = 40, MostName = 176, LeastName = 44;

    // The pocket, in a box of 28 by 25: its back, then what sticks out of it, then its front, whose mouth curves down.
    static Geometry Shape(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
    internal static readonly Geometry Back = Shape("M4,0.5 H24 A4,4 0 0 1 28,4.5 V15 A10,10 0 0 1 18,25 H10 A10,10 0 0 1 0,15 V4.5 A4,4 0 0 1 4,0.5 Z"), Front = Shape("M0,7.4 C0,5.3 1.7,4 3.6,4.7 C10,7.9 18,7.9 24.4,4.7 C26.3,4 28,5.3 28,7.4 V15 A10,10 0 0 1 18,25 H10 A10,10 0 0 1 0,15 Z"), Mouth = Shape("M1.2,6.6 C1.6,5.5 2.6,5.2 3.6,5.7 C10,8.9 18,8.9 24.4,5.7 C25.4,5.2 26.4,5.5 26.8,6.6");
    /// <summary>The size of what sticks out, and how far above the middle of the taskbar it is: what comes out of the pocket starts there.</summary>
    public const double PaperWide = 22, PaperUp = 10; const double PaperHigh = 19;

    /// <summary>The instant that is being drawn, when it is not now.</summary>
    static long? instant; static long Now => instant ?? Stopwatch.GetTimestamp();

    /// <summary>A value on its way to another one.</summary>
    sealed class Glide
    {
        double from, to; long start; double ms = 1; bool springy;
        double Part => Math.Min(1, (Now - start) * 1000.0 / Stopwatch.Frequency / ms);
        public double Value { get { var t = Part - 1; return from + (to - from) * (springy ? 1 + 2.4 * t * t * t + 1.4 * t * t : 1 + t * t * t); } }
        public bool Moving => Part < 1 && from != to;
        public double Target => to;
        public void Go(double target, double duration) { if (to == target) return; from = Value; to = target; start = Now; ms = Look.Animate ? duration : 0.001; springy = false; }
        public void Jump(double at, double target, double duration) { from = at; to = target; start = Now; ms = Look.Animate ? duration : 0.001; springy = true; }
    }

    readonly Action<Pixels, int> show; readonly Action<Pixels[], int> play;
    /// <summary>How many of the pictures given to "play" are meant for one second.</summary>
    public const int Pace = 60;
    readonly Glide name = new(), over = new(), take = new(), away = new(), fall = new(), pop = new();
    readonly DispatcherTimer hold = new();
    Item item; string text = "";
    bool hovered, open, carried, paused, ticking;
    int height = 48, dpi = 96, room = int.MaxValue;

    /// <summary>"show" gets each new picture and the width of the chip at rest, in pixels. "play" gets all the pictures of a movement at once.</summary>
    public ChipView(Action<Pixels, int> show, Action<Pixels[], int> play = null)
    {
        this.show = show; this.play = play; pop.Jump(1, 1, 1);
        hold.Tick += (_, _) => { hold.Stop(); if (hovered) { hold.Start(); return; } name.Go(0, 240); Run(); };
    }

    /// <summary>False where it is only a picture of itself.</summary>
    public bool Catches = true;
    public void SetHost(int px, int dots) { height = px; dpi = dots; Draw(); }
    /// <summary>How wide it may grow before it touches a neighbour, in pixels.</summary>
    public void SetRoom(int px) { if (room == px) return; room = px; if (text.Length > 0) Draw(); }
    public void Hover(bool on) { hovered = on; over.Go(on ? 1 : 0, 150); Run(); }
    /// <summary>The panel is open: everything is out of the pocket.</summary>
    public void SetOpen(bool on) { open = on; Empty(); }
    /// <summary>The latest is out, on a card or under the pointer.</summary>
    public void SetOut(bool on) { carried = on; Empty(); }
    // What a card shows is not in the pocket at the same time.
    void Empty() { var on = open || carried; if ((away.Target > 0.5) == on) return; if (on) away.Go(1, carried ? 1 : 110); else Land(); Run(); }
    /// <summary>Files are held over it: it opens wider, and what is in it makes room.</summary>
    public void SetDropping(bool on) { take.Go(on ? 1 : 0, 160); Run(); }
    public void SetPaused(bool on) { paused = on; Draw(); }
    void Land() { away.Go(0, 1); fall.Jump(1, 0, 380); pop.Jump(0.9, 1, 420); }

    /// <summary>Changes the picture. "landing" lets it fall into the pocket.</summary>
    public void SetItem(Item i, bool landing = false)
    {
        if (item != null) System.ComponentModel.PropertyChangedEventManager.RemoveHandler(item, OnItem, "");
        // What is new is in the pocket, even while the one before is still out.
        if (i != item) carried = false; item = i;
        if (i != null) { System.ComponentModel.PropertyChangedEventManager.AddHandler(i, OnItem, ""); i.NeedThumb(); }
        if (!open && !carried) if (landing) Land(); else away.Go(0, 1);
        Run();
    }
    void OnItem(object s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(Item.Thumb) or nameof(Item.HasPicture)) Draw(); }

    double NameRoom => Math.Min(MostName, room == int.MaxValue ? MostName : room / (dpi / 96.0) - Rest - 28);

    /// <summary>Opens to the left to say something, then closes by itself. Where there is no room for words it only nods, and says so by returning false.</summary>
    public bool Say(string words, double seconds)
    {
        if (NameRoom < LeastName) { pop.Jump(0.8, 1, 360); Run(); return false; }
        text = words; name.Go(1, 300); hold.Stop(); hold.Interval = TimeSpan.FromSeconds(seconds); hold.Start(); Run(); return true;
    }

    void Run()
    {
        Draw(); if (ticking || play != null) return;
        ticking = true; CompositionTarget.Rendering += Frame;
    }

    void Frame(object s, EventArgs e)
    {
        Draw(); if (Moving) return;
        CompositionTarget.Rendering -= Frame; ticking = false;
        if (name.Target == 0) text = "";
        Draw();
    }

    bool Moving => name.Moving || over.Moving || take.Moving || away.Moving || fall.Moving || pop.Moving;

    void Draw()
    {
        var rest = (int)Math.Ceiling(Rest * dpi / 96.0); if (play == null) { show(Pixels.From(Render()), rest); return; }
        if (name.Target == 0 && !name.Moving) text = ""; if (!Moving) { show(Pixels.From(Render()), rest); return; }
        // The whole movement is drawn now and played by the chip itself: whatever keeps this thread busy meanwhile cannot make the pocket stumble.
        var reel = new System.Collections.Generic.List<Pixels>(); var said = text;
        try { instant = Now; while (Moving && reel.Count < 2 * Pace) { reel.Add(Pixels.From(Render())); instant += Stopwatch.Frequency / Pace; } if (name.Target == 0) text = ""; reel.Add(Pixels.From(Render())); }
        finally { instant = null; text = said; }
        play(reel.ToArray(), rest);
    }

    public BitmapSource Render()
    {
        double s = dpi / 96.0, high = height / s, n = Math.Max(0, name.Value), y = (high - Tall) / 2, wide = 0; var ink = Look.Get("Ink"); FormattedText label = null;
        if (text.Length > 0 && NameRoom >= LeastName) { label = Look.Text(Names.Fit(text, t => Look.Text(t, 13, ink, s, true).Width, NameRoom), 13, ink, s, true); wide = Math.Ceiling(label.Width) + 22; }
        // The window keeps its full width while the name slides, so nothing around it moves.
        double full = Rest + wide, seen = Rest + wide * n, left = full - seen; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            // Alpha 1 is invisible, yet enough for Windows to send us the mouse.
            if (Catches) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(2, 128, 128, 128)), null, new Rect(left, 0, seen, high));
            if (label != null && n > 0.02)
            {
                var back = new Rect(left + 1, y + 1, seen - 2, Tall - 2); dc.PushOpacity(Math.Min(1, n * 1.6)); Shade.Draw(dc, back, 14, "print", s); dc.DrawGeometry(Look.Get("Paper"), null, Shapes.Soft(back, 14)); if (Look.Dark || Look.HighContrast) Mini.Edge(dc, back, 14, s, "Rim"); dc.Pop();
                dc.PushClip(new RectangleGeometry(new Rect(left + 8, 0, Math.Max(0, wide * n), high))); dc.PushOpacity(Math.Min(1, n * n * 1.1)); dc.DrawText(label, new Point(Math.Round((left + 17) * s) / s, Math.Round((high - label.Height) / 2 * s) / s)); dc.Pop(); dc.Pop();
            }
            // On a taskbar lower than usual, everything is a little smaller, by whole pixels so that its sides stay sharp.
            var fit = high >= 46 ? 1 : Math.Floor(14 * high / 46 * s) / (14 * s); dc.PushTransform(new MatrixTransform(fit, 0, 0, fit, full - Rest / 2 - 14 * fit, Math.Round((high / 2 - 9.5 * fit) * s) / s)); Pocket(dc, s, ink); dc.Pop();
        }
        var bmp = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(full * s)), Math.Max(1, height), dpi, dpi, PixelFormats.Pbgra32); bmp.Render(v); return bmp;
    }

    void Pocket(DrawingContext dc, double s, Brush ink)
    {
        // It grows to take what is dropped on it, and nods when something lands in it.
        var k = pop.Value * (1 + 0.12 * take.Value + 0.04 * over.Value); dc.PushTransform(new ScaleTransform(k, k, 14, 22)); if (paused) dc.PushOpacity(0.55);
        dc.DrawGeometry(Look.Get("PocketBack"), null, Back); var seen = 1 - Math.Max(0, Math.Min(1, away.Value));
        if (item != null && seen > 0.01 && !(item.IsImage && item.Thumb == null))
        {
            // Under the pointer it comes up a little, ready to be pulled out.
            var up = 8 + 3 * over.Value - 8 * take.Value + 17 * fall.Value + 9 * (1 - seen); dc.PushOpacity(seen); dc.PushTransform(new RotateTransform(-5 * over.Value, 14, 12));
            if (item.HasPicture && item.Thumb is BitmapSource pic)
            {
                var r = new Rect(14 - PaperWide / 2, -up, PaperWide, PaperHigh); var soft = r; soft.Inflate(0.8, 0.8); dc.DrawRoundedRectangle(Shadow, null, soft, 4.6, 4.6); dc.DrawRoundedRectangle(Brushes.White, null, r, 3.8, 3.8); r.Inflate(-1.1, -1.1); Mini.Picture(dc, pic, item.Focus, r, 2.8, s, edge: false);
            }
            else { var kind = FileIcons.Kind(item); const double High = 22.5; FileIcons.Draw(dc, kind, new Point(14 - FileIcons.Width(kind, High) / 2, -up - (item.IsFolder ? -2 : 0)), High, peeking: true); }
            dc.Pop(); dc.Pop();
        }
        // The front throws a little shade on what it holds, and its hem catches the light.
        dc.PushTransform(new TranslateTransform(0, -0.9)); dc.DrawGeometry(Shadow, null, Front); dc.Pop(); dc.DrawGeometry(Look.Get("PocketFront"), null, Front); if (!Look.HighContrast) dc.DrawGeometry(null, Hem, Mouth);
        if (paused) { dc.Pop(); var c = new Point(22, 19); dc.DrawEllipse(ink, new Pen(Look.Get("Paper"), 1.6), c, 6.5, 6.5); foreach (var x in new[] { -2.4, 0.9 }) dc.DrawRoundedRectangle(Look.Get("OnInk"), null, new Rect(c.X + x, c.Y - 2.25, 1.5, 4.5), 0.7, 0.7); }
        dc.Pop();
    }
    static Brush Tint(byte a, byte grey) { var b = new SolidColorBrush(Color.FromArgb(a, grey, grey, grey)); b.Freeze(); return b; }
    static readonly Brush Shadow = Tint(46, 0); internal static readonly Pen Hem = MakeHem(); static Pen MakeHem() { var p = new Pen(Tint(46, 255), 0.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
}
