using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The <see cref="IModContractStore"/> of a session. It is not thread-safe: it is for <c>IMod.Initialize</c>,
/// which runs on the thread that changes the mods, and no system changes it while it runs.
/// </summary>
internal sealed class ModContractStore : IModContractStore
{
    private readonly Dictionary<Type, List<Entry>> _entries = new();
    private readonly HashSet<(string ModId, int Load)> _hidden = new();

    // The loads that were hidden when they left. Their last code runs behind that and can still ask.
    private readonly HashSet<(string ModId, int Load)> _leftHidden = new();
    private long _published;

    // What was published behind this mark came with the last change of the mods that began, or since.
    private long _publishedBeforeTheHiding;

    /// <inheritdoc />
    public void Publish<T>(string modId, T contract) where T : IModContract => Publish(modId, load: 0, contract);

    /// <inheritdoc />
    public void Publish<T>(string modId, int load, T contract) where T : IModContract
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (contract is null) throw new ArgumentNullException(nameof(contract));

        Type key = typeof(T);
        if (!_entries.TryGetValue(key, out List<Entry>? entries))
        {
            _entries[key] = new List<Entry> { new(modId, load, contract, ++_published) };
            return;
        }

        if (!_hidden.Contains((modId, load)) && Answering(entries) is { } existing && !existing.IsOf(modId, load))
        {
            throw new InvalidOperationException(
                $"[CONTRACT STORE ERROR] Contract '{key.FullName}' is already " +
                $"published by mod '{existing.ModId}'. Mod '{modId}' cannot overwrite it.");
        }

        int own = entries.FindIndex(entry => entry.IsOf(modId, load));
        if (own >= 0)
            entries[own] = entries[own] with { Contract = contract };
        else
            entries.Add(new Entry(modId, load, contract, ++_published));
    }

    /// <inheritdoc />
    public bool TryGet<T>(out T? contract) where T : class, IModContract
    {
        if (_entries.TryGetValue(typeof(T), out List<Entry>? entries) && Answering(entries) is { } entry)
        {
            contract = (T)entry.Contract;
            return true;
        }

        contract = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryGet<T>(string modId, int load, out T? contract) where T : class, IModContract
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (!_hidden.Contains((modId, load)) && !_leftHidden.Contains((modId, load)))
            return TryGet(out contract);

        contract = _entries.TryGetValue(typeof(T), out List<Entry>? entries)
            ? (T?)AnsweringTheHidden(entries)?.Contract
            : null;
        return contract is not null;
    }

    /// <inheritdoc />
    public void RevokeAll(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        Drop(entry => entry.ModId == modId);
        foreach ((string ModId, int Load) hidden in _hidden)
        {
            if (hidden.ModId == modId)
                _leftHidden.Add(hidden);
        }
        _hidden.ExceptWith(_leftHidden);
    }

    /// <inheritdoc />
    public void RevokeAll(string modId, int load)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        Drop(entry => entry.IsOf(modId, load));
        if (_hidden.Remove((modId, load)))
            _leftHidden.Add((modId, load));
    }

    /// <inheritdoc />
    public void BeginHiding()
    {
        _publishedBeforeTheHiding = _published;
        _leftHidden.Clear();
    }

    /// <inheritdoc />
    public void Hide(string modId, int load)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        _hidden.Add((modId, load));
    }

    /// <inheritdoc />
    public void Show(string modId, int load)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        if (!_hidden.Contains((modId, load))) return;

        foreach (KeyValuePair<Type, List<Entry>> pair in _entries)
        {
            if (Answering(pair.Value) is { } answering && HasOneOf(pair.Value, modId, load))
            {
                throw new InvalidOperationException(
                    $"[CONTRACT STORE ERROR] Contract '{pair.Key.FullName}' of mod '{modId}' cannot be shown again " +
                    $"while the one of mod '{answering.ModId}' (load {answering.Load}) answers: revoke that one first.");
            }
        }
        _hidden.Remove((modId, load));
    }

    private bool IsHidden(Entry entry) => _hidden.Contains((entry.ModId, entry.Load));

    private Entry? Answering(List<Entry> entries)
    {
        foreach (Entry entry in entries)
        {
            if (!IsHidden(entry))
                return entry;
        }
        return null;
    }

    // A load that is not hidden can be one that stays or one that comes, and only the first was there before.
    private Entry? AnsweringTheHidden(List<Entry> entries)
    {
        foreach (Entry entry in entries)
        {
            if (IsHidden(entry))
                return entry;
        }
        return Answering(entries) is { } answering && answering.Number <= _publishedBeforeTheHiding ? answering : null;
    }

    private static bool HasOneOf(List<Entry> entries, string modId, int load)
    {
        foreach (Entry entry in entries)
        {
            if (entry.IsOf(modId, load))
                return true;
        }
        return false;
    }

    // A key goes with its last entry: it is a type of a mod and would hold the load context.
    private void Drop(Predicate<Entry> leaves)
    {
        var emptied = new List<Type>();
        foreach (KeyValuePair<Type, List<Entry>> pair in _entries)
        {
            pair.Value.RemoveAll(leaves);
            if (pair.Value.Count == 0)
                emptied.Add(pair.Key);
        }
        foreach (Type key in emptied)
            _entries.Remove(key);
    }

    // The number grows with each publish of a new entry. A load that replaces its own keeps it.
    private sealed record Entry(string ModId, int Load, object Contract, long Number)
    {
        public bool IsOf(string modId, int load) => ModId == modId && Load == load;
    }
}
