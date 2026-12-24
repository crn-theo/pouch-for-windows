using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>Photographs the real screens of the app with sample files, without showing anything: PouchTests.exe snap samples out scale dark|light</summary>
static class Snap_
{
    static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }

    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew(); static int taken;
    static BitmapSource Shoot(FrameworkElement e, double w, double h, double k, int wait = 420)
    {
        VisualTreeHelper.SetRootDpi(e, new DpiScale(k, k)); Console.WriteLine($"{Clock.Elapsed.TotalSeconds:0.0} s  picture {++taken}, {w:0} x {h:0}");
        e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout(); Pump(wait); e.UpdateLayout();
        var b = new RenderTargetBitmap((int)(w * k), (int)(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32); b.Render(e); return b;
    }

    static void Save(BitmapSource s, string file) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(s)); using var f = File.Create(file); e.Save(f); }

    public static int Run(string samples, string outDir, double k, bool dark)
    {
        Directory.CreateDirectory(outDir); var tone = dark ? "dark" : "light"; var tmp = Path.Combine(Path.GetTempPath(), "pouch-tests", "snap-" + tone); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
        var now = DateTime.UtcNow; var list = new List<(string, ItemKind, DateTime)>();
        void Add(string from, string name, ItemKind kind, double minutes, int size = 0) { var p = Path.Combine(tmp, name); if (from != null) File.Copy(Path.Combine(samples, from), p); else File.WriteAllBytes(p, new byte[size]); list.Add((p, kind, now.AddMinutes(-minutes))); }
        Add("terminal.png", "shot-1.png", ItemKind.Screenshot, 0.1); Add("site.png", "shot-2.png", ItemKind.Screenshot, 15); Add("bill.pdf", "electricity-bill.pdf", ItemKind.File, 31, 291000); Add("photo.jpg", "holiday-photo.jpg", ItemKind.File, 44); Add("chart.png", "shot-3.png", ItemKind.Screenshot, 162);
        Add(null, "project-v2.zip", ItemKind.File, 170, 13000000); Add("chat.png", "shot-4.png", ItemKind.Screenshot, 200); Add("banner.png", "shot-5.png", ItemKind.Screenshot, 260); Add("lease.pdf", "signed-lease-agreement-final-version.pdf", ItemKind.File, 1500, 1150000); Add(null, "budget 2027.xlsx", ItemKind.File, 1700, 48000); Add(null, "script.py", ItemKind.File, 3000, 900);
        Pictures.MiniSize = (int)(190 * k); var app = Program.MakeApp(dark); if (Environment.GetEnvironmentVariable("POUCH_CONTRAST") != null) Look.Apply(app.Resources, dark, true); var core = new Core(Path.Combine(tmp, "data")); core.Settings.FirstRun = false; core.Store.Add(list, false); foreach (var i in core.Store.Items) i.NeedThumb(); for (var n = 0; n < 60 && core.Store.Items.Any(x => x.IsImage && x.Thumb == null); n++) Pump(40);
        var it = core.Store.Items; Item N(string s) => it.First(i => i.FileName.StartsWith(s)); var shots = new Dictionary<string, BitmapSource>(); var only = Environment.GetEnvironmentVariable("POUCH_ONLY")?.Split(','); void Take(string name, Func<BitmapSource> shoot) { if (only == null || only.Contains(name)) shots[name] = shoot(); }

        BitmapSource Panel(Action<PanelWindow, FrameworkElement> act, int wait = 260)
        {
            var w = new PanelWindow(core); var v = (FrameworkElement)w.Content; w.Content = null; v.Margin = new Thickness(56, 44, 56, 60); v.VerticalAlignment = VerticalAlignment.Top; act(w, v); v.Measure(new Size(532, 900)); v.Arrange(new Rect(0, 0, 532, 900)); v.UpdateLayout(); Pump(60); act(w, v);
            var h = v.Height + 104; return Shoot(v, 532, h, k, wait);
        }
        Take("panel", () => Panel((_, _) => { })); Take("over", () => Panel((w, _) => w.Wall.Point(N("holiday"), false), 260)); Take("over-site", () => Panel((w, _) => w.Wall.Point(N("shot-2"), false))); Take("over-chart", () => Panel((w, _) => w.Wall.Point(N("shot-3"), false))); Take("over-dark", () => Panel((w, _) => w.Wall.Point(N("shot-1"), false))); Take("over-file", () => Panel((w, _) => w.Wall.Point(N("signed"), false)));
        // PDF files, as the newest and as the others.
        BitmapSource Pdfs(string first, Action<PanelWindow, Store> act = null)
        {
            var mine = new Core(Path.Combine(tmp, "pdf " + first)); mine.Settings.FirstRun = false; var files = new List<(string, ItemKind, DateTime)>(); double ago = 2; void Put(string from, string name) { var p = Path.Combine(tmp, "pdf " + name); File.Copy(Path.Combine(samples, from), p, true); files.Add((p, ItemKind.File, now.AddMinutes(-ago))); ago = ago * 3 + 4; }
            foreach (var (from, name) in new[] { ("bill.pdf", "electricity-bill.pdf"), ("deck.pdf", "Spring plan.pdf"), ("lease.pdf", "signed-lease-agreement-final-version.pdf"), ("photo.jpg", "photo.jpg") }.OrderByDescending(x => x.Item2.StartsWith(first))) Put(from, name);
            mine.Store.Add(files, false); foreach (var i in mine.Store.Items) { i.NeedThumb(); i.NeedPage(); } for (var n = 0; n < 200 && mine.Store.Items.Any(i => i.Extension == "pdf" && i.Page == null); n++) Pump(20); var was = core; core = mine; try { return Panel((w, _) => act?.Invoke(w, mine.Store)); } finally { core = was; }
        }
        Take("pdf-over", () => Pdfs("electricity", (w, s) => w.Wall.Point(s.Items[0], false))); Take("pdf-wide-over", () => Pdfs("Spring", (w, s) => w.Wall.Point(s.Items[0], false))); Take("pdf-picked", () => Pdfs("electricity", (w, s) => { if (w.Wall.Picked.Count == 0) w.Wall.Toggle(s.Items[0]); })); Take("pdf", () => Pdfs("electricity")); Take("pdf-wide", () => Pdfs("Spring")); Take("pdf-long", () => Pdfs("signed", (w, s) => w.Wall.Point(s.Items.First(i => i.FileName.Contains("electricity")), false)));
        // A pouch without a single screenshot, which is what many people have.
        Take("files", () =>
        {
            var mine = new Core(Path.Combine(tmp, "files")); mine.Settings.FirstRun = false; var files = new List<(string, ItemKind, DateTime)>(); void Put(string name, double minutes, int size = 24000, string from = null) { var p = Path.Combine(tmp, name); if (from != null) File.Copy(Path.Combine(samples, from), p, true); else File.WriteAllBytes(p, new byte[size]); files.Add((p, ItemKind.File, now.AddMinutes(-minutes))); }
            Put("2026-12-23 - Offer for the harbour V1 (draft).html", 6, from: "docs/offer.html"); Put("Untitled 1_2026-12-23-1407.csv", 57, from: "docs/table.csv"); Put("2026-12-23 - prompt.md", 59, from: "docs/prompt.md"); Put("2026-12-23 - A quiet morning.html", 342, from: "docs/quiet.html"); Put("photo-2.jpg", 700, from: "photo.jpg"); Put("atlas-animation.zip", 1390, from: "docs/atlas.zip"); Put("export.json", 1400, from: "docs/export.json");
            Put("2026-12-22 - Step 3 - panel.html", 1430, from: "docs/panel.html"); Put("signed-lease-final-version.pdf", 1450); Put("2026-12-22 - Step 3 readable - proposals.html", 1480, from: "docs/proposals.html"); Put("notes from town.txt", 1520, from: "docs/notes.txt"); Put("Letter to the landlord.docx", 1540); Put("budget 2027.xlsx", 1600); Put("setup.exe", 1700, 52000000); Put("interview.mp3", 2900); Put("Plan for spring.pptx", 3000); Put("atlas.zip", 3100, 13000000); Put("logo", 3200); Put("wordmark.svg", 3300);
            Directory.CreateDirectory(Path.Combine(tmp, "Winter shoot")); files.Add((Path.Combine(tmp, "Winter shoot"), ItemKind.Drop, now.AddMinutes(-3400))); mine.Store.Add(files, false); foreach (var i in mine.Store.Items) i.NeedThumb(); Pump(500); var one = Environment.GetEnvironmentVariable("POUCH_OVER"); var was = core; core = mine; try { return Panel((w, _) => { if (one != null) w.Wall.Point(mine.Store.Items.First(i => i.FileName.Contains(one)), false); }); } finally { core = was; }
        });
        var once = false; Take("many", () => Panel((w, _) => { if (w.Wall.Picked.Count == 0) foreach (var n in new[] { "electricity", "holiday", "shot-3" }) w.Wall.Toggle(N(n)); once = true; }));
        Take("inside", () => Panel((w, v) => { foreach (var i in core.Store.Items) i.Says(""); core.Store.Latest.Says("fix the bug on the cart page\nReading src/cart.ts\nEdited src/cart.ts (+12 -4)\n14 tests passed, 0 failed"); ((TextBox)v.FindName("Query")).Text = "tests passed"; }, 400)); Take("dated", () => Panel((w, v) => { ((System.Windows.Controls.Primitives.ToggleButton)v.FindName("Shots")).IsChecked = true; ((TextBox)v.FindName("Query")).Text = "shot"; }, 200));
        Take("search", () => Panel((w, v) => ((TextBox)v.FindName("Query")).Text = "pdf")); Take("none", () => Panel((w, v) => ((TextBox)v.FindName("Query")).Text = "ticket")); void Stamped(PanelWindow w, string on) { if (w.Wall.TileOf(N(on)) == null) return; w.Wall.Point(N(on), false); w.GetType().GetMethod("Stamp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, on == "electricity" ? new object[] { true, "Path copied", N(on).Path } : new object[] { true, "Copied", "Ready to paste" }); }
        Take("copied", () => Panel((w, _) => Stamped(w, "shot-2"), 500)); Take("copied-file", () => Panel((w, _) => Stamped(w, "electricity"), 500));
        Take("rest-file", () => Panel((w, _) => { if (core.Store.Latest.FileName != "script.py") { var x = N("script"); core.Store.Remove(new[] { x }); core.Store.Add(new[] { (x.Path, ItemKind.File, DateTime.UtcNow) }, false); w.GetType().GetMethod("Refresh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, new object[] { true }); } }));
        // The setup page, each step as it stands once everything has come to rest.
        BitmapSource Setup(int step, double w = 1920, double h = 1152, Action<SetupChoices> with = null, Action<SetupPage> act = null) { var c = new SetupChoices(new Settings(), true); with?.Invoke(c); Look.Still = true; try { var p = new SetupPage(c, () => null, _ => true, false, true, false); p.Turn(step); act?.Invoke(p); return Shoot(p, w, h, k, 60); } finally { Look.Still = false; } }
        Take("setup-1", () => Setup(0)); Take("setup-2", () => Setup(1)); Take("setup-3", () => Setup(2)); Take("setup-3-long", () => Setup(2, with: c => c.Hotkey = "Win+Ctrl+Shift+PageDown", act: p => typeof(SetupPage).GetMethod("StopListening", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(p, new object[] { "Other programs need this one", true }))); Take("setup-1-folder", () => Setup(0, with: c => { c.Files = false; c.Folders.AddRange(new[] { @"D:\Scans", @"D:\Notes", @"C:\Work\Photographs of the harbour building site" }); })); Take("setup-1-all", () => Setup(0, with: c => c.Folders.AddRange(new[] { @"D:\Harbour\Images", @"D:\Garden\Images" }))); Take("setup-1-none", () => Setup(0, with: c => c.Shots = c.Files = false));
        Take("setup-2-none", () => Setup(1, with: c => c.Show = false)); Take("setup-small", () => Setup(0, 1280, 672)); Take("setup-wide", () => Setup(0, 2560, 1392)); foreach (var (w, h) in new[] { (1366, 728), (1024, 728), (1280, 672) }) for (var n = 0; n < 3; n++) { var step = n; Take($"setup-{w}-{n + 1}", () => Setup(step, w, h)); }

        BitmapSource Set(bool more, string open, string listening = null, string note = null) { var w = new SettingsWindow(core); void Say(string field, string t) => w.GetType().GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(w, t); Say("listening", listening); Say("note", note); w.Turn(more); if (open != null) w.Fold(open); var v = (FrameworkElement)w.Content; w.Content = null; v.Margin = new Thickness(56, 44, 56, 60); v.VerticalAlignment = VerticalAlignment.Top; v.Measure(new Size(532, 1200)); return Shoot(v, 532, v.DesiredSize.Height, k); }
        // The same whatever this computer says of its own notifications.
        Notice.Read = (_, _) => 0; Take("settings-announced", () => { var was = Notice.Read; Notice.Read = (_, _) => null; try { return Set(false, null); } finally { Notice.Read = was; } });
        Take("settings", () => Set(false, null)); Take("settings-open", () => Set(false, "where")); Take("settings-more", () => Set(true, null));
        Take("settings-hover", () => Set(false, "hover")); Take("settings-stay", () => Set(false, "stay")); Take("settings-path", () => Set(true, "path")); Take("settings-keys", () => Set(false, null, "Win Alt …", "Esc to cancel, Backspace for none")); Take("settings-taken", () => Set(false, null, null, "Win+Alt+K is already taken"));
        // Folders with names nobody would choose, and one preview only.
        Take("settings-long", () => { var s = core.Settings; var was = (s.ScreenshotFolder, s.ExtraFolders, s.FloatFiles); s.ScreenshotFolder = @"C:\Work\2026\Clients\Harbour and sons\Photographs of the building site\Screenshots of the last visit"; s.ExtraFolders = @"D:\Archive\A folder whose name goes on and on until there is no room left for anything else at all|E:\Scans"; s.FloatFiles = false; try { return Set(true, null); } finally { (s.ScreenshotFolder, s.ExtraFolders, s.FloatFiles) = was; } });

        BitmapSource Float(IReadOnlyList<Item> items, bool hover, string done = null)
        {
            var w = new FloatWindow(core, items, items.Count == 1 && items[0].IsImage ? Pictures.Whole(items[0].Path) : null); var v = (Canvas)w.Content; w.Content = null; var c = (Grid)v.FindName("Card"); Canvas.SetLeft(c, 64); Canvas.SetTop(c, 64);
            if (hover) w.Hover(true); if (done != null) w.Done(done, true); return Shoot(v, 384, c.Height + 170, k, 300);
        }
        Take("float", () => Float(new[] { N("shot-2") }, false)); Take("float-hover", () => Float(new[] { N("shot-2") }, true)); Take("float-done", () => Float(new[] { N("shot-1") }, true, "Path copied")); Take("float-tall", () => Float(new[] { N("shot-4") }, false)); Take("float-wide", () => Float(new[] { N("shot-5") }, true));
        foreach (var n in new[] { "electricity", "signed" }) N(n).NeedPage(); for (var n = 0; n < 200 && N("signed").Page == null; n++) Pump(20); Take("float-file", () => Float(new[] { N("electricity") }, false)); Take("float-file-hover", () => Float(new[] { N("signed") }, true)); var two = new Item(Path.Combine(tmp, "2026-12-23 - Offer for the harbour, second version.docx"), ItemKind.File, now); Take("float-two", () => Float(new[] { two }, false)); Take("float-two-hover", () => Float(new[] { two }, true)); Take("float-zip-hover", () => Float(new[] { N("project") }, true)); Take("float-shots", () => Float(new[] { N("shot-1"), N("shot-2"), N("shot-3") }, false)); Take("float-shots-hover", () => Float(new[] { N("shot-2"), N("shot-1") }, true)); Take("float-many", () => Float(new[] { N("holiday"), N("electricity"), N("project") }, false)); Take("float-many-hover", () => Float(new[] { N("holiday"), N("electricity"), N("project") }, true));

        // A picture that is being marked, on a screen of 1240 by 860: the boxes in fractions of it.
        BitmapSource Mark(string name, string said, params Rect[] boxes)
        {
            var i = N(name); var whole = Pictures.Whole(i.Path); double W = whole.PixelWidth, H = whole.PixelHeight; var w = new MarkWindow(core, i); var v = (FrameworkElement)w.Content; w.Content = null; var screen = new Native.RECT(0, 0, (int)(1240 * k), (int)(860 * k));
            w.Lay(new Size(W, H), new Home(default, new Native.MONITORINFO { Monitor = screen, Work = screen }, k)); w.Fill(Marks.Fit(whole, w.Picture.Width, w.Picture.Height)); foreach (var b in boxes) ((List<Rect>)w.All).Add(Marks.Box(new(b.X * W, b.Y * H), new(b.Right * W, b.Bottom * H), new(W, H)));
            if (boxes.Length > 0) ((Button)v.FindName("Undo")).Visibility = Visibility.Visible; if (said != null) w.Say(said, @"C:\Users\Ada\Pouch\" + Path.GetFileNameWithoutExtension(name) + "-marked.png", said != "Saving…"); return Shoot(v, v.Width + 112, v.Height + 112, k, 400);
        }
        Rect a1 = new(0.03, 0.36, 0.16, 0.09), a2 = new(0.62, 0.12, 0.35, 0.4), a3 = new(0, 0, 0.2, 0.09); Take("mark", () => Mark("shot-2", null)); Take("mark-one", () => Mark("shot-2", "Copied", a1)); Take("mark-two", () => Mark("shot-2", "Copied", a1, a2)); Take("mark-dark", () => Mark("shot-1", "Path copied", a1, a2, a3)); Take("mark-small", () => Mark("shot-5", "Saving…", new Rect(0.05, 0.2, 0.1, 0.5))); Take("mark-tall", () => Mark("shot-4", "Copied", new Rect(0.1, 0.1, 0.5, 0.1), new Rect(0.1, 0.5, 0.5, 0.1)));

        var chips = new StackPanel(); BitmapSource Chip(Action<ChipView> act, int dpi = 96) { var c = new ChipView((_, _) => { }); c.SetHost(48 * dpi / 96, dpi); act(c); Pump(380); return c.Render(); }
        foreach (var (what, bmp) in new[] { ("at rest", Chip(c => c.SetItem(N("shot-2")))), ("dark picture", Chip(c => c.SetItem(N("shot-1")))), ("pointer over", Chip(c => { c.SetItem(N("shot-1")); c.Hover(true); })), ("a file", Chip(c => c.SetItem(N("electricity")))), ("new file", Chip(c => { c.SetItem(N("electricity")); c.Say("electricity-bill", 30); })), ("long name", Chip(c => { c.SetItem(N("signed")); c.Say(Names.Bare(N("signed")), 30); })), ("open", Chip(c => { c.SetItem(N("shot-2")); c.SetOpen(true); })), ("empty", Chip(c => c.SetItem(null))), ("paused", Chip(c => { c.SetItem(N("shot-2")); c.SetPaused(true); })), ("150%", Chip(c => { c.SetItem(N("shot-2")); c.Say("Screenshot 14:02", 30); }, 144)) })
        {
            var bar = new Grid { Width = 380, Height = 48, Margin = new Thickness(0, 0, 0, 6), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? "#1C1D24" : "#EEF1F6")) }; var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; row.Children.Add(new Image { Source = bmp, Height = 48, Stretch = Stretch.Uniform }); row.Children.Add(new TextBlock { Text = "25%   65%   14:02", FontSize = 12, Foreground = Look.Get("Ink"), Margin = new Thickness(8, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }); bar.Children.Add(row);
            bar.Children.Add(new TextBlock { Text = what, FontSize = 11, Foreground = Look.Get("Ink"), Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 }); chips.Children.Add(bar);
        }
        if (only != null && only.Contains("chips")) { var strip = new WrapPanel { Width = 1200, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? "#202020" : "#EFF0F2")) }; void Put(Action<ChipView> act, int dpi = 96, int high = 48) => strip.Children.Add(new Image { Source = Chip(act, dpi), Height = high, Stretch = Stretch.Uniform, Margin = new Thickness(3, 0, 3, 0) });
            foreach (var d in new[] { 96, 288 }) { foreach (var i in it) Put(c => c.SetItem(i), d); foreach (var n in new[] { "shot-2", "electricity" }) foreach (var act in new Action<ChipView>[] { c => c.Hover(true), c => c.SetDropping(true), c => c.SetOpen(true), c => c.SetPaused(true), c => c.Say("Path copied", 30) }) Put(c => { c.SetItem(N(n)); act(c); }, d); Put(c => c.SetItem(null), d); } foreach (var n in new[] { "shot-2", "electricity" }) foreach (var over in new[] { false, true }) Put(c => { c.SetHost(40, 96); c.SetItem(N(n)); c.Hover(over); }, high: 40); Put(c => { c.SetHost(40, 96); c.SetItem(N("shot-1")); c.Say("Path copied", 30); }, high: 40);
            Take("chips", () => Shoot(strip, 1200, 240, k, 50)); }
        BitmapSource Menu(Item[] of, bool keys) { void No() { } var m = Menus.Of(core, of, keys, No, _ => { }, No, No, No, _ => { }, No, No, No); m.Measure(new Size(400, 700)); return Shoot(m, 320, m.DesiredSize.Height, k); }
        Take("menu-many", () => Menu(new[] { N("shot-2"), N("electricity") }, false)); Take("menu-zip", () => Menu(new[] { N("project") }, true)); Take("menu", () => Menu(new[] { N("shot-2") }, true));
        var loupe = Look.Load<FrameworkElement>(Embedded.LoupeView); loupe.Margin = new Thickness(56); ((Plate)loupe.FindName("Shot")).Fill = new ImageBrush(Pictures.Whole(N("shot-2").Path)) { Stretch = Stretch.UniformToFill }; ((TextBlock)loupe.FindName("Caption")).Text = "Screenshot 13:47"; ((TextBlock)loupe.FindName("Size")).Text = "1440 × 900"; Take("loupe", () => Shoot(loupe, 580, 440, k));
        foreach (var doc in Directory.Exists(Path.Combine(samples, "docs")) ? Directory.GetFiles(Path.Combine(samples, "docs")) : new string[0]) Take("page-" + Path.GetFileName(doc), () =>
        {
            var page = Look.Load<FrameworkElement>(Embedded.LoupeView); page.Margin = new Thickness(56);
            if (doc.EndsWith(".pdf") && Scribe.FirstPage(doc, (int)(438 * k)) is { } first)
            {
                var a = (double)first.Page.PixelWidth / first.Page.PixelHeight; double w = Math.Min(620, 620 * a), h = w / a; ((Plate)page.FindName("Shot")).Fill = new ImageBrush(first.Page) { Stretch = Stretch.Fill }; ((TextBlock)page.FindName("Caption")).Text = Path.GetFileName(doc); ((TextBlock)page.FindName("Size")).Text = first.Of == 1 ? "1 page" : first.Of + " pages"; return Shoot(page, w + 128, h + 158, k, 60);
            }
            var read = Reader.Read(doc); var wide = read == null ? 280 : 400; var (drawn, high) = Pages.Whole(read, Path.GetExtension(doc).TrimStart('.'), wide, 500, k); ((Plate)page.FindName("Shot")).Fill = new DrawingBrush(drawn) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, wide, high) };
            ((TextBlock)page.FindName("Caption")).Text = Path.GetFileName(doc); ((TextBlock)page.FindName("Size")).Text = Text.Size(new FileInfo(doc).Length); return Shoot(page, wide + 128, high + 158, k, 60);
        });
        var dragged = DragPicture.Of(new[] { N("holiday"), N("electricity"), N("shot-2") }, 1.5); var db = BitmapSource.Create(dragged.W, dragged.H, 144, 144, PixelFormats.Pbgra32, null, dragged.Data, dragged.W * 4);

        foreach (var n in shots.Keys) { var solo = new Grid { Background = new ImageBrush(new BitmapImage(new Uri(Path.Combine(samples, dark ? "dark.png" : "light.png")))) { Stretch = Stretch.UniformToFill }, Width = shots[n].Width, Height = shots[n].Height }; solo.Children.Add(new Image { Source = shots[n] }); Save(Shoot(solo, shots[n].Width, shots[n].Height, k, 5), Path.Combine(outDir, n + "-" + tone + ".png")); }
        var alone = Path.Combine(outDir, "alone"); Directory.CreateDirectory(alone); foreach (var n in shots.Keys) Save(shots[n], Path.Combine(alone, n + "-" + tone + ".png"));
        if (only != null) { Console.WriteLine("ok"); return 0; }
        foreach (var (n, bmp) in new[] { ("chip", Chip(c => c.SetItem(N("shot-1")), (int)(96 * k))), ("chip-open", Chip(c => { c.SetItem(N("shot-1")); c.SetOpen(true); }, (int)(96 * k))), ("chip-name", Chip(c => { c.SetItem(N("electricity")); c.Say("electricity-bill", 30); }, (int)(96 * k))) }) Save(bmp, Path.Combine(alone, n + "-" + tone + ".png"));
        Image Pic(string n) => new() { Source = shots[n], Width = shots[n].Width, Height = shots[n].Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, -30) };
        StackPanel Col(params string[] names) { var p = new StackPanel(); foreach (var n in names) p.Children.Add(Pic(n)); return p; }
        var one = new StackPanel { Margin = new Thickness(20) }; one.Children.Add(chips); foreach (var (l, r) in new[] { ("float", "float-hover"), ("float-done", "float-wide"), ("float-tall", "float-file"), ("float-file-hover", "float-many"), ("float-many-hover", null) }) { var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, -20) }; row.Children.Add(Pic(l)); if (r != null) row.Children.Add(Pic(r)); one.Children.Add(row); } one.Children.Add(new Image { Source = db, Width = db.Width, HorizontalAlignment = HorizontalAlignment.Left });
        var board = new StackPanel { Orientation = Orientation.Horizontal, Background = new ImageBrush(new BitmapImage(new Uri(Path.Combine(samples, dark ? "dark.png" : "light.png")))) { Stretch = Stretch.UniformToFill } }; foreach (var c in new[] { one, Col("panel", "over", "many"), Col("search", "none", "copied"), Col("settings", "settings-open"), Col("settings-more", "menu", "loupe") }) board.Children.Add(c);
        board.Measure(new Size(9000, 9000)); Save(Shoot(board, board.DesiredSize.Width, board.DesiredSize.Height, k, 50), Path.Combine(outDir, tone + ".png"));
        Console.WriteLine("ok"); return once ? 0 : 1;
    }
}
