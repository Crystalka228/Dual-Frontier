using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Interop.Tests;

/// <summary>The upward search for the files of the game, and the refusal that names what is missing.</summary>
public sealed class ProgramDirectoryTests : IDisposable
{
    private readonly TempDirectory _temporary = new();
    private readonly string _program;

    public ProgramDirectoryTests()
        => _program = Directory.CreateDirectory(Path.Combine(_temporary.Path, "game", "bin")).FullName;

    public void Dispose() => _temporary.Dispose();

    [Fact]
    public void The_nearest_directory_that_holds_the_marker_wins()
    {
        File.WriteAllText(Path.Combine(_temporary.Path, "marker"), "");
        ProgramDirectory.FindUpwards("marker", File.Exists, out _, _program).Should().Be(_temporary.Path);

        File.WriteAllText(Path.Combine(_temporary.Path, "game", "marker"), "");
        ProgramDirectory.FindUpwards("marker", File.Exists, out IReadOnlyList<string> places, _program)
            .Should().Be(Path.Combine(_temporary.Path, "game"));
        places.Should().Equal(Path.Combine(_program, "marker"), Path.Combine(_temporary.Path, "game", "marker"));
    }

    [Fact]
    public void Without_a_marker_every_place_up_to_the_root_is_named()
    {
        string marker = Path.Combine("assets", Guid.NewGuid().ToString("N"));

        ProgramDirectory.FindUpwards(marker, Directory.Exists, out IReadOnlyList<string> places, _program)
            .Should().BeNull();

        places.Should().StartWith(new[] { Path.Combine(_program, marker), Path.Combine(_temporary.Path, "game", marker) });
        places[^1].Should().Be(Path.Combine(Path.GetPathRoot(_program)!, marker));
    }

    [Fact]
    public void The_search_begins_at_the_program_when_nothing_else_is_said()
    {
        ProgramDirectory.FindUpwards(Guid.NewGuid().ToString("N"), File.Exists, out IReadOnlyList<string> places);

        Path.GetDirectoryName(places[0]).Should().Be(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    }

    [Fact]
    public void A_refusal_is_one_line_whatever_the_system_said()
        => new CannotStartException("the file\nis broken", "unpack\r\nit").Message
            .Should().Be("the file is broken; unpack it");
}
