using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>
/// What the screen of the mods asks. Over a scene the answer is <see cref="ModMenuController"/>, whose commit changes the
/// mods that run; without one it is <see cref="StartChoiceController"/>, whose commit keeps the choice for the next start.
/// Both belong to the thread that draws, and nothing here waits.
/// </summary>
internal interface IModMenu
{
    /// <summary>Where the session is.</summary>
    ModMenuState State { get; }

    /// <summary>Whether a session is open and has its rows, also while a commit runs.</summary>
    bool IsEditing { get; }

    /// <summary>Grows with every change of what this object shows, so that a screen is laid out again only then.</summary>
    long Revision { get; }

    /// <summary>
    /// Why the last <see cref="BeginEditing"/> opened no session: what the disk said. Null when it opened one.
    /// </summary>
    string? OpenFailure { get; }

    /// <summary>What was found in this session and cannot be loaded. Empty without a session.</summary>
    IReadOnlyList<ModDiscoveryProblem> DiscoveryProblems { get; }

    /// <summary>
    /// The ids that are chosen and that no manifest on the disk has, so there is no row for them. <see cref="Toggle"/>
    /// takes such an id out of the choice. Empty without a session.
    /// </summary>
    IReadOnlyList<string> ChosenButNotOnDisk { get; }

    /// <summary>Where the commit is; null when none runs.</summary>
    CommitProgress? Progress { get; }

    /// <summary>
    /// The result of the last commit, until the next one or the next session begins; null when there is none.
    /// </summary>
    CommitResult? LastCommit { get; }

    /// <summary>
    /// Whether the menu changes the mods of a scene. When not, nothing runs, no mod can be loaded anew, and a commit
    /// keeps the choice for the next start.
    /// </summary>
    bool RunsAScene { get; }

    /// <summary>Asks for a session. Does nothing while one is open or opens.</summary>
    void BeginEditing();

    /// <summary>Goes on with what is under way. Call it once in each frame.</summary>
    void Update();

    /// <summary>Ends the session and drops the choice. A commit that runs goes on to its end.</summary>
    void Cancel();

    /// <summary>Puts a mod into the choice or takes it out. The result says why it did not.</summary>
    /// <param name="modId">The mod.</param>
    /// <param name="withOthers">Whether the mods that have to change with it may.</param>
    ToggleResult Toggle(string modId, bool withOthers = false);

    /// <summary>Marks a running mod for a reload in the same commit, or takes the mark away.</summary>
    /// <param name="modId">The mod.</param>
    /// <param name="withOthers">Whether the mods that have to be loaded anew with it may.</param>
    ToggleResult Reload(string modId, bool withOthers = false);

    /// <summary>
    /// Whether <see cref="Toggle"/> would accept the mod, alone or with others. False without a session.
    /// </summary>
    bool CanToggle(string modId);

    /// <summary>One row for each mod the menu can show.</summary>
    /// <exception cref="InvalidOperationException">There is no session.</exception>
    IReadOnlyList<EditableModInfo> GetEditableState();

    /// <summary>The name of a mod as far as it is known here, or its id.</summary>
    string NameOf(string modId);

    /// <summary>
    /// Begins to make the choice true. False when the session cannot commit now, because it is not open or a commit
    /// runs. <see cref="LastCommit"/> holds the result once <see cref="State"/> is no longer
    /// <see cref="ModMenuState.Committing"/>; that can be when this returns.
    /// </summary>
    bool BeginCommit();
}
