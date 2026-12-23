using System;
using System.Threading;
using System.Threading.Tasks;
namespace DualFrontier.DevBridge.Client;

/// <summary>
/// Knows the process behind the socket. The client asks it when the connection ends, because the
/// socket alone cannot say whether the engine lives or how it died.
/// </summary>
public interface IEngineObserver
{
    /// <summary>
    /// What is known after <paramref name="detail"/> happened on the connection, waiting up to
    /// <paramref name="settle"/> for a process that is ending to have ended.
    /// </summary>
    Task<EngineLoss> DescribeLossAsync(string detail, TimeSpan settle, CancellationToken cancellation);
}
