using System;
using System.Collections.Generic;
using System.Reflection;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Display;

namespace DualFrontier.Core.Modding;

/// <summary>
/// The capability ledger: which owner registered which type, and the capability tokens that follow from it
/// (MOD_OS_ARCHITECTURE section 3.4, the capability registration ledger). A token names its owner,
/// <c>kernel.{verb}:{FQN}</c> or <c>mod.&lt;modId&gt;.{verb}:{FQN}</c>. It starts empty, and stays empty for
/// the kernel, because the engine owns no component or event type.
///
/// <para>
/// An owner needs no capability for a type it registered itself (<see cref="Owns(string, int, string)"/>); the
/// declared capabilities of a manifest are for the types of others.
/// </para>
///
/// <para>
/// The rows are kept for each owner and load, because two loads of a mod stand side by side while it is
/// exchanged. A load that is about to leave is hidden (<see cref="Hide"/>): it is kept whole and answers nobody
/// but itself.
/// </para>
///
/// <para>
/// The pipeline registers each mod when its assembly is loaded and removes a regular mod when it leaves. A
/// shared mod stays registered for the session, because its types stay loaded (section 5.2, the shared
/// ALC).
/// </para>
/// </summary>
internal sealed class KernelCapabilityRegistry
{
    // The tokens of every row that is not hidden. Loads of one owner have tokens in common, so it is counted
    // anew when a row leaves and not reduced by the tokens of that row.
    private readonly HashSet<string> _capabilities = new(StringComparer.Ordinal);

    // Owner namespace ("kernel" | "mod.<modId>") -> its rows, one for each load.
    private readonly Dictionary<string, List<Row>> _rowsByOwner = new(StringComparer.Ordinal);

    /// <summary>
    /// The tokens of all owners, without those of hidden loads.
    /// </summary>
    public IReadOnlySet<string> Capabilities => _capabilities;

    /// <summary>
    /// Returns <see langword="true"/> when the given token is registered by some owner and not hidden.
    /// </summary>
    public bool Provides(string token) => _capabilities.Contains(token);

    /// <summary>
    /// Returns <see langword="true"/> when the token is registered and belongs to the kernel. The
    /// validator asks this and not <see cref="Provides"/>, because a token of a mod counts only for whoever
    /// lists that mod as a dependency (MOD_OS_ARCHITECTURE section 3.5, static check at load time).
    /// </summary>
    public bool ProvidesKernel(string token)
        => token.StartsWith("kernel.", StringComparison.Ordinal) && _capabilities.Contains(token);

    /// <summary>
    /// <see cref="RegisterOwner(string, int, Assembly)"/> for an owner that is loaded once: the kernel, a shared
    /// mod. It is load 0.
    /// </summary>
    public void RegisterOwner(string ownerNamespace, Assembly assembly) => RegisterOwner(ownerNamespace, 0, assembly);

    /// <summary>
    /// Registers, under <paramref name="ownerNamespace"/> (e.g. <c>"kernel"</c> or
    /// <c>"mod.&lt;modId&gt;"</c>) and its load, the capability tokens for every public, concrete
    /// <see cref="IEvent"/> / <c>[ModAccessible]</c> <see cref="IComponent"/> / <c>[Layer]</c>
    /// type in <paramref name="assembly"/>, and records ownership of each such FQN for
    /// self-access. Generic and nested types (FQN containing <c>`</c> or <c>+</c>) are
    /// passed over, and so is a type that does not load. A second registration of the same assembly
    /// under the same owner and load changes nothing.
    /// </summary>
    public void RegisterOwner(string ownerNamespace, int load, Assembly assembly)
    {
        if (ownerNamespace is null) throw new ArgumentNullException(nameof(ownerNamespace));
        if (assembly is null) throw new ArgumentNullException(nameof(assembly));

        Row? row = RowOf(ownerNamespace, load);
        if (row is null)
        {
            row = new Row(load);
            if (!_rowsByOwner.TryGetValue(ownerNamespace, out List<Row>? rows))
                _rowsByOwner[ownerNamespace] = rows = new List<Row>();
            rows.Add(row);
        }

        ScanAssembly(assembly, ownerNamespace, row);
    }

