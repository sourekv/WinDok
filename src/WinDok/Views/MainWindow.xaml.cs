using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WinDok.Localization;
using WinDok.Services;
using WinDok.ViewModels;

namespace WinDok.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel
        {
            ShowRadioDialog = (config, details) => RadioDialog.Show(this, config, details),
            Confirm = text => MessageBox.Show(this, text, L.ErrorCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
            ShowInfo = text => MessageBox.Show(this, text, L.ErrorCaption, MessageBoxButton.OK, MessageBoxImage.Information),
        };
        DataContext = _vm;
        RadioViewModel.Confirm = _vm.Confirm;
        RadioViewModel.ShowClockDialog = (clock, sources) => ClockDialog.Show(this, clock, sources);
        // First start: look for radios right away.
        Loaded += async (_, _) => { if (!_vm.HasRadios) await _vm.ScanAsync(); };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _vm.Shutdown();
        base.OnClosing(e);
    }

    /// <summary>Settings menu: language, theme and diagnostics (saved at once), check for updates.</summary>
    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = PlacementMode.Top };

        // Each submenu: "follow Windows (current value)", a separator, then the fixed choices.
        var language = new MenuItem { Header = L.Get("MenuLanguage") };
        var systemLanguage = L.Languages.First(l => l.Code == L.SystemLanguage).Name;
        var languageSystem = new MenuItem { Header = L.FollowWindowsAs(systemLanguage), IsChecked = !L.IsSupported(App.Settings.Language) };
        languageSystem.Click += (_, _) => SetLanguage(null);
        language.Items.Add(languageSystem);
        language.Items.Add(new Separator());
        foreach (var lang in L.Languages)
        {
            var item = new MenuItem { Header = lang.Name, IsChecked = App.Settings.Language == lang.Code };
            item.Click += (_, _) => SetLanguage(lang.Code);
            language.Items.Add(item);
        }
        menu.Items.Add(language);

        var theme = new MenuItem { Header = L.Get("MenuTheme") };
        var themeSystem = new MenuItem { Header = ThemeSystemText(), IsChecked = !ThemeManager.IsSupported(App.Settings.Theme) };
        themeSystem.Click += (_, _) => SetTheme(null);
        theme.Items.Add(themeSystem);
        theme.Items.Add(new Separator());
        foreach (var (code, text) in new[] { (ThemeManager.LightCode, L.ThemeLight), (ThemeManager.DarkCode, L.ThemeDark) })
        {
            var item = new MenuItem { Header = text, IsChecked = App.Settings.Theme == code };
            item.Click += (_, _) => SetTheme(code);
            theme.Items.Add(item);
        }
        menu.Items.Add(theme);

        // Windows can switch light/dark while the menu is open.
        void OnSystemThemeChanged() => themeSystem.Header = ThemeSystemText();
        ThemeManager.SystemThemeChanged += OnSystemThemeChanged;
        menu.Closed += (_, _) => ThemeManager.SystemThemeChanged -= OnSystemThemeChanged;

        menu.Items.Add(new Separator());
        var logging = new MenuItem { Header = L.Get("MenuLogging"), IsCheckable = true, IsChecked = App.Settings.Logging, ToolTip = AppLog.FilePath };
        logging.Click += (_, _) =>
        {
            if (!logging.IsChecked) AppLog.Write("Log switched off");
            App.Settings.Logging = logging.IsChecked;
            AppLog.Enabled = logging.IsChecked;
            App.SaveSettings();
            if (logging.IsChecked) AppLog.Write($"Log switched on, version {AppLog.Version}, process {Environment.ProcessId}");
        };
        menu.Items.Add(logging);

        var update = new MenuItem { Header = L.Get("UpdateMenu") };
        update.Click += async (_, _) => await _vm.CheckUpdatesAsync();
        menu.Items.Add(update);
        menu.IsOpen = true;
    }

    private static string ThemeSystemText() =>
        L.FollowWindowsAs((ThemeManager.ReadSystemIsDark() ? L.ThemeDark : L.ThemeLight).ToLowerInvariant());

    /// <summary>Switches the theme; null = follow the Windows app mode.</summary>
    private static void SetTheme(string? code)
    {
        App.Settings.Theme = code;
        App.SaveSettings();
        ThemeManager.SetPreference(code);
    }

    /// <summary>Switches the language; null = follow the Windows display language.</summary>
    private static void SetLanguage(string? code)
    {
        App.Settings.Language = code;
        App.SaveSettings();
        L.Current = L.Resolve(code);
    }

    /// <summary>Sleep button: off, or standby after 15 to 90 minutes.</summary>
    private void SleepButton_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } radio) return;
        var menu = new ContextMenu { PlacementTarget = SleepButton, Placement = PlacementMode.Bottom };
        var off = new MenuItem { Header = L.SleepTurnOff, IsEnabled = radio.SleepOn };
        off.Click += (_, _) => radio.SetSleepCommand.Execute(0);
        menu.Items.Add(off);
        menu.Items.Add(new Separator());
        foreach (var minutes in new[] { 15, 30, 45, 60, 90 })
        {
            var item = new MenuItem { Header = L.SleepMinutes(minutes) };
            item.Click += (_, _) => radio.SetSleepCommand.Execute(minutes);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>EQ button: menu of the radio's equalizer presets.</summary>
    private void EqButton_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } radio) return;
        var menu = new ContextMenu { PlacementTarget = EqButton, Placement = PlacementMode.Bottom };
        foreach (var eq in radio.EqOptions)
        {
            var item = new MenuItem { Header = eq.Label, IsChecked = eq.IsSelected };
            item.Click += (_, _) => radio.SelectEqCommand.Execute(eq);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
