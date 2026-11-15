using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinDok.Fsapi;
using WinDok.Localization;
using WinDok.ViewModels;

namespace WinDok.Views;

/// <summary>
/// The radio's clock: current time (ticking from the value read when the dialog opened), 12/24 h,
/// daylight saving time, time source and time zone. Settings the radio does not have are hidden.
/// </summary>
public partial class ClockDialog : Window
{
    /// <summary>UTC offsets offered: every half hour from −12:00 to +14:00, plus the three quarter-hour zones.</summary>
    private static readonly int[] Offsets = Enumerable.Range(-24, 53).Select(h => h * 1800)
        .Concat(new[] { 5 * 3600 + 2700, 8 * 3600 + 2700, 12 * 3600 + 2700 })
        .Order().ToArray();

    private readonly RadioClock _clock;
    private readonly IReadOnlyList<ClockSource> _sources;
    private readonly Stopwatch _since = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private long _source;
    private int? _offset;
    private ClockSettings? _result;

    private ClockDialog(RadioClock clock, IReadOnlyList<ClockSource> sources)
    {
        InitializeComponent();
        _clock = clock;
        _sources = sources;
        _source = clock.Source;
        _offset = clock.UtcOffsetSeconds;

        Hour24Box.IsChecked = clock.Is24Hour;
        if (clock.Dst is { } dst) DstBox.IsChecked = dst;
        else DstBox.Visibility = Visibility.Collapsed;
        if (sources.Count == 0) SourceLabel.Visibility = SourceButton.Visibility = Visibility.Collapsed;
        if (clock.UtcOffsetSeconds is null) ZoneLabel.Visibility = ZoneButton.Visibility = Visibility.Collapsed;

        UpdateChoices();
        ShowTime();
        _timer.Tick += (_, _) => ShowTime();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Shows the dialog; returns the chosen settings, or null when cancelled.</summary>
    public static ClockSettings? Show(Window owner, RadioClock clock, IReadOnlyList<ClockSource> sources)
    {
        var dialog = new ClockDialog(clock, sources) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    /// <summary>"UTC+01:00", "UTC−05:30".</summary>
    public static string FormatOffset(int seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Abs(seconds));
        return $"UTC{(seconds < 0 ? "−" : "+")}{(int)t.TotalHours:00}:{t.Minutes:00}";
    }

    private void ShowTime()
    {
        if (_clock.LocalTime is not { } start)
        {
            TimeText.Text = "--:--";
            DateText.Text = "";
            return;
        }
        var now = start + _since.Elapsed;
        TimeText.Text = Hour24Box.IsChecked == true
            ? now.ToString("H:mm:ss", CultureInfo.InvariantCulture)
            : now.ToString("h:mm:ss tt", CultureInfo.InvariantCulture);
        DateText.Text = now.ToString("D", Culture());
    }

    private static CultureInfo Culture()
    {
        try
        {
            return CultureInfo.GetCultureInfo(L.Current);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.CurrentUICulture;
        }
    }

    private void UpdateChoices()
    {
        SourceText.Text = _sources.FirstOrDefault(s => s.Key == _source) is { } source ? L.ClockSourceName(source.Id) : "—";
        ZoneText.Text = _offset is { } offset ? FormatOffset(offset) : "—";
    }

    private void Format_Changed(object sender, RoutedEventArgs e) => ShowTime();

    private void SourceButton_Click(object sender, RoutedEventArgs e) =>
        OpenMenu(SourceButton, _sources.Select(s => (L.ClockSourceName(s.Id), s.Key == _source, (Action)(() => _source = s.Key))));

    private void ZoneButton_Click(object sender, RoutedEventArgs e)
    {
        // The radio's own value stays selectable even when it is not one of the usual offsets.
        var offsets = _clock.UtcOffsetSeconds is { } own && !Offsets.Contains(own) ? Offsets.Append(own).Order() : Offsets.AsEnumerable();
        OpenMenu(ZoneButton, offsets.Select(o => (FormatOffset(o), o == _offset, (Action)(() => _offset = o))));
    }

    private void OpenMenu(Button target, IEnumerable<(string Text, bool Selected, Action Choose)> items)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        MenuItem? selected = null;
        foreach (var (text, isSelected, choose) in items)
        {
            var item = new MenuItem { Header = text, IsChecked = isSelected };
            item.Click += (_, _) => { choose(); UpdateChoices(); };
            menu.Items.Add(item);
            if (isSelected) selected = item;
        }
        menu.Opened += (_, _) => selected?.BringIntoView();
        menu.IsOpen = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _result = new ClockSettings(
            Hour24Box.IsChecked == true,
            _source,
            _offset,
            _clock.Dst is null ? null : DstBox.IsChecked == true);
        DialogResult = true;
    }
}
