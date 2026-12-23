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
/// An owner needs no capability for a type it registered itself (<see cref="Owns"/>); the declared
/// capabilities of a manifest are for the types of others.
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
    private readonly HashSet<string> _capabilities = new(StringComparer.Ordinal);

    // Owner namespace ("kernel" | "mod.<modId>") -> the FQNs that owner registered.
    private readonly Dictionary<string, HashSet<string>> _ownedByOwner =
        new(StringComparer.Ordinal);

    // Owner namespace -> the tokens its registration added, for RemoveOwner. A search by prefix would
    // take more: "mod.a" is a prefix of "mod.ab".
    private readonly Dictionary<string, HashSet<string>> _tokensByOwner =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The tokens of all owners.
    /// </summary>
    public IReadOnlySet<string> Capabilities => _capabilities;

    /// <summary>
    /// Returns <see langword="true"/> when the given token is registered by some owner.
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
    /// Registers, under <paramref name="ownerNamespace"/> (e.g. <c>"kernel"</c> or
    /// <c>"mod.&lt;modId&gt;"</c>), the capability tokens for every public, concrete
    /// <see cref="IEvent"/> / <c>[ModAccessible]</c> <see cref="IComponent"/> / <c>[Layer]</c>
    /// type in <paramref name="assembly"/>, and records ownership of each such FQN for
    /// self-access. Generic and nested types (FQN containing <c>`</c> or <c>+</c>) are
    /// passed over, and so is a type that does not load. A second registration of the same assembly
    /// under the same owner changes nothing.
    /// </summary>
    public void RegisterOwner(string ownerNamespace, Assembly assembly)
    {
        if (ownerNamespace is null) throw new ArgumentNullException(nameof(ownerNamespace));
        if (assembly is null) throw new ArgumentNullException(nameof(assembly));

        HashSet<string> owned = _ownedByOwner.TryGetValue(ownerNamespace, out HashSet<string>? set)
            ? set
            : _ownedByOwner[ownerNamespace] = new HashSet<string>(StringComparer.Ordinal);

        HashSet<string> tokens = _tokensByOwner.TryGetValue(ownerNamespace, out HashSet<string>? tset)
            ? tset
            : _tokensByOwner[ownerNamespace] = new HashSet<string>(StringComparer.Ordinal);

        ScanAssembly(assembly, ownerNamespace, owned, tokens);
    }

    /// <summary>
    /// Removes the tokens and the ownership records of <paramref name="ownerNamespace"/>. An owner that
    /// never registered is not an error. It is for regular mods only: the types of a shared mod stay
    /// loaded, and without their owner the ledger would be wrong about them.
    /// </summary>
    public void RemoveOwner(string ownerNamespace)
    {
        if (ownerNamespace is null) throw new ArgumentNullException(nameof(ownerNamespace));

        if (_tokensByOwner.TryGetValue(ownerNamespace, out HashSet<string>? tokens))
        {
            foreach (string token in tokens)
                _capabilities.Remove(token);
            _tokensByOwner.Remove(ownerNamespace);
        }

        _ownedByOwner.Remove(ownerNamespace);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ownerNamespace"/> registered
    /// <paramref name="fqn"/> -- the self-access predicate. The capability gate consults this
    /// before requiring a declared token: an owner is auto-granted its own registered types.
    /// </summary>
    public bool Owns(string ownerNamespace, string fqn)
        => _ownedByOwner.TryGetValue(ownerNamespace, out HashSet<string>? owned)
           && owned.Contains(fqn);

    /// <summary>
    /// Returns the owner namespace that registered <paramref name="fqn"/>, or
    /// <see langword="null"/> when no owner did. A token is built from it: the text of a token or of an id
    /// does not say where the owner ends.
    /// </summary>
    public string? OwnerOf(string fqn)
    {
        foreach (KeyValuePair<string, HashSet<string>> entry in _ownedByOwner)
            if (entry.Value.Contains(fqn))
                return entry.Key;
        return null;
    }

    /// <summary>
    /// The one place where a token enters, so that <see cref="RemoveOwner"/> finds all of them.
    /// </summary>
    private void AddToken(HashSet<string> tokens, string token)
    {
        _capabilities.Add(token);
        tokens.Add(token);
    }

    private void ScanAssembly(Assembly assembly, string owner, HashSet<string> owned, HashSet<string> tokens)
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
                        AddToken(tokens, $"{owner}.fast.publish:{fqn}");
                        AddToken(tokens, $"{owner}.fast.subscribe:{fqn}");
                        break;
                    case BusTier.Normal:
                        AddToken(tokens, $"{owner}.normal.publish:{fqn}");
                        AddToken(tokens, $"{owner}.normal.subscribe:{fqn}");
                        AddToken(tokens, $"{owner}.publish:{fqn}");
                        AddToken(tokens, $"{owner}.subscribe:{fqn}");
                        break;
                    case BusTier.Background:
                        AddToken(tokens, $"{owner}.background.publish:{fqn}");
                        AddToken(tokens, $"{owner}.background.subscribe:{fqn}");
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
                    if (attr.Read) { AddToken(tokens, $"{owner}.read:{fqn}"); registered = true; }
                    if (attr.Write) { AddToken(tokens, $"{owner}.write:{fqn}"); registered = true; }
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
                        AddToken(tokens, $"{owner}.layer.intent:{fqn}");
                        registered = true;
                        break;
                    case LayerType.CombatFeedback:
                        AddToken(tokens, $"{owner}.layer.combat_feedback:{fqn}");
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
                owned.Add(fqn);
        }
    }
}
