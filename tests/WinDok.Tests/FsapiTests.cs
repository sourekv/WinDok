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
}
