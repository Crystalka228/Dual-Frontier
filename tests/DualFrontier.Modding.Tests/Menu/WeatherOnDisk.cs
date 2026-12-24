using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Weather;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>A mods folder with the two weather mods in it and nothing else.</summary>
internal sealed class WeatherOnDisk : IModDiscoverer
{
    internal const string Weather = "dualfrontier.weather";
    internal const string Contracts = "dualfrontier.weather.contracts";

    public ModDiscovery Discover() => ModDiscovery.Of(
    [
        new DiscoveredModInfo(
            WeatherHarness.ContractsPath, ModLoader.ReadManifestFromDirectory(WeatherHarness.ContractsPath)),
        new DiscoveredModInfo(
            WeatherHarness.WeatherPath, ModLoader.ReadManifestFromDirectory(WeatherHarness.WeatherPath)),
    ]);
}
