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
        FontSize = 19,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brushes.White,
        MaxWidth = 290,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(12, 0, 0, 0)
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
            Stroke = new SolidColorBrush(Color.FromRgb(151, 221, 193)),
            StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 24,
            Height = 24,
            VerticalAlignment = VerticalAlignment.Center
        };
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(microphone);
        stack.Children.Add(_label);
        Content = new Border
        {
            Child = stack, Padding = new Thickness(23, 16, 25, 16), CornerRadius = new CornerRadius(30),
            Background = new SolidColorBrush(Color.FromRgb(25, 34, 54))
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
        var bounds = System.Windows.Forms.Screen.FromHandle(editor == 0 ? handle : editor).Bounds;
        if (GetWindowRect(handle, out var rect))
        {
            int left = bounds.Left + (bounds.Width - (rect.Right - rect.Left)) / 2;
            int top = bounds.Top + (bounds.Height - (rect.Bottom - rect.Top)) / 2 + bounds.Height / 10;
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
