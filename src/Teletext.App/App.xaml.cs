using System.Windows;
using Teletext.App.Services;
using Teletext.App.ViewModels;
using Teletext.App.Views;
using Teletext.Core.Diagnostics;
using Teletext.Theme;

namespace Teletext.App;

/// <summary>
/// Teletext. Options: <c>--data &lt;folder&gt;</c> keeps settings, the probe cache and the log
/// somewhere other than <c>%LOCALAPPDATA%\Teletext</c> (for a test library), and <c>--still</c>
/// holds blink and flicker.
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dataFolder = AppPaths.DefaultDataFolder;
        for (var i = 0; i < e.Args.Length; i++)
        {
            switch (e.Args[i].ToLowerInvariant())
            {
                case "--data" when i + 1 < e.Args.Length:
                    dataFolder = e.Args[++i];
                    break;
                case "--still":
                    MotionPolicy.Override = false;
                    break;
            }
        }

        var paths = new AppPaths(dataFolder);
        var log = new FileLog(paths.Log);
        LogCrashes(log);
        log.Write($"Teletext {typeof(App).Assembly.GetName().Version?.ToString(3)} started");

        var viewModel = new MainViewModel(new DeckServices(paths, log), ApplyTheme);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Show();
        await viewModel.StartAsync();
    }

    public static void ApplyTheme(string phosphor, string chassis) => ThemeManager.Apply(
        Enum.TryParse<Phosphor>(phosphor, ignoreCase: true, out var p) ? p : Phosphor.Amber,
        Enum.TryParse<Chassis>(chassis, ignoreCase: true, out var c) ? c : Chassis.Beige);

    // Teletext only reads the library, so an unexpected error is written down and the app closes.
    private void LogCrashes(FileLog log)
    {
        var closing = false;
        DispatcherUnhandledException += (_, e) =>
        {
            log.Write("Crash: " + e.Exception);
            e.Handled = true;
            if (closing)
            {
                return;
            }

            closing = true;
            MessageBox.Show($"Teletext hit an error and has to close.\n\nThe details are in {log.FilePath}", "Teletext",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write("Crash: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.Write("A background task failed: " + e.Exception);
            e.SetObserved();
        };
    }
}
