using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using WinDok.Fsapi;
using WinDok.Localization;
using WinDok.Services;

namespace WinDok.ViewModels;

/// <summary>Radio list in the sidebar, discovery, adding / editing / removing radios.</summary>
public sealed class MainViewModel : ObservableObject
{
    private RadioViewModel? _selected;
    private bool _isScanning;
    private bool _checkingUpdates;
    private string? _statusText;
    private CancellationTokenSource? _scan;

    public MainViewModel()
    {
        foreach (var config in App.Settings.Radios)
            Radios.Add(new RadioViewModel(config, App.SaveSettings));

        ScanCommand = new RelayCommand(_ => ScanAsync(), _ => !_isScanning);
        AddCommand = new RelayCommand(_ => Add());
        EditCommand = new RelayCommand(_ => Edit(), _ => _selected is not null);
        RemoveCommand = new RelayCommand(_ => Remove(), _ => _selected is not null);

        Selected = Radios.FirstOrDefault(r => r.Config.Host == App.Settings.SelectedHost) ?? Radios.FirstOrDefault();
    }

    public ObservableCollection<RadioViewModel> Radios { get; } = new();

    public bool HasRadios => Radios.Count > 0;

    public RadioViewModel? Selected
    {
        get => _selected;
        set
        {
            var old = _selected;
            if (!Set(ref _selected, value)) return;
            old?.Deactivate();
            value?.Activate();
            OnPropertyChanged(nameof(HasSelection));
            if (value is not null && App.Settings.SelectedHost != value.Config.Host)
            {
                App.Settings.SelectedHost = value.Config.Host;
                App.SaveSettings();
            }
        }
    }

    public bool HasSelection => _selected is not null;

    public bool IsScanning { get => _isScanning; private set => Set(ref _isScanning, value); }

    public string? StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public ICommand ScanCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand RemoveCommand { get; }

    /// <summary>
    /// Shows the add / edit dialog (set by the window) with the radio's technical details when editing;
    /// returns the confirmed config or null.
    /// </summary>
    public Func<RadioConfig?, string?, RadioConfig?>? ShowRadioDialog { get; set; }

    /// <summary>Asks a yes/no question (set by the window).</summary>
    public Func<string, bool>? Confirm { get; set; }

    /// <summary>Shows a message (set by the window).</summary>
    public Action<string>? ShowInfo { get; set; }

    /// <summary>Settings → Check for updates. Only on request; the app never checks on its own.</summary>
    public async Task CheckUpdatesAsync()
    {
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        var status = L.UpdateChecking;
        if (!IsScanning) StatusText = status;
        Version? latest = null;
        try { latest = await UpdateChecker.GetLatestAsync(); }
        catch (Exception ex) { AppLog.Write($"Update check failed: {ex.GetType().Name}: {ex.Message}"); }
        _checkingUpdates = false;
        if (StatusText == status) StatusText = null; // a scan started meanwhile keeps its own text

        var current = UpdateChecker.Current;
        if (latest is null) ShowInfo?.Invoke(L.UpdateFailed);
        else if (latest <= current) ShowInfo?.Invoke(L.UpdateNone(current.ToString()));
        else if (Confirm?.Invoke(L.UpdateAvailable(latest.ToString(), current.ToString())) == true)
        {
            try { Process.Start(new ProcessStartInfo(UpdateChecker.ReleasePage) { UseShellExecute = true }); }
            catch (Exception ex) { ShowInfo?.Invoke(L.ErrOther(ex.Message)); }
        }
    }

    // ------------------------------------------------------------------ discovery

    /// <summary>SSDP search; new radios are added to the list as soon as they answer.</summary>
    public async Task ScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        StatusText = L.StatusScanning;
        _scan = new CancellationTokenSource();
        var fresh = 0;
        try
        {
            var found = await RadioDiscovery.DiscoverAsync(TimeSpan.FromSeconds(6),
                r => App.Current.Dispatcher.Invoke(() => { if (AddOrUpdate(r)) fresh++; }), _scan.Token);
            StatusText = found.Count == 0 ? L.ScanNothing : L.ScanFound(found.Count, fresh);
        }
        catch (OperationCanceledException)
        {
            StatusText = null;
        }
        catch (Exception ex)
        {
            StatusText = L.ScanFailed(ex.Message);
        }
        finally
        {
            IsScanning = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Adds a discovered radio, or refreshes the FSAPI URL of a known one. True when it is new.</summary>
    private bool AddOrUpdate(DiscoveredRadio found)
    {
        var url = found.FsapiUrl.ToString();
        var existing = Radios.FirstOrDefault(r =>
            string.Equals(r.Config.Host, found.Host, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Config.FsapiUrl, url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (existing.Config.FsapiUrl != url)
            {
                existing.Config.FsapiUrl = url;
                App.SaveSettings();
            }
            return false;
        }

        var config = new RadioConfig { Host = found.Host, FsapiUrl = url, RadioName = found.Name };
        App.Settings.Radios.Add(config);
        App.SaveSettings();
        var vm = new RadioViewModel(config, App.SaveSettings);
        Radios.Add(vm);
        OnPropertyChanged(nameof(HasRadios));
        Selected ??= vm;
        return true;
    }

    // ------------------------------------------------------------------ add / edit / remove

    private void Add()
    {
        var config = ShowRadioDialog?.Invoke(null, null);
        if (config is null) return;
        var existing = Radios.FirstOrDefault(r => string.Equals(r.Config.Host, config.Host, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Replace(existing, config);
            return;
        }
        App.Settings.Radios.Add(config);
        App.SaveSettings();
        var vm = new RadioViewModel(config, App.SaveSettings);
        Radios.Add(vm);
        OnPropertyChanged(nameof(HasRadios));
        Selected = vm;
    }

    private void Edit()
    {
        if (_selected is null) return;
        var config = ShowRadioDialog?.Invoke(_selected.Config, _selected.Details);
        if (config is not null) Replace(_selected, config);
    }

    /// <summary>New settings for a radio: a fresh connection with the new address / PIN.</summary>
    private void Replace(RadioViewModel old, RadioConfig config)
    {
        var index = Radios.IndexOf(old);
        var settingsIndex = App.Settings.Radios.IndexOf(old.Config);
        if (settingsIndex >= 0) App.Settings.Radios[settingsIndex] = config;
        else App.Settings.Radios.Add(config);
        App.SaveSettings();

        var vm = new RadioViewModel(config, App.SaveSettings);
        var wasSelected = _selected == old;
        if (wasSelected) Selected = null;
        Radios[index] = vm;
        old.Dispose();
        Selected = vm;
    }

    private void Remove()
    {
        var radio = _selected;
        if (radio is null || Confirm?.Invoke(L.ConfirmRemove(radio.Name)) != true) return;
        var index = Radios.IndexOf(radio);
        Selected = null;
        Radios.Remove(radio);
        radio.Dispose();
        RadioIcons.Forget(radio.Config.Host);
        App.Settings.Radios.Remove(radio.Config);
        App.SaveSettings();
        OnPropertyChanged(nameof(HasRadios));
        Selected = Radios.Count == 0 ? null : Radios[Math.Min(index, Radios.Count - 1)];
    }

    public void Shutdown()
    {
        _scan?.Cancel();
        foreach (var r in Radios) r.Dispose();
    }
}