    /// <summary>
    /// Removes the tokens and the ownership records of every load of <paramref name="ownerNamespace"/>. An owner
    /// that never registered is not an error. It is for regular mods only: the types of a shared mod stay
    /// loaded, and without their owner the ledger would be wrong about them.
    /// </summary>
    public void RemoveOwner(string ownerNamespace)
    {
        if (ownerNamespace is null) throw new ArgumentNullException(nameof(ownerNamespace));

        if (_rowsByOwner.Remove(ownerNamespace))
            CollectCapabilities();
    }

    /// <summary>
    /// The same for one load of the owner. Its other loads keep theirs.
    /// </summary>
    public void RemoveOwner(string ownerNamespace, int load)
    {
        if (RowOf(ownerNamespace, load) is not { } row) return;

        List<Row> rows = _rowsByOwner[ownerNamespace];
        rows.Remove(row);
        if (rows.Count == 0)
            _rowsByOwner.Remove(ownerNamespace);
        CollectCapabilities();
    }

    /// <summary>
    /// Hides a load that is about to leave: from now on it neither provides a token nor counts as the owner of a
    /// type, so that what comes in its place is judged without it. A load that is not there is not an error.
    /// </summary>
    public void Hide(string ownerNamespace, int load) => SetHidden(ownerNamespace, load, true);

    /// <summary>
    /// Takes <see cref="Hide"/> back: the load stays after all and answers as before.
    /// </summary>
    public void Show(string ownerNamespace, int load) => SetHidden(ownerNamespace, load, false);

    /// <summary>
    /// Returns <see langword="true"/> when a load of <paramref name="ownerNamespace"/> that is not hidden
    /// registered <paramref name="fqn"/>.
    /// </summary>
    public bool Owns(string ownerNamespace, string fqn)
        => _rowsByOwner.TryGetValue(ownerNamespace, out List<Row>? rows) && AnyShownOwns(rows, fqn);

    /// <summary>
    /// Returns <see langword="true"/> when that load of <paramref name="ownerNamespace"/> registered
    /// <paramref name="fqn"/> -- the self-access predicate. The capability gate consults this
    /// before requiring a declared token: an owner is auto-granted its own registered types. A hidden load is
    /// granted them too, because its code can still run until it is released.
    /// </summary>
    public bool Owns(string ownerNamespace, int load, string fqn)
        => RowOf(ownerNamespace, load) is { } row && row.Owned.Contains(fqn);

    /// <summary>
    /// Returns the owner namespace that registered <paramref name="fqn"/> in a load that is not hidden, or
    /// <see langword="null"/> when no owner did. A token is built from it: the text of a token or of an id
    /// does not say where the owner ends.
    /// </summary>
    public string? OwnerOf(string fqn)
    {
        foreach (KeyValuePair<string, List<Row>> entry in _rowsByOwner)
            if (AnyShownOwns(entry.Value, fqn))
                return entry.Key;
        return null;
    }

    private static bool AnyShownOwns(List<Row> rows, string fqn)
    {
        foreach (Row row in rows)
            if (!row.Hidden && row.Owned.Contains(fqn))
                return true;
        return false;
    }

    private Row? RowOf(string ownerNamespace, int load)
    {
        if (ownerNamespace is null) throw new ArgumentNullException(nameof(ownerNamespace));

        if (_rowsByOwner.TryGetValue(ownerNamespace, out List<Row>? rows))
        {
            foreach (Row row in rows)
                if (row.Load == load)
                    return row;
        }
        return null;
    }

    private void SetHidden(string ownerNamespace, int load, bool hidden)
    {
        if (RowOf(ownerNamespace, load) is not { } row || row.Hidden == hidden) return;

        row.Hidden = hidden;
        CollectCapabilities();
    }

