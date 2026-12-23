using System;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A contract store that cannot revoke: it makes step 2 of the unload chain fail
/// (<see cref="ApplyHarnessOptions.RevokingContractsFails"/>).
/// </summary>
internal sealed class ThrowingRevokeAllContractStore : IModContractStore
{
    private readonly ModContractStore _inner = new();

    public void Publish<T>(string modId, T contract) where T : IModContract
        => _inner.Publish<T>(modId, contract);

    public bool TryGet<T>(out T? contract) where T : class, IModContract
        => _inner.TryGet<T>(out contract);

    public void RevokeAll(string modId)
        => throw new InvalidOperationException("the contracts of this store cannot be revoked");
}
