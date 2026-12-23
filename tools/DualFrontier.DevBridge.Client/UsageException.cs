using System;

namespace DualFrontier.DevBridge.Client;

/// <summary>A tool was used wrongly; nothing was changed.</summary>
public sealed class UsageException : Exception
{
    public UsageException(string message)
        : base(message)
    {
    }
}
