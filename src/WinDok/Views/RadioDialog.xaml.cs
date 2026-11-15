using System.Windows;
using WinDok.Fsapi;
using WinDok.Localization;
using WinDok.Services;

namespace WinDok.Views;

/// <summary>Add a radio by address, or edit name / address / PIN. The address is checked before saving.</summary>
public partial class RadioDialog : Window
{
    private readonly RadioConfig? _original;
    private RadioConfig? _result;

    private RadioDialog(RadioConfig? original, string? details)
    {
        InitializeComponent();
        _original = original;
        Title = original is null ? L.DialogAddTitle : L.DialogEditTitle;
        OkButton.Content = L.Get(original is null ? "Add" : "Save");
        HostBox.Text = original?.Host ?? "";
        NameBox.Text = original?.Name ?? "";
        PinBox.Text = original?.Pin ?? FsapiClient.DefaultPin;
        if (!string.IsNullOrEmpty(details))
        {
            DetailsBox.Text = details;
            DetailsPanel.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => HostBox.Focus();
    }

    /// <summary>Shows the dialog; returns the new settings, or null when cancelled.</summary>
    public static RadioConfig? Show(Window owner, RadioConfig? config, string? details = null)
    {
        var dialog = new RadioDialog(config, details) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        var host = HostBox.Text.Trim();
        var pin = PinBox.Text.Trim();
        if (host.Length == 0)
        {
            ShowMessage(L.ErrHostRequired, error: true);
            return;
        }
        if (pin.Length == 0) pin = FsapiClient.DefaultPin;

        OkButton.IsEnabled = false;
        ShowMessage(L.Checking, error: false);
        DiscoveredRadio? radio;
        try
        {
            radio = await RadioDiscovery.ProbeHostAsync(host, pin);
        }
        catch (Exception ex)
        {
            radio = null;
            ShowMessage(L.DescribeError(ex), error: true);
        }
        OkButton.IsEnabled = true;
        if (radio is null)
        {
            ShowMessage(L.ErrNotFsapi(host), error: true);
            return;
        }

        var sameHost = _original is not null && string.Equals(_original.Host, host, StringComparison.OrdinalIgnoreCase);
        _result = new RadioConfig
        {
            Host = host,
            FsapiUrl = radio.FsapiUrl.ToString(),
            Name = NameBox.Text.Trim() is { Length: > 0 } name ? name : null,
            RadioName = radio.Name != host ? radio.Name : sameHost ? _original!.RadioName : null,
            Pin = pin,
            Firmware = sameHost ? _original!.Firmware : null,
            RadioId = sameHost ? _original!.RadioId : null,
        };
        DialogResult = true;
    }

    private void ShowMessage(string text, bool error)
    {
        Message.Text = text;
        Message.Foreground = (System.Windows.Media.Brush)FindResource(error ? "DangerBrush" : "MutedBrush");
        Message.Visibility = Visibility.Visible;
    }
}
