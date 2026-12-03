using System.Windows;
using BedroukMacroController.Services;

namespace BedroukMacroController;

public partial class App : Application
{
    private const string AppTitle = "BEDROUK Macro Studio";
    private Mutex? _mutex;
    private bool _ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Prevent accidental multiple instances.
        _mutex = new Mutex(true, @"Local\BEDROUK.MacroController.SingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("BEDROUK Macro Studio is already running.", AppTitle,
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Safety nets: whatever happens, never leave a key or mouse button stuck down.
        DispatcherUnhandledException += (_, args) =>
        {
            InputEngine.ReleaseAll();
            TryWriteCrashLog(args.Exception);
            MessageBox.Show("An unexpected error occurred. Held inputs were released and the app will close to avoid an unstable state.\n\nA diagnostic log was saved under LocalAppData\\BEDROUK\\Macro Studio.",
                AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(-1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) => InputEngine.ReleaseAll();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => InputEngine.ReleaseAll();
        SessionEnding += (_, _) => InputEngine.ReleaseAll();

        base.OnStartup(e);
        new MainWindow().Show();
    }

    private static void TryWriteCrashLog(Exception exception)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BEDROUK", "Macro Studio");
            Directory.CreateDirectory(directory);
            var logPath = Path.Combine(directory, "crash.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}]\n{exception}\n\n");
        }
        catch
        {
            // Crash logging must never prevent safe shutdown.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        InputEngine.ReleaseAll();
        if (_mutex != null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            }
            _mutex.Dispose();
        }
        base.OnExit(e);
    }
}
