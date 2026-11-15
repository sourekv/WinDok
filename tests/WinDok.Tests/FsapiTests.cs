using System.Net;
using System.Net.Sockets;
using FakeRadio;
using WinDok.Fsapi;
using Xunit;

namespace WinDok.Tests;

/// <summary>FSAPI client and radio operations against the simulated radio (tools/FakeRadio).</summary>
public sealed class FsapiTests : IDisposable
{
    private readonly FakeRadioServer _server;
    private readonly Radio _radio;

    public FsapiTests()
    {
        _server = new FakeRadioServer(FreePort());
        _server.Start();
        _radio = new Radio(new FsapiClient(new Uri(_server.BaseUrl, "fsapi"), "1234"))
        {
            NavPollInterval = TimeSpan.FromMilliseconds(50),
        };
    }

    public void Dispose()
    {
        _radio.Dispose();
        _server.Dispose();
    }

    private static readonly HashSet<int> UsedPorts = new();

    /// <summary>A free port not used before in this run (a just-closed HttpListener may still hold its old port).</summary>
    private static int FreePort()
    {
        lock (UsedPorts)
        {
            while (true)
            {
                var port = AnyFreePort();
                if (UsedPorts.Add(port)) return port;
            }
        }
    }

    private static int AnyFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Theory]
    [InlineData("192.168.1.20", "http://192.168.1.20/fsapi")]
    [InlineData(" radio.local:8080 ", "http://radio.local:8080/fsapi")]
    [InlineData("http://10.0.0.5", "http://10.0.0.5/fsapi")]
    [InlineData("http://10.0.0.5:81/fsapi", "http://10.0.0.5:81/fsapi")]
    public void UrlFromHost_BuildsFsapiUrl(string host, string expected) =>
        Assert.Equal(new Uri(expected), FsapiClient.UrlFromHost(host));

    [Fact]
    public async Task Info_OpensSessionAndReadsValues()
    {
        var info = await _radio.GetInfoAsync();
        Assert.Equal("Fake Radio", info.FriendlyName);
        Assert.Equal(32, info.VolumeSteps);
        Assert.NotNull(_radio.Client.SessionId);
        Assert.Contains(_server.Log, l => l.StartsWith("/fsapi/CREATE_SESSION?pin=1234"));
    }

    [Fact]
    public async Task WrongPin_IsReported()
    {
        using var radio = new Radio(new FsapiClient(new Uri(_server.BaseUrl, "fsapi"), "0000"));
        var ex = await Assert.ThrowsAsync<FsapiException>(() => radio.GetStatusAsync());
        Assert.True(ex.IsWrongPin);
    }

    [Fact]
    public async Task PowerVolumeMute_AreSet()
    {
        await _radio.SetPowerAsync(false);
        Assert.False(_server.Power);
        Assert.False((await _radio.GetStatusAsync()).Power);

        await _radio.SetPowerAsync(true);
        await _radio.SetVolumeAsync(20);
        await _radio.SetMuteAsync(true);
        var status = await _radio.GetStatusAsync();
        Assert.True(status.Power);
        Assert.Equal(20, status.Volume);
        Assert.True(status.Muted);
    }

    [Fact]
    public async Task Status_UsesGetMultiple_AndFallsBackWithoutIt()
    {
        var status = await _radio.GetStatusAsync();
        Assert.Equal(PlayState.Playing, status.State);
        Assert.Equal("Morning Jazz", status.Name);
        Assert.Contains(_server.Log, l => l.StartsWith("/fsapi/GET_MULTIPLE"));

        _server.GetMultipleSupported = false;
        using var radio = new Radio(new FsapiClient(new Uri(_server.BaseUrl, "fsapi"), "1234"));
        var single = await radio.GetStatusAsync();
        Assert.Equal("Morning Jazz", single.Name);
        Assert.Equal(12, single.Volume);
    }

    [Fact]
    public async Task Modes_AreListed_AndSelected()
    {
        var modes = await _radio.GetModesAsync();
        Assert.Equal(8, modes.Count);
        Assert.Equal("Internet radio", modes[0].Label);
        Assert.False(modes.Single(m => m.Id == "UPDATE").Selectable);

        var dab = modes.Single(m => m.Id == "DAB");
        await _radio.SetModeAsync(dab.Key);
        Assert.Equal((int)dab.Key, _server.Mode);
        Assert.Equal("DAB One", (await _radio.GetStatusAsync()).Name);
    }

    [Fact]
    public async Task List_IsReadInPages()
    {
        // 9 EQ presets with pages of 100 is one request; ask the client's paging with a small limit too.
        var all = await _radio.Client.ListAsync(Nodes.EqPresets);
        Assert.Equal(9, all.Count);
        var first = await _radio.Client.ListAsync(Nodes.EqPresets, limit: 4);
        Assert.Equal(new long[] { 0, 1, 2, 3 }, first.Select(i => i.Key));
    }

    [Fact]
    public async Task Presets_SwitchNavigationOn_AndPlay()
    {
        Assert.Equal(0, _server.NavState);
        var presets = await _radio.GetPresetsAsync();
        Assert.Equal(1, _server.NavState);
        Assert.Equal(10, presets.Count);
        Assert.True(presets[9].IsEmpty);

        await _radio.SelectPresetAsync(presets[2].Key);
        Assert.Equal(presets[2].Name, _server.PlayName);
    }

    [Fact]
    public async Task ReadIdentity_WorksWithoutSession()
    {
        var (firmware, _) = await RadioDiscovery.ReadIdentityAsync(new Uri(_server.BaseUrl, "fsapi"), "1234");
        Assert.Equal("fake-radio V1.0 (WinDok test)", firmware);
        Assert.DoesNotContain(_server.Log, l => l.Contains("CREATE_SESSION"));
        var (wrongPin, _) = await RadioDiscovery.ReadIdentityAsync(new Uri(_server.BaseUrl, "fsapi"), "0000");
        Assert.Null(wrongPin);
    }

    [Fact]
    public async Task StorePreset_PutsPlayingStationIntoSlot()
    {
        _server.PlayCapsSupported = false; // a live stream cannot skip on real radios
        await _radio.ControlAsync(PlayCommand.Next); // now "Classic Hits 80s"
        var before = await _radio.GetPresetsAsync();
        Assert.True(before[8].IsEmpty);

        await _radio.StorePresetAsync(before[8].Key);
        var after = await _radio.GetPresetsAsync();
        Assert.Equal("Classic Hits 80s", after[8].Name);
        Assert.Equal(before[0].Name, after[0].Name);
        Assert.Contains(_server.Log, l => l.StartsWith("/fsapi/SET/netRemote.play.addPreset") && l.Contains("value=8"));
    }

    [Fact]
    public async Task DeletePreset_EmptiesSlot_WhereSupported()
    {
        Assert.True(await _radio.SupportsPresetDeleteAsync());
        var before = await _radio.GetPresetsAsync();
        Assert.False(before[1].IsEmpty);

        await _radio.DeletePresetAsync(before[1].Key);
        var after = await _radio.GetPresetsAsync();
        Assert.True(after[1].IsEmpty);
        Assert.Equal(before[0].Name, after[0].Name);
    }

    [Fact]
    public async Task DeletePreset_IsReportedUnsupported_OnOlderFirmware()
    {
        _server.PresetDeleteSupported = false;
        Assert.False(await _radio.SupportsPresetDeleteAsync());
    }

    [Fact]
    public async Task Navigation_OpensFoldersGoesUpAndPlays()
    {
        var root = await _radio.GetNavListAsync();
        var stations = root.Single(i => i.Name == "Stations");
        Assert.True(stations.IsFolder);

        await _radio.OpenFolderAsync(stations.Key);
        var genres = await _radio.GetNavListAsync();
        await _radio.OpenFolderAsync(genres.Single(i => i.Name == "By genre").Key);
        await _radio.OpenFolderAsync((await _radio.GetNavListAsync()).Single(i => i.Name == "Jazz").Key);
        Assert.Equal(3, await _radio.GetNavDepthAsync());

        var jazz = await _radio.GetNavListAsync();
        var item = jazz.Single(i => i.Name == "Bebop Corner");
        Assert.False(item.IsFolder);
        await _radio.PlayItemAsync(item.Key);
        Assert.Equal("Bebop Corner", _server.PlayName);

        await _radio.GoUpAsync();
        Assert.Equal(2, await _radio.GetNavDepthAsync());
        await _radio.GoToRootAsync();
        Assert.Equal(0, await _radio.GetNavDepthAsync());
    }

    [Fact]
    public async Task Navigation_RecoversAfterModeChangeOnTheRadio()
    {
        await _radio.GetPresetsAsync();
        _server.ChangeModeLocally(3); // DAB, switches navigation off
        var presets = await _radio.GetPresetsAsync();
        Assert.Equal("DAB One", presets[0].Name);
    }

    [Fact]
    public async Task Session_IsRecreatedWhenTakenOver()
    {
        await _radio.GetStatusAsync();
        var first = _radio.Client.SessionId;
        _server.StealSession();
        var status = await _radio.GetStatusAsync();
        Assert.True(status.Power);
        Assert.NotEqual(first, _radio.Client.SessionId);
    }

    [Fact]
    public async Task TogglePlay_LiveStreamStops_TrackPauses()
    {
        await _radio.TogglePlayAsync(PlayState.Playing); // internet radio: pause refused → stop
        Assert.Equal(PlayState.Stopped, (await _radio.GetStatusAsync()).State);
        await _radio.TogglePlayAsync(PlayState.Stopped);
        Assert.Equal(PlayState.Playing, (await _radio.GetStatusAsync()).State);

        await _radio.SetModeAsync(2); // music player
        await _radio.TogglePlayAsync(PlayState.Playing);
        var status = await _radio.GetStatusAsync();
        Assert.Equal(PlayState.Paused, status.State);
        Assert.Equal(TimeSpan.FromMinutes(3), status.Duration);
    }

    [Fact]
    public async Task NextPrevious_ChangeStation()
    {
        _server.PlayCapsSupported = false; // a live stream cannot skip on real radios
        await _radio.ControlAsync(PlayCommand.Next);
        Assert.Equal("Classic Hits 80s", _server.PlayName);
        await _radio.ControlAsync(PlayCommand.Previous);
        await _radio.ControlAsync(PlayCommand.Previous);
        Assert.Equal("Rock Garage", _server.PlayName);
    }

    [Fact]
    public async Task UnknownNode_GivesFsapiStatus()
    {
        var ex = await Assert.ThrowsAsync<FsapiException>(() => _radio.Client.GetAsync("netRemote.does.not.exist"));
        Assert.Equal(FsapiStatus.NodeDoesNotExist, ex.Status);
        Assert.Null(ex.HttpStatus);
    }

    [Fact]
    public async Task ProbeHost_FindsRadio_AndRejectsOtherServers()
    {
        var found = await RadioDiscovery.ProbeHostAsync($"localhost:{_server.Port}");
        Assert.NotNull(found);
        Assert.Equal("Fake Radio", found!.Name);
        Assert.Equal(new Uri(_server.BaseUrl, "fsapi"), found.FsapiUrl);

        Assert.Null(await RadioDiscovery.ProbeHostAsync($"localhost:{FreePort()}"));
    }

    [Fact]
    public async Task Eq_IsListedAndSet()
    {
        var eq = await _radio.GetEqPresetsAsync();
        var rock = eq.Single(e => e.Label == "Rock");
        await _radio.SetEqPresetAsync(rock.Key);
        Assert.Equal(rock.Key, (await _radio.GetStatusAsync()).EqPreset);
    }

    [Fact]
    public async Task SleepTimer_IsSetReadAndSwitchedOff()
    {
        Assert.Equal(0, (await _radio.GetStatusAsync()).SleepSeconds);
        await _radio.SetSleepAsync(30 * 60);
        var left = (await _radio.GetStatusAsync()).SleepSeconds;
        Assert.InRange(left, 30 * 60 - 5, 30 * 60);
        await _radio.SetSleepAsync(0);
        Assert.Equal(0, _server.SleepSeconds);
    }

    [Fact]
    public async Task SleepTimer_PutsRadioIntoStandby()
    {
        await _radio.SetSleepAsync(1);
        await Task.Delay(1300);
        Assert.False((await _radio.GetStatusAsync()).Power);
    }

    [Fact]
    public async Task Clock_IsReadAndSet()
    {
        var clock = await _radio.GetClockAsync();
        Assert.NotNull(clock);
        Assert.True(clock!.Is24Hour);
        Assert.Equal(3600, clock.UtcOffsetSeconds);
        Assert.False(clock.Dst);
        Assert.NotNull(clock.LocalTime);
        Assert.InRange((clock.LocalTime!.Value - DateTime.UtcNow.AddHours(1)).Duration().TotalSeconds, 0, 5);

        var sources = await _radio.GetClockSourcesAsync();
        Assert.Equal(new[] { "DAB", "FM", "NETWORK", "NO_UPDATE" }, sources.Select(s => s.Id));
        Assert.Equal(sources.Single(s => s.Id == "NETWORK").Key, clock.Source);

        await _radio.SetClock24HourAsync(false);
        await _radio.SetClockSourceAsync(sources.Single(s => s.Id == "DAB").Key);
        await _radio.SetUtcOffsetAsync(-5 * 3600);
        await _radio.SetDstAsync(true);
        clock = await _radio.GetClockAsync();
        Assert.False(clock!.Is24Hour);
        Assert.Equal(0, clock.Source);
        Assert.Equal(-5 * 3600, clock.UtcOffsetSeconds);
        Assert.True(clock.Dst);
        Assert.Equal(-18000, _server.UtcOffset);
    }

    [Fact]
    public async Task Clock_IsNull_AndSleepMissing_WithoutClock()
    {
        _server.ClockSupported = false;
        Assert.Null(await _radio.GetClockAsync());
        Assert.Empty(await _radio.GetClockSourcesAsync());
        Assert.Equal(-1, (await _radio.GetStatusAsync()).SleepSeconds);
    }

    [Theory]
    [InlineData("20261115", "120545", "2026-11-15T12:05:45")]
    [InlineData("20261115", "", null)]
    [InlineData("2026111", "120545", null)]
    public void ParseClock_ReadsRadioFormat(string date, string time, string? expected) =>
        Assert.Equal(expected is null ? null : DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            Radio.ParseClock(date, time));

    [Fact]
    public async Task Power_RefusedButCarriedOut_CountsAsDone()
    {
        _radio.PowerCheckDelay = TimeSpan.FromMilliseconds(10);
        _server.PowerAnswersFail = true;
        await _radio.SetPowerAsync(false);
        Assert.False(_server.Power);
        await _radio.SetPowerAsync(true);
        Assert.True(_server.Power);
    }

    [Fact]
    public async Task Power_ReallyRefused_IsReported()
    {
        _radio.PowerCheckDelay = TimeSpan.FromMilliseconds(10);
        _server.PowerRefused = true;
        var ex = await Assert.ThrowsAsync<FsapiException>(() => _radio.SetPowerAsync(false));
        Assert.Equal(FsapiStatus.Fail, ex.Status);
        Assert.True(_server.Power);
    }

    [Fact]
    public async Task PlayControl_RefusedButCarriedOut_CountsAsDone()
    {
        _radio.PowerCheckDelay = TimeSpan.FromMilliseconds(10);
        _server.ControlAnswersFail = true;
        _server.StopTogglesLiveStream = false; // plain play after stop
        await _radio.ControlAsync(PlayCommand.Stop);
        Assert.Equal(PlayState.Stopped, await _radio.GetPlayStateAsync());
        await _radio.ControlAsync(PlayCommand.Play);
        Assert.Equal(PlayState.Playing, await _radio.GetPlayStateAsync());
    }

    [Fact]
    public async Task TogglePlay_UsesCurrentState_NotThePolledOne()
    {
        await _radio.ControlAsync(PlayCommand.Stop);
        // The last poll still said "playing": the toggle must play, not pause.
        await _radio.TogglePlayAsync(PlayState.Playing);
        Assert.Equal(PlayState.Playing, await _radio.GetPlayStateAsync());
    }

    [Fact]
    public async Task PlayCaps_LiveStreamCanStopOnly_DabCanOnlySkip()
    {
        var ir = await _radio.GetStatusAsync();
        Assert.Equal(PlayCaps.Stop | PlayCaps.AddPreset, ir.Caps);
        Assert.False(ir.Can(PlayCaps.Pause));
        Assert.True(ir.Can(PlayCaps.Stop));

        await _radio.SetModeAsync(3); // DAB
        var dab = await _radio.GetStatusAsync();
        Assert.False(dab.Can(PlayCaps.Stop));
        Assert.True(dab.Can(PlayCaps.SkipNext | PlayCaps.SkipPrevious));
        await Assert.ThrowsAsync<FsapiException>(() => _radio.Client.SetAsync(Nodes.PlayControl, (long)PlayCommand.Stop));

        await _radio.SetModeAsync(2); // music player
        Assert.True((await _radio.GetStatusAsync()).Can(PlayCaps.Transport));
    }

    [Fact]
    public async Task PlayCaps_MissingOnOldFirmware_AllowsEverything()
    {
        _server.PlayCapsSupported = false;
        var status = await _radio.GetStatusAsync();
        Assert.Null(status.Caps);
        Assert.True(status.Can(PlayCaps.Transport));
    }

    [Fact]
    public async Task StartPlayback_LiveStream_SendsStopAsToggle_LikeUndok()
    {
        await _radio.ControlAsync(PlayCommand.Stop);
        Assert.Equal(PlayState.Stopped, await _radio.GetPlayStateAsync());
        await _radio.Client.SetAsync(Nodes.PlayControl, (long)PlayCommand.Play);
        Assert.Equal(PlayState.Stopped, await _radio.GetPlayStateAsync()); // play alone is ignored

        _server.Log.Clear();
        await _radio.TogglePlayAsync(PlayState.Stopped);
        Assert.Equal(PlayState.Playing, await _radio.GetPlayStateAsync());
        Assert.DoesNotContain(_server.Log, l => l.StartsWith("/fsapi/SET/netRemote.play.control") && l.Contains("value=1"));
    }

    [Fact]
    public async Task StartPlayback_PlayIgnoredWithoutCaps_FallsBackToStop()
    {
        _radio.PowerCheckDelay = TimeSpan.FromMilliseconds(10);
        _server.PlayCapsSupported = false;
        await _radio.ControlAsync(PlayCommand.Stop);
        await _radio.TogglePlayAsync(PlayState.Stopped);
        Assert.Equal(PlayState.Playing, await _radio.GetPlayStateAsync());
    }

    [Fact]
    public async Task StartPlayback_NormalRadio_SendsPlayOnly()
    {
        _radio.PowerCheckDelay = TimeSpan.FromMilliseconds(10);
        _server.StopTogglesLiveStream = false;
        _server.PlayCapsSupported = false;
        await _radio.ControlAsync(PlayCommand.Stop);
        await _radio.TogglePlayAsync(PlayState.Stopped);
        Assert.Equal(PlayState.Playing, await _radio.GetPlayStateAsync());
        Assert.Single(_server.Log, l => l.StartsWith("/fsapi/SET/netRemote.play.control") && l.Contains("value=0"));
    }

    [Fact]
    public async Task Status_ReadsTheRadiosErrorText()
    {
        Assert.Equal("", (await _radio.GetStatusAsync()).ErrorText);
        _server.PlayErrorText = "Stream not available ";
        Assert.Equal("Stream not available", (await _radio.GetStatusAsync()).ErrorText);
    }
}
