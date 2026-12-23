using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using Xunit;
using Xunit.Abstractions;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// The mods that lie in the folder of a player and are not started: the colony runs, and the mod menu puts them in
/// and takes them out again. The manifest, the mods and the game assemblies are those of the published folder; the
/// engine is that of this test, because the window has no way yet to be told by a program.
/// </summary>
public sealed class OptionalModTests(ITestOutputHelper output)
{
    private const string Weather = "dualfrontier.weather";
    private const string Contracts = "dualfrontier.weather.contracts";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    [PublishedFact(PublishedKind.Player)]
    public void Weather_IsFoundAndOff_GoesIntoTheRunningColony_AndOutOfIt()
    {
        string folder = PublishedFolder.Of(PublishedKind.Player).Path;
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            DistributionAssemblies.PathFor(folder, name.Name) is { } path ? context.LoadFromAssemblyPath(path) : null;
        var bridge = new PresentationBridge();
        DistributionManifest manifest = DistributionManifestLoader.Load(Path.Combine(folder, "game.manifest.json"));
        using EngineSession session = EngineComposer.CreateSession(bridge, manifest, folder);
        var screen = new Screen(session, bridge, output);
        session.Start.Warnings.Should().BeEmpty();
        session.Start.Problems.Should().BeEmpty();
        session.Loop.SetSpeed(3);
        session.Loop.Start();
        screen.DrawUntil(() => session.Loop.Tick > 10, "tick");

        // Off, and with the reason why the rest cannot be switched.
        screen.Open();
        Dictionary<string, EditableModInfo> rows = screen.Rows();
        rows[Weather].IsCurrentlyActive.Should().BeFalse();
        rows[Weather].Switch.IsPossible.Should().BeTrue();
        rows[Weather].Switch.Others.Should().Equal(Contracts);
        rows.Values.Where(row => row.CanToggle).Select(row => row.ModId).Should().BeEquivalentTo(Weather, Contracts);
        rows.Values.Where(row => !row.CanToggle).Should().OnlyContain(row => row.IsRoot && row.IsCurrentlyActive);

        // In: the colour of the scene changes only when the system of the mod has ticked through its period.
        session.Controller.Toggle(Weather, withOthers: true).Should().Be(ToggleResult.Toggled);
        screen.Commit("in").NewlyActiveModIds.Should().Equal(Weather);
        LoadContexts().Should().Be(1);
        screen.DrawUntil(() => screen.Tint?.Strength > 0, "show a weather");

        // Out: the colour goes with it, and its load context is collected.
        screen.Open();
        screen.Rows()[Contracts].Switch.Obstacles[0].Kind.Should().Be(SwitchObstacleKind.SharedBase);
        session.Controller.Toggle(Weather).Should().Be(ToggleResult.Toggled);
        CommitResult taken = screen.Commit("out");
        taken.NewlyInactiveModIds.Should().Equal(Weather);
        taken.Warnings.Should().BeEmpty();
        LoadContexts().Should().Be(0);
        long tick = session.Loop.Tick;
        screen.DrawUntil(() => session.Loop.Tick > tick + 10, "go on without it");
        screen.Tint!.Strength.Should().Be(0);
        session.ReadFaults().Should().BeEmpty();
    }

    private static int LoadContexts() => AssemblyLoadContext.All.Count(context => context.Name == Weather);

    /// <summary>The main thread of a game without its picture: a frame drains the bridge and goes on with the menu.</summary>
    private sealed class Screen(EngineSession session, PresentationBridge bridge, ITestOutputHelper output)
    {
        public AmbientTintCommand? Tint { get; private set; }

        public void Open()
        {
            session.Controller.BeginEditing();
            DrawUntil(() => session.Controller.State == ModMenuState.Editing, "open the menu", "menu");
        }

        public Dictionary<string, EditableModInfo> Rows()
            => session.Controller.GetEditableState().ToDictionary(row => row.ModId);

        public CommitResult Commit(string which)
        {
            session.Controller.BeginCommit().Should().BeTrue();
            DrawUntil(() => session.Controller.State != ModMenuState.Committing, "commit", $"commit {which}");
            CommitResult result = session.Controller.LastCommit!;
            result.Success.Should().BeTrue(string.Join("; ", result.Errors));
            return result;
        }

        public void DrawUntil(Func<bool> done, string what, string? measured = null)
        {
            Stopwatch clock = Stopwatch.StartNew();
            var longest = new Dictionary<string, double>();
            while (!done())
            {
                clock.Elapsed.Should().BeLessThan(Patience, $"the game has to {what}");
                string step = session.Controller.Progress?.Step.Stage.ToString() ?? session.Controller.State.ToString();
                long start = Stopwatch.GetTimestamp();
                session.Controller.Update();
                double held = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                longest[step] = Math.Max(held, longest.GetValueOrDefault(step));
                bridge.DrainCommands(command =>
                {
                    if (command is AmbientTintCommand tint)
                        Tint = tint;
                });
                Thread.Sleep(1);
            }

            if (measured is not null)
            {
                output.WriteLine($"{measured}: {clock.Elapsed.TotalMilliseconds:F0} ms; longest hold of a frame: " +
                    string.Join(", ", longest.Select(step => $"{step.Key} {step.Value:F1} ms")));
            }
        }
    }
}
