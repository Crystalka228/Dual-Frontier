using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Replies;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The picture of the published game: a fixed number of ticks from the fixed seeds of the game manifest, on the
/// software driver. How to renew the reference stands in the MODULE.md of the distribution.
/// </summary>
public sealed class PictureTests
{
    private const int Ticks = 60;

    /// <summary>
    /// A pixel of the window is then exactly five texels of a colonist and its middle the middle of a texel. In the
    /// view the game starts with, the middle of some pixels lies on the edge between two texels, and there two
    /// versions of the driver may choose differently.
    /// </summary>
    private const float Zoom = 0.2f;

    /// <summary>
    /// The rounding of a colour, which is a driver's own affair. No pixel may differ by more: a colonist is about
    /// ten pixels, so a number of free ones would hide it.
    /// </summary>
    private const int Tolerance = 1;

    [PublishedFact(PublishedKind.WithTheBridge, starts: true)]
    public async Task AfterItsFirstTicks_TheGameLooksLikeItsReference()
    {
        using var copy = new GameCopy(PublishedKind.WithTheBridge);
        EngineStart start = await EngineProcess.StartAsync(new EngineProcessOptions
        {
            RunDirectory = copy.Elsewhere,
            // Given as a command, because the client starts a Launcher that it is given in the folder of the game.
            EngineCommand = [DotnetHost.Path, Path.Combine(copy.Folder, LauncherLocator.LauncherDll)],
            Paused = true,
            StartTimeout = TimeSpan.FromMinutes(1),
        });
        start.Started.Should().BeTrue(start.Refusal ?? $"{start.Failure}");
        await using EngineRun run = start.Run!;
        await using DevBridgeClient client = start.Client!;

        SimState stepped = Value(await client.StepAsync(Ticks));
        CameraView first = Value(await client.CameraAsync());
        Value(await client.SetCameraAsync(first.X, first.Y, Zoom));
        FrameImage picture = Value(await client.CaptureFrameAsync());
        EngineStatus status = Value(await client.StatusAsync());
        Value(await client.QuitAsync());
        int? exitCode = await run.WaitForExitAsync(TimeSpan.FromMinutes(1));

        exitCode.Should().Be(0, "it was asked to end");
        stepped.Tick.Should().Be(Ticks);
        picture.Tick.Should().Be(Ticks);
        status.Degraded.Should().BeFalse($"{status.Health}: {string.Join(", ", status.Reasons)}");
        // The start of the camera, which the picture does not show: the middle of the map, and all of its height.
        first.Should().Be(new CameraView(1600, 1600, 0.225f, 1280, 720));
        EqualsTheReference(picture);
    }

    private static void EqualsTheReference(FrameImage picture)
    {
        string directory = Path.Combine(RepositoryFiles.Root, "tests", "DualFrontier.Distribution.Tests", "Published");
        FrameImage reference = FrameImage.LoadPng(Path.Combine(directory, "after-60-ticks.png"));
        ImageComparison comparison = ImageComparison.Compare(reference, picture, Tolerance);
        if (comparison.Matches(maxDifferentPixels: 0))
            return;

        string seen = Path.Combine(AppContext.BaseDirectory, "after-60-ticks.seen.png");
        picture.SavePng(seen);
        comparison.Difference?.SavePng(Path.ChangeExtension(seen, ".difference.png"));
        Assert.Fail($"The picture is not that of the reference: {comparison.Summary}. It is at {seen}");
    }

    private static T Value<T>(BridgeResult<T> answer)
    {
        answer.IsOk.Should().BeTrue(answer.Message);
        return answer.Value!;
    }
}
