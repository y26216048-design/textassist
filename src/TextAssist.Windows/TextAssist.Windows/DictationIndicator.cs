using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace TextAssist.Windows;

internal sealed class DictationIndicator : Window
{
    private readonly TextBlock _label = new()
    {
        FontSize = 12.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brushes.White,
        MaxWidth = 208,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(7, 0, 0, 0)
    };
    private readonly DispatcherTimer _hide = new();

    public DictationIndicator()
    {
        Title = "TextAssist · Диктовка";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        var microphone = new Path
        {
            Data = Geometry.Parse("M 12,3 A 3,3 0 0 1 15,6 L 15,11 A 3,3 0 0 1 9,11 L 9,6 A 3,3 0 0 1 12,3 Z M 6,10 L 6,11 A 6,6 0 0 0 18,11 L 18,10 M 12,17 L 12,21 M 9,21 L 15,21"),
            Stroke = new SolidColorBrush(Color.FromRgb(17, 26, 48)),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 11,
            Height = 13,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var badge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new LinearGradientBrush(Color.FromRgb(161, 150, 255), Color.FromRgb(121, 233, 211), 45),
            Child = microphone
        };
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(badge);
        stack.Children.Add(_label);
        Content = new Border
        {
            Child = stack, Padding = new Thickness(5, 4, 11, 4), CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromRgb(22, 24, 40)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(66, 66, 96))
        };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            const int ExtendedStyle = -20;
            SetWindowLongPtr(handle, ExtendedStyle, GetWindowLongPtr(handle, ExtendedStyle) | 0x080000A0);
        };
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        Closed += (_, _) => _hide.Stop();
    }

    public void Present(string label, int hideAfterSeconds, nint editor)
    {
        _hide.Stop();
        _label.Text = label;
        if (!IsVisible) Show();
        UpdateLayout();
        var handle = new WindowInteropHelper(this).Handle;
        var bounds = System.Windows.Forms.Screen.FromHandle(editor == 0 ? handle : editor).WorkingArea;
        if (GetWindowRect(handle, out var rect))
        {
            int left = bounds.Left + (bounds.Width - (rect.Right - rect.Left)) / 2;
            int gap = (int)Math.Round(12 * VisualTreeHelper.GetDpi(this).DpiScaleY);
            int top = bounds.Bottom - (rect.Bottom - rect.Top) - gap;
            SetWindowPos(handle, 0, left, top, 0, 0, NoSize | NoZOrder | NoActivate);
        }
        if (hideAfterSeconds <= 0) return;
        _hide.Interval = TimeSpan.FromSeconds(hideAfterSeconds);
        _hide.Start();
    }

    private const uint NoSize = 0x0001;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out WindowRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
