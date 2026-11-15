using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using WinDok.Localization;
using Xunit;

namespace WinDok.Tests;

/// <summary>Keeps the per-language dictionaries complete and consistent with each other and with the code.</summary>
public class LanguageTests
{
    public static TheoryData<string> Codes()
    {
        var data = new TheoryData<string>();
        foreach (var language in L.Languages)
            data.Add(language.Code);
        return data;
    }

    [Fact]
    public void LanguageList_IsValid()
    {
        Assert.NotEmpty(L.Languages);
        Assert.Equal(L.Languages.Count, L.Languages.Select(l => l.Code).Distinct().Count());
        Assert.All(L.Languages, l => Assert.False(string.IsNullOrWhiteSpace(l.Name)));
        Assert.True(L.IsSupported(L.FallbackCode));
        Assert.Equal("en", L.FallbackCode);
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void Dictionary_HasSameKeysAsFallback(string code)
    {
        var reference = L.LoadDictionary(L.FallbackCode);
        var dictionary = L.LoadDictionary(code);

        Assert.Empty(reference.Keys.Except(dictionary.Keys));   // missing in this language
        Assert.Empty(dictionary.Keys.Except(reference.Keys));   // unknown extra keys
        Assert.All(dictionary, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"{code}: empty text for {kv.Key}"));
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void Dictionary_HasSamePlaceholdersAsFallback(string code)
    {
        var reference = L.LoadDictionary(L.FallbackCode);
        var dictionary = L.LoadDictionary(code);

        foreach (var (key, text) in reference)
        {
            if (!dictionary.TryGetValue(key, out var translated))
                continue; // reported by the key test
            Assert.True(Placeholders(text).SetEquals(Placeholders(translated)),
                $"{code}: placeholders of '{key}' differ from {L.FallbackCode}");
        }
    }

    [Fact]
    public void EveryTypedMember_HasAKey()
    {
        var dictionary = L.LoadDictionary(L.FallbackCode);
        var skip = new HashSet<string> { nameof(L.Current), nameof(L.FallbackCode), nameof(L.SystemLanguage) };
        var members = typeof(L).GetMembers(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m is PropertyInfo { PropertyType.Name: "String" } ||
                        m is MethodInfo { ReturnType.Name: "String", IsSpecialName: false } mi &&
                        mi.GetParameters().All(p => p.ParameterType == typeof(string) || p.ParameterType == typeof(int)))
            .Select(m => m.Name)
            .Where(n => !skip.Contains(n) && n is not (nameof(L.Get) or nameof(L.Resolve) or nameof(L.PlayState) or nameof(L.DescribeError) or nameof(L.ClockSourceName)))
            .Distinct()
            .ToList();

        Assert.NotEmpty(members);
        Assert.DoesNotContain(members, n => !dictionary.ContainsKey(n));
    }

    [Fact]
    public void EveryKeyUsedInXamlAndCode_Exists()
    {
        var dictionary = L.LoadDictionary(L.FallbackCode);
        var source = Path.Combine(TestsDir(), "..", "..", "src", "WinDok");
        var used = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\{loc:T\s+(?:Key=)?([\w.]+)\}"))
                used.Add(m.Groups[1].Value);
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"L\.Get\(""([\w.]+)""\)"))
                used.Add(m.Groups[1].Value);

        Assert.True(used.Count > 20, $"Only {used.Count} keys found – is the source path right? {source}");
        Assert.DoesNotContain(used, k => !dictionary.ContainsKey(k));
    }

    [Fact]
    public void ComposedKeys_Exist()
    {
        // Keys built at run time (L.PlayState, L.Get("NoPresets") …), which the typed-member test cannot see.
        var keys = Enum.GetValues<WinDok.Fsapi.PlayState>().Select(s => "Play." + s)
            .Concat(new[] { "DAB", "FM", "NETWORK", "NO_UPDATE" }.Select(s => "ClockSource." + s))
            .Concat(new[] { "NoPresets", "NoNavItems", "MenuLanguage", "MenuTheme", "Add", "Save" });
        var dictionary = L.LoadDictionary(L.FallbackCode);
        Assert.DoesNotContain(keys, k => !dictionary.ContainsKey(k));
    }

    [Fact]
    public void Resolve_PrefersSavedThenSystemThenFallback()
    {
        Assert.Equal("cs", L.Resolve("cs"));
        Assert.Equal("en", L.Resolve("en"));
        Assert.Equal(L.SystemLanguage, L.Resolve(null));
        Assert.Equal(L.SystemLanguage, L.Resolve("xx"));
        Assert.True(L.IsSupported(L.SystemLanguage));
    }

    private static HashSet<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{(\w+)\}").Select(m => m.Groups[1].Value).ToHashSet();

    private static string TestsDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
