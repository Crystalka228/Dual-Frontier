using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Interop;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The <see cref="IModApi.Fields"/> of one mod: <see cref="FieldRegistry"/> behind the capabilities of its
/// manifest (MOD_OS_ARCHITECTURE section 4.3, sub-APIs). A mod registers fields under its own id only, and
/// needs <c>field.write</c> for it. It needs <c>field.read</c> for every field it gets, its own included.
/// </summary>
/// <remarks>
/// The check stands where the handle is given out. Reads and writes of cells through the handle are not
/// checked again.
/// </remarks>
internal sealed class RestrictedFieldApi : IModFieldApi
{
    private readonly FieldRegistry _registry;
    private readonly string _modId;
    private readonly string _owner;
    private readonly IReadOnlySet<string> _modCapabilities;

    internal RestrictedFieldApi(FieldRegistry registry, string modId, IReadOnlySet<string> capabilities)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _owner = "mod." + modId;
        _modCapabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
    }

    public IFieldHandle RegisterField<T>(string id, int width, int height) where T : unmanaged
    {
        if (string.IsNullOrEmpty(id))
            throw new ArgumentException("Field id must be non-empty", nameof(id));

        string expectedPrefix = _modId + ".";
        if (!id.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            throw new CapabilityViolationException(
                $"Mod '{_modId}' attempted to register field '{id}' outside its own namespace");
        }

        RequireCapability($"{_owner}.field.write:{id}", $"register field '{id}'");
        return _registry.Register<T>(_owner, id, width, height);
    }

    public IFieldHandle GetField<T>(string id) where T : unmanaged
    {
        if (string.IsNullOrEmpty(id))
            throw new ArgumentException("Field id must be non-empty", nameof(id));

        // The registry says whose field it is. The text of the id does not: its first part is no mod id,
        // and it can begin with the id of a mod that did not register it.
        if (!_registry.TryGetOwner(id, out string? owner))
            throw new InvalidOperationException($"Field '{id}' is not registered");
        if (owner is null)
            throw new CapabilityViolationException(
                $"Mod '{_modId}' cannot access field '{id}': it belongs to no mod, so no capability names it");

        RequireCapability($"{owner}.field.read:{id}", $"access field '{id}'");
        return _registry.Get<T>(id);
    }

    public bool IsRegistered(string id) => _registry.IsRegistered(id);

    private void RequireCapability(string token, string purpose)
    {
        if (!_modCapabilities.Contains(token))
            throw new CapabilityViolationException(
                $"Mod '{_modId}' lacks capability '{token}' required to {purpose}");
    }
}
