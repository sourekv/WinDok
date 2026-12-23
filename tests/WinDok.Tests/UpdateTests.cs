using System.Text.Json;
using WinDok.Services;
using Xunit;

namespace WinDok.Tests;

/// <summary>Reading the version of the latest GitHub release.</summary>
public class UpdateTests
{
    [Theory]
    [InlineData("v0.9.0", "0.9.0")]
    [InlineData("0.10.2", "0.10.2")]
    [InlineData("v1.0", "1.0.0")]
    [InlineData("v1.2.3.0", "1.2.3")]
    public void ParseRelease_ReadsTag(string tag, string expected) =>
        Assert.Equal(Version.Parse(expected), UpdateChecker.ParseRelease($$"""{"tag_name":"{{tag}}","name":"x"}"""));

    [Fact]
    public void Versions_AreComparedAsNumbers() =>
        Assert.True(UpdateChecker.ParseRelease("""{"tag_name":"v0.10.0"}""") > UpdateChecker.ParseRelease("""{"tag_name":"v0.9.0"}"""));

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"tag_name":null}""")]
    [InlineData("""{"tag_name":"latest"}""")]
    public void ParseRelease_WithoutVersion_Throws(string json) =>
        Assert.Throws<FormatException>(() => UpdateChecker.ParseRelease(json));

    [Fact]
    public void ParseRelease_NotJson_Throws() =>
        Assert.ThrowsAny<JsonException>(() => UpdateChecker.ParseRelease("<html>"));

    [Fact]
    public void Current_HasThreeParts()
    {
        Assert.True(UpdateChecker.Current > new Version(0, 0, 0));
        Assert.Equal(-1, UpdateChecker.Current.Revision);
    }
}
