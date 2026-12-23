using System;

namespace DualFrontier.Core.Interop;

/// <summary>
/// This computer or this folder cannot run the game. Thrown where the cause is known, in words for a
/// player. A defect of the engine, or of the code of a mod, is never reported with it: the host ends
/// such a start quietly, and a defect has to end the process with its stack.
/// </summary>
/// <remarks>
/// It stands in this assembly because this is the lowest one that Application and Runtime both
/// reference. Contracts is lower still, but it is the surface for mods, and no mod may say this.
/// </remarks>
public class CannotStartException : Exception
{
    /// <summary>Begins the line on standard error that carries the message. Tools look for it there.</summary>
    public const string Marker = "[CANNOT START]";

    /// <summary>The remedy for a file of the game that is missing or does not fit.</summary>
    public const string UnpackAgain = "unpack the game again";

    /// <summary>The remedy for a file or folder that is there and may not be read.</summary>
    public const string CheckAccess = "check that you may read the folder of the game, or unpack the game again";

    /// <summary>Creates the refusal. The message is the two sentences in one line.</summary>
    /// <param name="missing">What is missing or does not fit.</param>
    /// <param name="remedy">What the player can do about it.</param>
    /// <param name="developerHint">What to do in a source tree, where the player's remedy does not help.</param>
    /// <param name="inner">What the system said.</param>
    public CannotStartException(
        string missing, string remedy, string? developerHint = null, Exception? inner = null)
        : base($"{missing}; {remedy}".ReplaceLineEndings(" "), inner)
    {
        DeveloperHint = developerHint;
    }

    /// <summary>What to do in a source tree; null when that is nothing else.</summary>
    public string? DeveloperHint { get; }
}
