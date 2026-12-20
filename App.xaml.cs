using System.Windows;
using System.Windows.Threading;
using ProjectExporter.Models;
using ProjectExporter.Services;

namespace ProjectExporter;

public partial class App : Application
{
    private SingleInstanceService? _singleInstance;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Optional --data-dir "<path>" override (for isolated testing / portable data)
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                Environment.SetEnvironmentVariable("PROJECTEXPORTER_DATA_DIR", e.Args[i + 1]);
            }
            else if (e.Args[i].Equals("--install-context-menu", StringComparison.OrdinalIgnoreCase))
            {
                var (ok, _) = ExplorerIntegrationService.Register();
                Shutdown(ok ? 0 : 1);
                return;
            }
            else if (e.Args[i].Equals("--uninstall-context-menu", StringComparison.OrdinalIgnoreCase))
            {
                var (ok, _) = ExplorerIntegrationService.Unregister();
                Shutdown(ok ? 0 : 1);
                return;
            }
        }

        var cli = CliArguments.Parse(e.Args);

        // Headless CLI mode (--silent --run): no window shown, exits 0 or 1
        if (cli.Silent && cli.AutoRun)
        {
            int code = await CliRunner.RunSilentAsync(cli);
            Shutdown(code);
            return;
        }

        // Single-instance check: forward args to existing window if already running
        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquirePrimary())
        {
            SingleInstanceService.SendArgsToPrimary(e.Args);
            Shutdown(0);
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        var mainWindow = new MainWindow(cli);
        MainWindow = mainWindow;
        mainWindow.Show();

        _singleInstance.StartListening(incomingArgs =>
        {
            Dispatcher.InvokeAsync(async () =>
            {
                if (MainWindow is MainWindow mw)
                {
                    if (mw.WindowState == WindowState.Minimized)
                        mw.WindowState = WindowState.Normal;
                    mw.Activate();
                    await mw.HandleIncomingCliArgsAsync(CliArguments.Parse(incomingArgs));
                }
            });
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        AppLogger.Write(LogLevel.Error, $"Unhandled UI exception: {e.Exception}");
        MessageBox.Show(
            $"An unexpected error occurred:\n\n{e.Exception.Message}\n\nDetails were written to:\n{AppLogger.LogDirectory}",
            "Project Exporter",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            AppLogger.Write(LogLevel.Error, $"Fatal unhandled exception: {ex}");
            MessageBox.Show(
                $"A fatal error occurred:\n\n{ex.Message}",
                "Project Exporter",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLogger.Write(LogLevel.Error, $"Unobserved task exception: {e.Exception}");
        e.SetObserved();
    }
}
