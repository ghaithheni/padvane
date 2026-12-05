using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Padvane.Core;
using Forms = System.Windows.Forms;

namespace Padvane.App;

/// <summary>A small notification above the taskbar of the screen the cursor is on. Never takes focus or clicks.</summary>
internal sealed class Toast : Window
{
    readonly TextBlock text = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly Ellipse dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer hideTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };

    public Toast()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = (FontFamily)FindResource("UiFont");
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var border = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 10, 18, 10),
            Margin = new Thickness(14),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, text } },
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.35 },
        };
        border.SetResourceReference(Border.BackgroundProperty, "ToastBg");
        border.SetResourceReference(Border.BorderBrushProperty, "Border");
        Content = border;
        hideTimer.Tick += (_, _) => FadeOut();
        SourceInitialized += (_, _) => NativeMethods.MakeOverlay(new WindowInteropHelper(this).Handle);
    }

    bool closed;

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        hideTimer.Stop();
        base.OnClosed(e);
    }

    public void Show(string message, Tone tone)
    {
        if (closed)
            return;   // the app is quitting
        text.Text = message;
        dot.Fill = Theme.ToneBrush(tone);
        hideTimer.Stop();
        Opacity = 0;
        if (!IsVisible)
            base.Show();
        UpdateLayout();
        Place();
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        hideTimer.Start();
    }

    /// <summary>Bottom centre of the work area of the cursor's screen, in real pixels (correct on mixed-DPI setups).</summary>
    void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        NativeMethods.SetWindowPos(hwnd, -1, area.Left + (area.Width - w) / 2, area.Bottom - h - 40, 0, 0, 0x0001 | 0x0010);   // NOSIZE | NOACTIVATE
    }

    void FadeOut()
    {
        hideTimer.Stop();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260));
        fade.Completed += (_, _) =>
        {
            if (!hideTimer.IsEnabled)
                Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }
}
