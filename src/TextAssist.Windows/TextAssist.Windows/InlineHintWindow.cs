using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TextAssist.Core;
using TextAssist.Windows.Services;

namespace TextAssist.Windows;

public sealed class InlineHintWindow : Window
{
	private struct Rect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct GuiInfo
	{
		public int Size;

		public uint Flags;

		public nint Active;

		public nint Focus;

		public nint Capture;

		public nint Menu;

		public nint Move;

		public nint Caret;

		public Rect Rectangle;
	}

	private readonly TextBlock _caption = new TextBlock
	{
		FontSize = 11.0,
		Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(107, 114, 128)),
		Margin = new Thickness(0.0, 0.0, 0.0, 3.0)
	};

	private readonly TextBlock _text = new TextBlock
	{
		FontSize = 14.0,
		Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(31, 41, 55)),
		TextWrapping = TextWrapping.Wrap,
		MaxWidth = 360.0
	};

	private readonly DispatcherTimer _timer;

	private InlineFeedback? _feedback;

	private long _shown;

	public InlineHintWindow()
	{
		Title = "TextAssist · подсказка";
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		ShowInTaskbar = false;
		ShowActivated = false;
		Topmost = true;
		SizeToContent = SizeToContent.WidthAndHeight;
		Background = System.Windows.Media.Brushes.White;
		IsHitTestVisible = false;
		StackPanel child = new StackPanel
		{
			Children =
			{
				(UIElement)_caption,
				(UIElement)_text
			}
		};
		Content = new Border
		{
			Child = child,
			Padding = new Thickness(12.0, 8.0, 12.0, 9.0),
			CornerRadius = new CornerRadius(8.0),
			BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(216, 221, 229)),
			BorderThickness = new Thickness(1.0),
			Background = System.Windows.Media.Brushes.White
		};
		SourceInitialized += (object? _, EventArgs _) =>
		{
			nint handle = new WindowInteropHelper(this).Handle;
			SetWindowLongPtr(handle, -20, new IntPtr(((IntPtr)GetWindowLongPtr(handle, -20)).ToInt64() | 0x8000000 | 0x80 | 0x20));
		};
		_timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100.0), DispatcherPriority.Background, (object? _, EventArgs _) =>
		{
			if ((object)_feedback == null || NativeMethods.GetForegroundWindow() != _feedback.Editor || Environment.TickCount64 - _shown > 5000)
			{
				Dismiss();
			}
			else
			{
				GuiInfo info = new GuiInfo
				{
					Size = Marshal.SizeOf<GuiInfo>()
				};
				if (!GetGUIThreadInfo(0u, ref info) || info.Focus != _feedback.Focus)
				{
					Dismiss();
				}
			}
		}, Dispatcher);
		_timer.Stop();
	}

	public void Present(InlineFeedback feedback)
	{
		if (feedback.Applied)
		{
			Dismiss();
		}
		else
		{
			if (NativeMethods.GetForegroundWindow() != feedback.Editor)
			{
				return;
			}
			GuiInfo info = new GuiInfo
			{
				Size = Marshal.SizeOf<GuiInfo>()
			};
			if (GetGUIThreadInfo(0u, ref info) && info.Focus == feedback.Focus)
			{
				_feedback = feedback;
				_shown = Environment.TickCount64;
				SetPreviewText(feedback.Original, feedback.Text, feedback.Applied);
				Show();
				UpdateLayout();
				nint handle = new WindowInteropHelper(this).Handle;
				GetWindowRect(handle, out var rect);
				Rectangle workingArea = Screen.FromPoint(new System.Drawing.Point(feedback.X, feedback.Y)).WorkingArea;
				int x = Math.Clamp(feedback.X, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - (rect.Right - rect.Left)));
				int num = feedback.Y + 7;
				if (num + (rect.Bottom - rect.Top) > workingArea.Bottom)
				{
					num = Math.Max(workingArea.Top, feedback.Y - (rect.Bottom - rect.Top) - 28);
				}
				SetWindowPos(handle, new IntPtr(-1), x, num, 0, 0, 81u);
				_timer.Start();
			}
		}
	}

	internal void SetPreviewText(string original, string corrected, bool applied)
	{
		CorrectionPreview correctionPreview = CorrectionPreview.Create(original, corrected);
		_caption.Text = "Подсказка";
		_text.Inlines.Clear();
		_text.Inlines.Add(new Run(correctionPreview.After)
		{
			FontWeight = FontWeights.SemiBold
		});
	}

	public void Dismiss()
	{
		_timer.Stop();
		_feedback = null;
		Hide();
	}

	[DllImport("user32.dll")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);

	[DllImport("user32.dll")]
	private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetWindowRect(nint hwnd, out Rect rect);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
}
