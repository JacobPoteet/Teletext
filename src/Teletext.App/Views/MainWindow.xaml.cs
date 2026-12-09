using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Teletext.App.Controls;
using Teletext.App.ViewModels;
using Teletext.Theme;
using Teletext.Theme.Controls;

namespace Teletext.App.Views;

/// <summary>The deck. Everything it shows comes from <see cref="MainViewModel"/>.</summary>
public partial class MainWindow : Window
{
    private const int WmSettingChange = 0x001A;
    private const int WmDisplayChange = 0x007E;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    private static readonly TimeSpan SelfTestTime = TimeSpan.FromSeconds(1.4);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly double _captionHeight;
    private bool _isMoving;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ViewModel = viewModel;
        _timer.Tick += (_, _) => viewModel.Tick();
        Loaded += (_, _) => _timer.Start();
        Loaded += (_, _) => SelfTest();
        Loaded += (_, _) => CrtWarmUp.Play(Chassis);
        Closed += (_, _) => _timer.Stop();
        Closing += (_, _) => viewModel.Shutdown();

        LocationChanged += (_, _) => QueueFit();
        StateChanged += (_, _) => QueueFit();
        _captionHeight = WindowChrome.GetWindowChrome(this)?.CaptionHeight ?? 0;
        Scaler.ScaleChanged += (_, _) => ScaleCaption();
    }

    public MainViewModel ViewModel { get; }

    // Power on: every lamp and segment lights, then each takes up its reading.
    private void SelfTest()
    {
        if (!MotionPolicy.IsMotionEnabled)
        {
            return;
        }

        PowerOn.SetIsTesting(Chassis, true);
        var done = new DispatcherTimer { Interval = SelfTestTime };
        done.Tick += (_, _) =>
        {
            done.Stop();
            PowerOn.SetIsTesting(Chassis, false);
        };
        done.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        FitToScreen();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        QueueFit();
    }

    // A drag is left alone until it ends, so the window never changes size under the pointer.
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmEnterSizeMove:
                _isMoving = true;
                break;
            case WmExitSizeMove:
                _isMoving = false;
                QueueFit();
                break;
            case WmDisplayChange:
            case WmSettingChange:
                QueueFit();
                break;
        }

        return IntPtr.Zero;
    }

    private void QueueFit() => Dispatcher.BeginInvoke(FitToScreen, DispatcherPriority.Background);

    private void FitToScreen()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || _isMoving || WindowState != WindowState.Normal)
        {
            return;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info) || !GetWindowRect(hwnd, out var window))
        {
            return;
        }

        var design = new Size(Scaler.DesignWidth, Scaler.DesignHeight);
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (WindowFit.Refit(window.ToRect(), info.Work.ToRect(), design, dpi) is { } fit)
        {
            SetWindowPos(hwnd, IntPtr.Zero, (int)fit.X, (int)fit.Y, (int)fit.Width, (int)fit.Height, SwpNoZOrder | SwpNoActivate);
        }
    }

    // The caption drag strip is in window pixels, so it shrinks with the deck's header.
    private void ScaleCaption()
    {
        if (WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.CaptionHeight = _captionHeight * Scaler.Scale;
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnScrimDown(object sender, MouseButtonEventArgs e) => ViewModel.CloseSetupCommand.Execute(null);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }
}
