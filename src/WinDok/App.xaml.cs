using System.Windows;
using WinDok.Localization;
using WinDok.Services;

namespace WinDok;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        Settings = AppSettings.Load();
        AppLog.Enabled = Settings.Logging;
        AppLog.Write($"Start, version {AppLog.Version}, process {Environment.ProcessId}");
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("UI thread", args.Exception);
            MessageBox.Show(args.Exception.Message, L.ErrorCaption, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        // Exceptions that end the process (background threads) and unobserved task failures: logged only.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Write($"FATAL (terminating: {args.IsTerminating}): {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("background task", args.Exception);
            args.SetObserved();
        };
        SessionEnding += (_, args) => AppLog.Write($"Windows session ending ({args.ReasonSessionEnding})");
        Exit += (_, args) => AppLog.Write($"Exit, code {args.ApplicationExitCode}");
        // WINDOK_LANG=cs|en overrides the start language for testing (not saved).
        L.Current = L.Resolve(Environment.GetEnvironmentVariable("WINDOK_LANG") is { Length: > 0 } forced && L.IsSupported(forced)
            ? forced
            : Settings.Language);
        ThemeManager.Start(Settings.Theme);
        base.OnStartup(e);
    }

    /// <summary>Saves the settings; reports a failure instead of crashing.</summary>
    public static void SaveSettings()
    {
        try
        {
            Settings.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(L.SaveFailed(ex.Message), L.ErrorCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
