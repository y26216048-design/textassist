using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace TextAssist.Windows;

internal sealed class DictationIndicator : Window
{
    private readonly TextBlock _title = new() { FontSize = 21, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly TextBlock _detail = new()
    {
        FontSize = 15, Foreground = Brushes.WhiteSmoke, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0)
    };
    private readonly DispatcherTimer _hide = new();

    public DictationIndicator()
    {
        Title = "TextAssist · Диктовка";
        Width = 430;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var stack = new StackPanel();
        stack.Children.Add(_title);
        stack.Children.Add(_detail);
        Content = new Border
        {
            Child = stack, Padding = new Thickness(24, 17, 24, 19), CornerRadius = new CornerRadius(25),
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

    public void Present(string title, string detail, int hideAfterSeconds = 0)
    {
        _hide.Stop();
        _title.Text = title;
        _detail.Text = detail;
        if (!IsVisible) Show();
        if (hideAfterSeconds <= 0) return;
        _hide.Interval = TimeSpan.FromSeconds(hideAfterSeconds);
        _hide.Start();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
