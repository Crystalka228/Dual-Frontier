using System.Collections.Generic;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Application.Modding;

/// <summary>
/// The rules of a choice that the working out of a start asks (<see cref="StartCalculation"/>). They are the ones that
/// judge a switch, so a mod comes along at a start for the same reasons as in the menu.
/// </summary>
internal interface IStartRules
{
    /// <summary>
    /// Puts what a chosen mod needs into the choice, but nothing that is barred there. The answer is what it needs and
    /// cannot have, each with the id of that mod; empty when all of it is in.
    /// </summary>
    /// <param name="modId">The mod.</param>
    /// <param name="wish">The choice; what it can have is put in there.</param>
    /// <param name="lost">
    /// The first mod on the disk that was asked for on the way and cannot come in, and is not barred yet. No other mod
    /// that could not come in is the reason for it. Null when there is none.
    /// </param>
    IReadOnlyList<SwitchObstacle> BringWhatItNeeds(string modId, ModWish wish, out string? lost);

    /// <summary>What the manifests of the choice say against it.</summary>
    IReadOnlyList<ValidationError> Judge(ModWish wish);

    /// <summary>An error of a mod, as its row shows it.</summary>
    /// <param name="error">One that names the mod.</param>
    /// <param name="modId">The mod.</param>
    /// <param name="wish">The choice that was judged.</param>
    SwitchObstacle ObstacleOf(ValidationError error, string modId, ModWish wish);

    /// <summary>Whether the mod is a part of a circle of dependencies, and does not only lead into one.</summary>
    bool IsInACircle(string modId, ModWish wish);

    /// <summary>
    /// Whether a mod that is not only brought along needs this one and is not in a circle with it. A capability that this
    /// one gives counts as well when no other mod can give it.
    /// </summary>
    bool IsNeededFromOutside(string modId, ModWish wish);
}
