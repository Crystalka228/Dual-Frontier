using System;
using System.Collections.Generic;
using System.IO;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Which of the watched mods have other files on the disk than those they were loaded from, for the mod menu. A call
/// of <see cref="Look"/> looks at one mod, and each mod at most once a second, so that an open menu can call it in
/// every frame. A look asks only for the length and the time of the assembly and the manifest; the files are read
/// and hashed when those are new and have stood still from one look to the next, so that a file that is still being
/// written is not judged. A file that was only touched, or written again with the same bytes, is no new version.
/// Another manifest is one by itself, also when the assembly is gone, because it can name another assembly. An
/// assembly that is gone beside the manifest of before gives no mark, and neither does a mod without a manifest: there
/// is nothing to load.
/// </summary>
internal sealed class DiskVersions
{
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(1);

    private readonly Func<string, ModFileStamp?> _stampOf;
    private readonly TimeProvider _clock;
    private readonly IModFiles _files;
    private List<Watched> _watched = new();
    private int _next;

    /// <param name="stampOf">The files a mod was loaded from; null for a mod that has none.</param>
    /// <param name="clock">Times the looks; the clock of the system when null.</param>
    /// <param name="files">The disk; that of the system when null.</param>
    public DiskVersions(Func<string, ModFileStamp?> stampOf, TimeProvider? clock = null, IModFiles? files = null)
    {
        _stampOf = stampOf ?? throw new ArgumentNullException(nameof(stampOf));
        _clock = clock ?? TimeProvider.System;
        _files = files ?? new SystemFiles();
    }

    /// <summary>Grows when a mark comes or goes, and when a marked mod has yet other files.</summary>
    public long Revision { get; private set; }

    /// <summary>
    /// Takes the mods to look at, in place of those of before. What is known of a mod stays while its files are those
    /// of the same load; a mod that was loaded from other bytes, or is not named any more, loses its mark.
    /// </summary>
    public void Watch(IReadOnlyCollection<string> modIds)
    {
        if (modIds is null) throw new ArgumentNullException(nameof(modIds));
        var watched = new List<Watched>(modIds.Count);
        foreach (string modId in modIds)
        {
            if (_stampOf(modId) is not { } stamp)
                continue;
            Watched? known = Find(modId);
            watched.Add(known is not null && known.Stamp == stamp ? known : new Watched(modId, stamp));
        }

        bool lostAMark = false;
        foreach (Watched before in _watched)
            lostAMark |= before.IsMarked && !watched.Contains(before);
        _watched = watched;
        _next = 0;
        if (lostAMark)
            Revision++;
    }

    /// <summary>Looks at the next mod that was not looked at in the last second; does nothing when there is none.</summary>
    public void Look()
    {
        for (int i = 0; i < _watched.Count; i++)
        {
            int at = (_next + i) % _watched.Count;
            Watched mod = _watched[at];
            if (mod.LookedAt is { } last && _clock.GetElapsedTime(last) < BetweenLooks)
                continue;

            _next = at + 1;
            mod.LookedAt = _clock.GetTimestamp();
            LookAt(mod);
            return;
        }
    }

    /// <summary>Whether the files of the mod were last seen to hold another version than the one it was loaded from.</summary>
    public bool HasNewVersion(string modId) => Find(modId) is { IsMarked: true };

    private Watched? Find(string modId)
    {
        foreach (Watched mod in _watched)
        {
            if (string.Equals(mod.ModId, modId, StringComparison.Ordinal))
                return mod;
        }
        return null;
    }

    private void LookAt(Watched mod)
    {
        (long Length, DateTime WrittenUtc)? assembly = _files.Look(mod.Stamp.AssemblyPath);
        if (_files.Look(mod.Stamp.ManifestPath) is not { } manifest)
        {
            mod.Seen = null;
            mod.Read = null;
            Mark(mod, null);
            return;
        }

        var sight = new Sight(assembly, manifest);
        bool standsStill = mod.Seen == sight;
        mod.Seen = sight;
        if (!standsStill || mod.Read == sight)
            return;

        // A file that cannot be read now leaves Read as it was, so that the next look tries again.
        string? assemblyHash = null;
        if (assembly is not null && (assemblyHash = _files.Hash(mod.Stamp.AssemblyPath)) is null
            || _files.Hash(mod.Stamp.ManifestPath) is not { } manifestHash)
            return;

        mod.Read = sight;
        bool isNew = manifestHash != mod.Stamp.ManifestHash
            || (assemblyHash is not null && assemblyHash != mod.Stamp.AssemblyHash);
        Mark(mod, isNew ? new Version(assemblyHash, manifestHash) : null);
    }

    private void Mark(Watched mod, Version? version)
    {
        if (mod.NewVersion == version)
            return;
        mod.NewVersion = version;
        Revision++;
    }

    /// <summary>What one look saw of the two files; the assembly can be gone.</summary>
    private readonly record struct Sight(
        (long Length, DateTime WrittenUtc)? Assembly, (long Length, DateTime WrittenUtc) Manifest);

    /// <summary>The hashes of the files of a newer version; that of the assembly is null when it is gone.</summary>
    private readonly record struct Version(string? AssemblyHash, string ManifestHash);

    /// <summary>One mod that is looked at.</summary>
    private sealed class Watched(string modId, ModFileStamp stamp)
    {
        public string ModId { get; } = modId;
        public ModFileStamp Stamp { get; } = stamp;

        /// <summary>The time of the last look; null before the first one.</summary>
        public long? LookedAt { get; set; }

        /// <summary>What the last look saw; null before it, and when the manifest was gone.</summary>
        public Sight? Seen { get; set; }

        /// <summary>The files as they were when they were last read; null until then.</summary>
        public Sight? Read { get; set; }

        /// <summary>What lies there in place of what was loaded; null when it is the same or cannot be loaded.</summary>
        public Version? NewVersion { get; set; }

        public bool IsMarked => NewVersion is not null;
    }

    /// <summary>The disk of the system.</summary>
    private sealed class SystemFiles : IModFiles
    {
        // One object for each file, asked anew: an open menu that sees no change takes no memory.
        private readonly Dictionary<string, FileInfo> _files = new(StringComparer.Ordinal);

        public (long Length, DateTime WrittenUtc)? Look(string path)
        {
            if (!_files.TryGetValue(path, out FileInfo? file))
                _files.Add(path, file = new FileInfo(path));
            file.Refresh();
            return file.Exists ? (file.Length, file.LastWriteTimeUtc) : null;
        }

        public string? Hash(string path)
        {
            try
            {
                return ModFileStamp.HashOf(File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
