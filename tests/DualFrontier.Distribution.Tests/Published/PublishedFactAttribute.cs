using System;
using Xunit;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// A test of a published folder. Nothing here publishes, because a publish builds the whole game into the
/// directories that other tests run from; without a fresh folder the test is skipped and says how to make one.
/// The hosted run publishes first, and counts a test that is still skipped as a failure.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class PublishedFactAttribute : FactAttribute
{
    /// <param name="kind">The folder that is tested.</param>
    /// <param name="starts">The test starts the game, on a virtual display with the software driver.</param>
    public PublishedFactAttribute(PublishedKind kind, bool starts = false)
    {
        Skip = PublishedFolder.Of(kind).Unusable ?? (starts ? VirtualScreen.Missing : null);
    }
}
