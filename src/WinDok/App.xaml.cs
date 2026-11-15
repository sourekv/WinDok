using System.Windows;
using WinDok.Localization;
using WinDok.Services;

namespace WinDok;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, L.ErrorCaption, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        Settings = AppSettings.Load();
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
