using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pouch;

/// <summary>A borderless window that floats above the rest, stays out of Alt+Tab and, unless asked, never takes the focus.</summary>
class Popup : Window
{
    readonly bool takesFocus;
    public IntPtr Handle { get; private set; }

    public Popup(bool takesFocus)
    {
        this.takesFocus = takesFocus;
        Title = "Pouch"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = null; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -10000; UseLayoutRounding = true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        // First of all: whoever listens to SourceInitialized needs it.
        Handle = new WindowInteropHelper(this).Handle; base.OnSourceInitialized(e);
        Native.SetFlag(Handle, Native.GWL_EXSTYLE, Native.WS_EX_TOOLWINDOW | (takesFocus ? 0 : Native.WS_EX_NOACTIVATE), true);
        if (!takesFocus) HwndSource.FromHwnd(Handle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m != Native.WM_MOUSEACTIVATE) return IntPtr.Zero; done = true; return new IntPtr(3); });
    }

    /// <summary>Moves and resizes in real pixels, which is the only unit that means the same thing on every screen.</summary>
    public void Place(Native.RECT r)
    {
        new WindowInteropHelper(this).EnsureHandle(); const uint Flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
        Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Flags);
        // Crossing to a screen with another scaling, Windows resizes the window once more on its own. The second time it has nothing left to adjust.
        if (Native.GetWindowRect(Handle, out var got) && (got.Left != r.Left || got.Top != r.Top || got.Width != r.Width || got.Height != r.Height)) Native.SetWindowPos(Handle, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Flags);
    }

    /// <summary>True while the keyboard is really ours, whatever we asked for.</summary>
    public bool HasFocus => Handle != IntPtr.Zero && Native.GetForegroundWindow() == Handle;

    /// <summary>Lets clicks and drops go through to what is behind.</summary>
    public void SetGhost(bool on) { if (Handle != IntPtr.Zero) Native.SetFlag(Handle, Native.GWL_EXSTYLE, Native.WS_EX_TRANSPARENT, on); }

    /// <summary>Set the POUCH_DEMO variable to photograph or film the app.</summary>
    public static readonly bool Demo = Environment.GetEnvironmentVariable("POUCH_DEMO") != null;

    /// <summary>Keeps this window out of the next screenshot and out of screen sharing.</summary>
    protected void HideFromCaptures() { if (Demo && !Stage.Filmed) return; Private = true; Keep(true); }
    /// <summary>Kept from captures or not, when it is one of the windows that are.</summary>
    public void Keep(bool on) { if (Private) Native.SetWindowDisplayAffinity(Handle, on ? 0x11u : 0); }
    public bool Private { get; private set; }

    /// <summary>
    /// There, alive and painted, but not shown: it waits to be needed, or its picture is on its way somewhere.
    /// Windows paints the picture of a window kept from captures black: meanwhile it is not, and does not need to be. The window that shows the picture is.
    /// </summary>
    public void Cloak(bool on, bool keep = true) { if (keep) Keep(!on); var v = on ? 1 : 0; Native.DwmSetWindowAttribute(Handle, 13, ref v, 4); }

    /// <summary>What was pressed or turned on its picture: it hears of it, and the keyboard comes along as with any other press.</summary>
    public void Pressed(uint m, IntPtr w, IntPtr l) { if (m != Native.WM_MOUSEWHEEL && takesFocus && !HasFocus) Native.SetForegroundWindow(Handle); Native.PostMessageW(Handle, m, w, l); }

    /// <summary>Calls back once what has just been shown is really painted. WPF begins a picture only when the one before is on the screen.</summary>
    protected static void Painted(Action then) { var n = 0; void Look_(object s, EventArgs e) { if (++n < 3) return; CompositionTarget.Rendering -= Look_; then(); } CompositionTarget.Rendering += Look_; }

    public static Native.RECT Px(double x, double y, double w, double h, double scale) => new((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(x + w * scale), (int)Math.Round(y + h * scale));

    /// <summary>Tells a click from a drag on an element, and hands over once the pointer has really moved. Keeps the mouse meanwhile, so a quick flick is not lost.</summary>
    protected static void OnDrag(FrameworkElement e, Func<MouseButtonEventArgs, bool> accept, Action drag, Action<MouseButtonEventArgs> click)
    {
        Point? down = null;
        // Both sides are told: Windows can go on keeping the mouse for a window when WPF believes it is free.
        void Free() { down = null; e.ReleaseMouseCapture(); Native.ReleaseCapture(); }
        e.PreviewMouseLeftButtonDown += (_, a) => { if (InButton(a.OriginalSource) || !accept(a)) return; down = a.GetPosition(e); Mouse.Capture(e, CaptureMode.SubTree); a.Handled = true; };
        e.PreviewMouseMove += (_, a) =>
        {
            if (down == null) return;
            if (a.LeftButton != MouseButtonState.Pressed) { Free(); return; }
            var d = a.GetPosition(e) - down.Value;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            Free(); drag();
        };
        e.PreviewMouseLeftButtonUp += (_, a) => { if (down == null) return; Free(); click(a); };
    }

    public static bool InButton(object o)
    {
        for (var d = o as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.ScrollBar) return true;
        return false;
    }
}