    private void CollectCapabilities()
    {
        _capabilities.Clear();
        foreach (List<Row> rows in _rowsByOwner.Values)
            foreach (Row row in rows)
                if (!row.Hidden)
                    _capabilities.UnionWith(row.Tokens);
    }

    /// <summary>
    /// The one place where a token enters, so that its row knows all of them.
    /// </summary>
    private void AddToken(Row row, string token)
    {
        row.Tokens.Add(token);
        if (!row.Hidden)
            _capabilities.Add(token);
    }

    private void ScanAssembly(Assembly assembly, string owner, Row row)
    {
        foreach (Type type in LoadableTypes.Of(assembly))
        {
            if (!type.IsPublic) continue;
            if (type.IsAbstract) continue;

            string? fqn = type.FullName;
            if (fqn is null) continue;
            if (fqn.IndexOf('`') >= 0) continue;
            if (fqn.IndexOf('+') >= 0) continue;

            bool registered = false;

            if (typeof(IEvent).IsAssignableFrom(type))
            {
                // An event without [EventTier] is of the Normal tier, whose verbs may also be written
                // without the tier (MOD_OS_ARCHITECTURE section 3.2, the grammar).
                EventTierAttribute? tierAttr = type.GetCustomAttribute<EventTierAttribute>();
                BusTier tier = tierAttr?.Tier ?? BusTier.Normal;

                switch (tier)
                {
                    case BusTier.Fast:
                        AddToken(row, $"{owner}.fast.publish:{fqn}");
                        AddToken(row, $"{owner}.fast.subscribe:{fqn}");
                        break;
                    case BusTier.Normal:
                        AddToken(row, $"{owner}.normal.publish:{fqn}");
                        AddToken(row, $"{owner}.normal.subscribe:{fqn}");
                        AddToken(row, $"{owner}.publish:{fqn}");
                        AddToken(row, $"{owner}.subscribe:{fqn}");
                        break;
                    case BusTier.Background:
                        AddToken(row, $"{owner}.background.publish:{fqn}");
                        AddToken(row, $"{owner}.background.subscribe:{fqn}");
                        break;
                }

                registered = true;
            }

            if (typeof(IComponent).IsAssignableFrom(type))
            {
                // A component is out of reach unless its author opens it (MOD_OS_ARCHITECTURE section
                // 3.4, the capability registration ledger).
                ModAccessibleAttribute? attr =
                    type.GetCustomAttribute<ModAccessibleAttribute>();
                if (attr is not null)
                {
                    if (attr.Read) { AddToken(row, $"{owner}.read:{fqn}"); registered = true; }
                    if (attr.Write) { AddToken(row, $"{owner}.write:{fqn}"); registered = true; }
                }
            }

            // K-L17: a mod can read these tokens and cannot declare them, because the grammar has no
            // verb for a layer (MOD_OS_ARCHITECTURE section 3.2, the grammar).
            LayerAttribute? layerAttr = type.GetCustomAttribute<LayerAttribute>();
            if (layerAttr is not null)
            {
                switch (layerAttr.LayerType)
                {
                    case LayerType.Intent:
                        AddToken(row, $"{owner}.layer.intent:{fqn}");
                        registered = true;
                        break;
                    case LayerType.CombatFeedback:
                        AddToken(row, $"{owner}.layer.combat_feedback:{fqn}");
                        registered = true;
                        break;
                    case LayerType.SimState:
                    case LayerType.Static:
                    default:
                        // These two have no token.
                        break;
                }
            }

            if (registered)
                row.Owned.Add(fqn);
        }
    }

    /// <summary>What one load of an owner registered.</summary>
    private sealed class Row(int load)
    {
        public int Load { get; } = load;

        public bool Hidden { get; set; }

        /// <summary>The full names of its types.</summary>
        public HashSet<string> Owned { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Tokens { get; } = new(StringComparer.Ordinal);
    }
}
