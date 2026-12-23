using System;

namespace DualFrontier.DevBridge.Cli;

/// <summary>The command was used wrongly; nothing was changed.</summary>
internal sealed class UsageException : Exception
{
    public UsageException(string message)
        : base(message)
    {
    }
}
