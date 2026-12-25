using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Settings;
using Xunit;

namespace DualFrontier.Modding.Tests.Settings;

/// <summary>Which folder the settings lie in, over environments that are tables and never that of this computer.</summary>
public sealed class SettingsPlaceTests
{
    private const string Namespace = "some.game";

    [Theory]
    [InlineData(false, "/x/config", "/h", null, "/x/config", null)]
    [InlineData(false, "/x/config", null, null, "/x/config", null)]
    [InlineData(false, null, "/h", null, "/h", ".config")]
    [InlineData(false, "", "/h", null, "/h", ".config")]
    [InlineData(false, "config", "/h", null, "/h", ".config")]
    [InlineData(false, null, null, null, null, null)]
    [InlineData(false, "config", "h", null, null, null)]
    [InlineData(false, null, null, "/x/appdata", null, null)]
    [InlineData(true, null, null, @"C:\Users\a\AppData\Roaming", @"C:\Users\a\AppData\Roaming", null)]
    [InlineData(true, null, null, "d:/roaming", "d:/roaming", null)]
    [InlineData(true, null, null, @"\\server\share", @"\\server\share", null)]
    [InlineData(true, "/x/config", "/h", null, null, null)]
    [InlineData(true, null, null, @"AppData\Roaming", null, null)]
    [InlineData(true, null, null, "C:", null, null)]
    [InlineData(true, null, null, "C:roaming", null, null)]
    [InlineData(true, null, null, "", null, null)]
    public void TheFolder_IsThatOfTheEnvironment(
        bool isWindows, string? configHome, string? home, string? appData, string? root, string? below)
    {
        var environment = new Dictionary<string, string?>
        {
            ["XDG_CONFIG_HOME"] = configHome,
            ["HOME"] = home,
            ["APPDATA"] = appData,
        };

        string? found = SettingsPlace.DirectoryFor(
            Namespace, name => environment.GetValueOrDefault(name), isWindows);

        string? expected = root is null ? null
            : below is null ? Path.Combine(root, Namespace)
            : Path.Combine(root, below, Namespace);
        found.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData(@"a\b")]
    [InlineData("/etc")]
    [InlineData("a\0b")]
    public void ANamespaceThatIsNoFolderName_HasNoPlace(string saveNamespace)
        => SettingsPlace.DirectoryFor(saveNamespace, _ => "/h", isWindows: false).Should().BeNull();
}