/// <summary>The small pictures that follow the pointer during a drag: up to three, held like prints.</summary>
static class DragPicture
{
    public static Pixels Of(IReadOnlyList<Item> items, double scale)
    {
        const double W = 116, H = 80, Pad = 26; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            var r = new Rect(Pad, Pad, W, H); var pivot = new Point(r.X + W / 2, r.Bottom);
            for (var i = Math.Min(3, items.Count) - 1; i >= 0; i--)
            {
                if (i > 0) dc.PushTransform(new RotateTransform(i == 1 ? -8 : 8, pivot.X, pivot.Y));
                Shade.Draw(dc, r, 14, "print", scale); Mini.Draw(dc, items[i], r, 14, scale); if (i > 0) dc.Pop();
            }
            if (items.Count > 1)
            {
                var c = new Point(r.Right - 4, r.Y + 4); dc.DrawEllipse(Look.Get("Ink"), new Pen(Look.Get("Paper"), 2), c, 13, 13);
                var t = Look.Text(items.Count.ToString(), 12, Look.Get("OnInk"), scale, true); dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
            }
        }
        var bmp = new RenderTargetBitmap((int)((W + Pad * 2) * scale), (int)((H + Pad * 2) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); bmp.Render(v);
        return Pixels.From(bmp);
    }
}

/// <summary>The large picture beside the panel. It never catches the mouse.</summary>
sealed class LoupeWindow : Popup
{
    const double Side = 56, Mat = 8, Foot = 38;
    readonly FrameworkElement view; readonly Plate shot; readonly TextBlock caption, size; readonly Stage stage;
    volatile Item wanted;

    public LoupeWindow() : base(false)
    {
        stage = new(this); view = Look.Load<FrameworkElement>(Embedded.LoupeView); view.Margin = new Thickness(Side); Content = view; IsHitTestVisible = false;
        shot = (Plate)view.FindName("Shot"); caption = (TextBlock)view.FindName("Caption"); size = (TextBlock)view.FindName("Size");
        SourceInitialized += (_, _) => { SetGhost(true); HideFromCaptures(); };
    }

