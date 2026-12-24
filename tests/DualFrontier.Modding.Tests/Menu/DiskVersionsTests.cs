using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The look for a newer version of a loaded mod on the disk (<see cref="DiskVersions"/>): when a mark comes and
/// goes, and what the look costs. Each case but the last ones runs over a disk and a clock of the test.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class DiskVersionsTests
{
    private const string First = "tests.disk.first";
    private const string Second = "tests.disk.second";
    private const string Third = "tests.disk.third";

    [Fact]
    public void ATouchedFile_IsNoNewVersion()
    {
        var disk = new Watching(First);
        disk.Rounds(3);

        disk.Files.Touch(AssemblyOf(First));
        disk.Files.Touch(ManifestOf(First));
        disk.Rounds(3);

        disk.Versions.HasNewVersion(First).Should().BeFalse("the bytes are those that run");
        disk.Versions.Revision.Should().Be(0);
        disk.Files.Hashes.Should().Be(4, "both files are read once at first and once after the touch");
    }

    [Fact]
    public void AFileThatStandsStill_IsReadOnce()
    {
        var disk = new Watching(First);

        disk.Rounds(10);

        disk.Files.Hashes.Should().Be(2);
    }

    [Fact]
    public void AFileThatIsStillWritten_IsNotMarkedYet()
    {
        var disk = new Watching(First);
        disk.Rounds(2);

        for (int length = 2; length < 7; length++)
        {
            disk.Files.Put(AssemblyOf(First), "half", length);
            disk.Rounds(1);
            disk.Versions.HasNewVersion(First).Should().BeFalse("it has not stood still");
        }
        disk.Files.Hashes.Should().Be(2, "nothing is read while it changes");

        disk.Rounds(1);

        disk.Versions.HasNewVersion(First).Should().BeTrue();
        disk.Versions.Revision.Should().Be(1);
    }

    [Fact]
    public void OtherBytes_AreMarked()
    {
        var disk = new Watching(First, Second);
        disk.Files.Put(AssemblyOf(First), "rebuilt", length: 2);

        disk.Rounds(1);
        disk.Versions.HasNewVersion(First).Should().BeFalse("one look does not tell that it stands still");
        disk.Rounds(1);

        disk.Versions.HasNewVersion(First).Should().BeTrue("it was rebuilt before the first look");
        disk.Versions.HasNewVersion(Second).Should().BeFalse();
        disk.Versions.Revision.Should().Be(1);

        disk.Files.Put(AssemblyOf(First), BuiltHash, length: 3);
        disk.Rounds(1);
        disk.Versions.HasNewVersion(First).Should().BeTrue("the mark stays until the new file has stood still");
        disk.Rounds(1);

        disk.Versions.HasNewVersion(First).Should().BeFalse("the bytes that run are back");
        disk.Versions.Revision.Should().Be(2);
    }

    [Fact]
    public void AChangedManifest_IsMarked()
    {
        var disk = new Watching(First);
        disk.Rounds(2);

        disk.Files.Put(ManifestOf(First), "edited", length: 2);
        disk.Rounds(2);

        disk.Versions.HasNewVersion(First).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileThatIsGone_IsNotMarked(bool theAssembly)
    {
        string path = theAssembly ? AssemblyOf(First) : ManifestOf(First);
        var disk = new Watching(First);
        disk.Files.Put(AssemblyOf(First), "rebuilt", length: 2);
        disk.Rounds(2);
        disk.Versions.HasNewVersion(First).Should().BeTrue();

        Action bringBack = disk.Files.Delete(path);
        disk.Rounds(3);

        disk.Versions.HasNewVersion(First).Should().BeFalse();
        disk.Versions.Revision.Should().Be(2);

        bringBack();
        disk.Rounds(2);
        disk.Versions.HasNewVersion(First).Should().BeTrue("the very file is back, with its length and time");
    }

    /// <summary>The entry assembly has another name in it, and the old one is not there any more.</summary>
    [Fact]
    public void AnotherManifest_IsMarkedAlsoWithoutTheAssemblyOfBefore()
    {
        var disk = new Watching(First);
        disk.Rounds(2);

        disk.Files.Delete(AssemblyOf(First));
        disk.Files.Put(ManifestOf(First), "edited", length: 2);
        disk.Rounds(2);

        disk.Versions.HasNewVersion(First).Should().BeTrue();
        disk.Versions.Revision.Should().Be(1);

        disk.Files.Delete(ManifestOf(First));
        disk.Rounds(1);
        disk.Versions.HasNewVersion(First).Should().BeFalse("without a manifest it is no mod");
    }

    /// <summary>The menu judges by the manifest it has read, so it has to hear of the next one too.</summary>
    [Fact]
    public void YetAnotherVersion_MovesTheRevision_AndTheMarkStays()
    {
        var disk = new Watching(First);
        disk.Files.Put(ManifestOf(First), "second", length: 2);
        disk.Rounds(2);
        disk.Versions.Revision.Should().Be(1);

        disk.Files.Touch(ManifestOf(First));
        disk.Rounds(3);
        disk.Versions.Revision.Should().Be(1, "it is the same version");

        disk.Files.Put(ManifestOf(First), "third", length: 3);
        disk.Rounds(2);

        disk.Versions.Revision.Should().Be(2);
        disk.Versions.HasNewVersion(First).Should().BeTrue();
    }

    [Fact]
    public void AFileThatCannotBeRead_IsReadAtALaterLook()
    {
        var disk = new Watching(First);
        disk.Files.Put(AssemblyOf(First), hash: null, length: 2);
        disk.Rounds(3);
        disk.Versions.HasNewVersion(First).Should().BeFalse();

        disk.Files.Allow(AssemblyOf(First), "rebuilt");
        disk.Rounds(1);

        disk.Versions.HasNewVersion(First).Should().BeTrue();
    }

    [Fact]
    public void OneModALook_AndEachModOnceASecond()
    {
        var disk = new Watching(First, Second, Third);
        disk.Clock.Advance(TimeSpan.FromSeconds(1));

        foreach (string modId in new[] { First, Second, Third })
        {
            disk.Files.Looked.Clear();
            disk.Versions.Look();
            disk.Files.Looked.Should().Equal(AssemblyOf(modId), ManifestOf(modId));
        }
        disk.Files.Looked.Clear();
        disk.Versions.Look();
        disk.Clock.Advance(TimeSpan.FromMilliseconds(999));
        disk.Versions.Look();
        disk.Files.Looked.Should().BeEmpty("each of them was looked at less than a second ago");

        disk.Clock.Advance(TimeSpan.FromMilliseconds(1));
        disk.Versions.Look();

        disk.Files.Looked.Should().Equal(AssemblyOf(First), ManifestOf(First));
    }

    [Fact]
    public void AModThatIsLoadedAnew_OrLeaves_LosesItsMark()
    {
        var disk = new Watching(First, Second);
        disk.Files.Put(AssemblyOf(First), "rebuilt", length: 2);
        disk.Files.Put(AssemblyOf(Second), "rebuilt", length: 2);
        disk.Rounds(2);
        long revision = disk.Versions.Revision;

        disk.Versions.Watch([First, Second]);
        disk.Versions.HasNewVersion(First).Should().BeTrue("it is the same load");
        disk.Versions.Revision.Should().Be(revision);

        disk.Stamps[First] = StampOf(First) with { AssemblyHash = "rebuilt" };
        disk.Versions.Watch([First, Second]);

        disk.Versions.HasNewVersion(First).Should().BeFalse("the new load runs what lies there");
        disk.Versions.HasNewVersion(Second).Should().BeTrue();
        disk.Versions.Revision.Should().Be(revision + 1);

        disk.Versions.Watch([First]);

        disk.Versions.HasNewVersion(Second).Should().BeFalse("it is not loaded any more");
        disk.Versions.Revision.Should().Be(revision + 2);
    }

    [Fact]
    public void AModWithoutFiles_IsNotLookedAt()
    {
        var disk = new Watching(First);
        disk.Versions.Watch(["tests.disk.of-memory"]);

        disk.Rounds(3);

        disk.Files.Looked.Should().BeEmpty();
        disk.Versions.HasNewVersion("tests.disk.of-memory").Should().BeFalse();
    }

    /// <summary>The loader and the look have to hash alike, which only real files show.</summary>
    [Fact]
    public void TheFilesThatWereLoaded_AreMarkedOnlyWhenOtherBytesLieThere()
    {
        using var mods = new DiskMenu();
        mods.Start(MenuHarness.Manifest(First));
        var clock = new ManualClock();
        var versions = new DiskVersions(mods.Engine.Pipeline.StampOf, clock);
        versions.Watch([First]);
        string assembly = Path.Combine(mods.PathOf(First), First + ".dll");

        LookTwice(versions, clock);
        versions.HasNewVersion(First).Should().BeFalse("nothing was written since the load");
        File.SetLastWriteTimeUtc(assembly, DateTime.UtcNow.AddMinutes(1));
        LookTwice(versions, clock);
        versions.HasNewVersion(First).Should().BeFalse("it was only touched");

        new WrittenAssembly(First).WithEntryPoint(First + ".Newer").SaveTo(mods.PathOf(First));
        LookTwice(versions, clock);
        versions.HasNewVersion(First).Should().BeTrue();

        File.Delete(assembly);
        LookTwice(versions, clock);
        versions.HasNewVersion(First).Should().BeFalse();
    }

    [Fact]
    public void ALookThatFindsNothingNew_TakesNoMemory()
    {
        using var mods = new DiskMenu();
        mods.Start(MenuHarness.Manifest(First));
        var clock = new ManualClock();
        var versions = new DiskVersions(mods.Engine.Pipeline.StampOf, clock);
        versions.Watch([First]);
        LookTwice(versions, clock);
        TimeSpan second = TimeSpan.FromSeconds(1);

        // Every round asks the disk again. The least of them, because the first runs of a method can cost more.
        long least = long.MaxValue;
        for (int i = 0; i < 50 && least > 0; i++)
        {
            clock.Advance(second);
            long before = GC.GetAllocatedBytesForCurrentThread();
            versions.Look();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        least.Should().Be(0);
    }

    private const string BuiltHash = "built";

    private static string AssemblyOf(string modId) => $"/mods/{modId}/{modId}.dll";

    private static string ManifestOf(string modId) => $"/mods/{modId}/mod.manifest.json";

    internal static ModFileStamp StampOf(string modId) => new(AssemblyOf(modId), BuiltHash, ManifestOf(modId), BuiltHash);

    private static void LookTwice(DiskVersions versions, ManualClock clock)
    {
        for (int i = 0; i < 2; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            versions.Look();
        }
    }

    /// <summary>A clock that the test moves.</summary>
    internal sealed class ManualClock : TimeProvider
    {
        private long _elapsed;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _elapsed;

        public void Advance(TimeSpan by) => _elapsed += by.Ticks;
    }

    /// <summary>A disk of the test: a file has a length, a time of the last write and the hash of its bytes.</summary>
    internal sealed class FakeFiles : IModFiles
    {
        private readonly Dictionary<string, ((long Length, DateTime WrittenUtc) Seen, string? Hash)> _files =
            new(StringComparer.Ordinal);
        private DateTime _now = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>The paths that were asked for their length and time, in order.</summary>
        public List<string> Looked { get; } = new();

        /// <summary>How often a file was read for its hash.</summary>
        public int Hashes { get; private set; }

        /// <summary>Writes a file; one without a hash cannot be read.</summary>
        public void Put(string path, string? hash, long length = 1)
            => _files[path] = ((length, _now = _now.AddSeconds(1)), hash);

        /// <summary>Writes the same bytes again.</summary>
        public void Touch(string path) => Put(path, _files[path].Hash, _files[path].Seen.Length);

        /// <summary>Lets a file be read, which changes neither its length nor its time.</summary>
        public void Allow(string path, string hash) => _files[path] = (_files[path].Seen, hash);

        /// <summary>Takes a file away; what it returns brings the very file back, as a move there and back does.</summary>
        public Action Delete(string path)
        {
            var file = _files[path];
            _files.Remove(path);
            return () => _files[path] = file;
        }

        public (long Length, DateTime WrittenUtc)? Look(string path)
        {
            Looked.Add(path);
            return _files.TryGetValue(path, out var file) ? file.Seen : null;
        }

        public string? Hash(string path)
        {
            Hashes++;
            return _files.TryGetValue(path, out var file) ? file.Hash : null;
        }
    }

    /// <summary>A look over the mods that the test names, each loaded from the files that lie on its disk.</summary>
    private sealed class Watching
    {
        private readonly int _count;

        public Watching(params string[] modIds)
        {
            _count = modIds.Length;
            foreach (string modId in modIds)
            {
                Stamps.Add(modId, StampOf(modId));
                Files.Put(AssemblyOf(modId), BuiltHash);
                Files.Put(ManifestOf(modId), BuiltHash);
            }
            Versions = new DiskVersions(modId => Stamps.GetValueOrDefault(modId), Clock, Files);
            Versions.Watch(modIds);
        }

        public Dictionary<string, ModFileStamp> Stamps { get; } = new(StringComparer.Ordinal);
        public FakeFiles Files { get; } = new();
        public ManualClock Clock { get; } = new();
        public DiskVersions Versions { get; }

        /// <summary>Looks at each mod once, a second after the last time.</summary>
        public void Rounds(int rounds)
        {
            for (int round = 0; round < rounds; round++)
            {
                Clock.Advance(TimeSpan.FromSeconds(1));
                for (int i = 0; i < _count; i++)
                    Versions.Look();
            }
        }
    }
}