    /// <summary>
    /// "asked" is for the keyboard: then it takes the room it needs to be read, where resting the pointer only shows enough to recognise it.
    /// A file that cannot be read shows its icon then, so that walking through the list never stops on an empty place.
    /// </summary>
    public void Aim(Item item, Native.RECT panel, int rowCentre, bool asked)
    {
        if (item == wanted && IsVisible) return;
        wanted = item;
        if (item == null) { Hide(); return; }
        var screen = Native.MonitorAt(new(panel.Left + panel.Width / 2, panel.Top + panel.Height / 2)); var scale = Native.ScaleAt(new(panel.Left + 5, panel.Top + 5));
        int leftRoom = panel.Left - screen.Work.Left, rightRoom = screen.Work.Right - panel.Right; var left = leftRoom >= rightRoom;
        double maxW = Math.Min(asked ? 1200 : 820, Math.Max(leftRoom, rightRoom) / scale - 40), maxH = Math.Min(asked ? 900 : 640, screen.Work.Height / scale - 90);
        if (item.Extension == "pdf")
        {
            // A PDF opens on its first page, drawn at the size it is shown.
            Pictures.LoadPage(item.Path, (int)(Math.Min(maxW, maxH * (item.Page is { } known ? (double)known.PixelWidth / known.PixelHeight : 0.75)) * scale), Dispatcher, (page, of) =>
            {
                if (wanted != item) return; if (page == null) { Document(); return; } var a = (double)page.PixelWidth / page.PixelHeight; double w = Math.Min(maxW, maxH * a), h = w / a;
                Reveal(new ImageBrush(page) { Stretch = Stretch.Fill }, w, h, of == 1 ? "1 page" : of + " pages");
            }, () => wanted != item);
            return;
        }
        if (!FileKinds.IsPicture(item.Path)) { Document(); return; }
        // A document opens on its first lines.
        void Document() => Pictures.LoadSheet(item.Path, Dispatcher, s => { if (wanted == item && (s != null || asked)) Page(s); });
        void Page(Sheet s) { var wide = Math.Min(s == null ? 280 : 400, maxW); var (page, high) = Pages.Whole(s, FileIcons.Kind(item), wide, Math.Min(asked ? 700 : 500, maxH), scale); Reveal(new DrawingBrush(page) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, wide, high) }, wide, high, item.IsFolder ? "Folder" : Text.Size(item.Size)); }
        // No more pixels than it takes to fill the frame.
        Pictures.Load(item.Path, (int)(Math.Min(maxW, maxH) * scale), Dispatcher, (image, real) =>
        {
            // The one before must not stay there under another name.
            if (wanted != item) return; if (image == null || !real) { if (asked) Page(null); return; }
            // Real size when it fits, otherwise as large as the free side of the screen allows.
            var full = Pictures.Measure(item.Path) ?? (image.PixelWidth, image.PixelHeight);
            var k = Math.Min(1, Math.Min(maxW / (full.W / scale), maxH / (full.H / scale))); double w = full.W / scale * k, h = full.H / scale * k;
            // Very tall and very wide pictures stay readable: they fill the frame and show their beginning.
            double fw = Math.Max(w, Math.Min(280, maxW)), fh = Math.Max(h, Math.Min(160, maxH)); var tiny = w < fw && h < fh;
            Reveal(new ImageBrush(image) { Stretch = tiny ? Stretch.Uniform : Stretch.UniformToFill, AlignmentX = tiny ? AlignmentX.Center : AlignmentX.Left, AlignmentY = tiny ? AlignmentY.Center : AlignmentY.Top }, fw, fh, full.W + " × " + full.H);
        }, () => wanted != item);

        void Reveal(Brush what, double wide, double high, string measure)
        {
            shot.Fill = what; RenderOptions.SetBitmapScalingMode(shot, BitmapScalingMode.HighQuality); caption.Text = item.Kind == ItemKind.Screenshot ? item.Title + Day(item) : item.FileName; size.Text = measure;
            double ww = wide + 2 * Mat + 2 * Side, wh = high + Mat + Foot + 2 * Side;
            var x = left ? panel.Left - (ww - Side + 12) * scale : panel.Right + (12 - Side) * scale;
            var y = Math.Max(screen.Work.Top + (12 - Side) * scale, Math.Min(rowCentre - wh * scale / 2, screen.Work.Bottom - (wh + 12 - Side) * scale));
            if (stage.On) stage.Back(); Place(Px(x, y, ww, wh, scale));
            if (IsVisible) return;
            if (Stage.Works && Look.Animate) { view.Opacity = 1; Cloak(true); Show(); Painted(() => { if (IsVisible && !stage.Go(ww * scale / 2, wh * scale / 2, new(0.97, 1, 180), new(0, 1, 120), then: stage.Back)) Cloak(false); }); return; }
            view.Opacity = 0; Cloak(false); Show(); view.BeginAnimation(OpacityProperty, Look.Ease(1, 120));
        }
    }

    /// <summary>A time alone could be of any day.</summary>
    static string Day(Item i) { var on = i.When.ToLocalTime(); return on.Date == DateTime.Now.Date ? "" : ", " + on.ToString("dddd d MMMM", System.Globalization.CultureInfo.InvariantCulture); }

    public new void Hide() { wanted = null; view.BeginAnimation(OpacityProperty, null); base.Hide(); stage.Off(); shot.Fill = null; }
}
