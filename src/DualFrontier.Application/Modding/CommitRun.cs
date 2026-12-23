using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>Where a commit is, for a screen.</summary>
/// <param name="Step">What it does next, or waits for.</param>
/// <param name="Done">The mods that are out or loaded.</param>
/// <param name="Total">The mods that it takes out or loads.</param>
internal readonly record struct CommitProgress(ModChangeStep Step, int Done, int Total);

/// <summary>
/// A commit of the mod menu as steps: it unloads what leaves, then applies what comes as one batch. It runs on
/// the thread that owns the mod set, a step at a time, so that the same thread can draw in between.
/// </summary>
internal sealed class CommitRun
{
    private readonly ModIntegrationPipeline _pipeline;
    private readonly List<ValidationWarning> _warnings = new();
    private readonly int _total;
    private IEnumerator<ModChangeStep>? _steps;
    private ModIntegrationPipeline.ApplyRun? _apply;
    private ModChangeStep _next = new(ModChangeStage.Checking, ModId: null);
    private int _done;

    public CommitRun(ModIntegrationPipeline pipeline, ModChoice choice)
    {
        _pipeline = pipeline;
        IReadOnlyList<string> leaving = choice.Leaving();
        IReadOnlyList<string> arriving = choice.Arriving(_warnings);
        _total = leaving.Count + arriving.Count;
        _steps = Steps(choice, leaving, arriving);
    }

    /// <summary>Where the commit is.</summary>
    public CommitProgress Progress => new(_next, _done, _total);

    /// <summary>The result; null until the commit has ended, and for ever when it was abandoned.</summary>
    public CommitResult? Result { get; private set; }

    /// <summary>Does the announced step and announces the next one. False when there is none left.</summary>
    public bool Advance()
    {
        if (_steps is null)
            return false;

        bool goesOn = false;
        try
        {
            goesOn = _steps.MoveNext();
            if (goesOn)
                _next = _steps.Current;
        }
        finally
        {
            if (!goesOn)
                End();
        }
        return goesOn;
    }

    /// <summary>
    /// Gives the commit up between two steps. A mod is in or out afterwards and never half way. Returns what
    /// went wrong so far.
    /// </summary>
    public IReadOnlyList<ValidationWarning> Abandon()
    {
        if (_apply is not null)
            _warnings.AddRange(_apply.Abandon());
        End();
        return _warnings;
    }

    private void End()
    {
        _steps?.Dispose();
        _steps = null;
        _apply = null;
    }

    private IEnumerator<ModChangeStep> Steps(
        ModChoice choice, IReadOnlyList<string> leaving, IReadOnlyList<string> arriving)
    {
        // The disk can have changed since the choice was made, and no unload is undone.
        IReadOnlyList<ValidationError> known = _pipeline.JudgeBatch(leaving, arriving);
        if (known.Count > 0)
        {
            Result = new CommitResult(
                Success: false, ById(choice, known), _warnings, Array.Empty<string>(), Array.Empty<string>());
            yield break;
        }

        var atFault = new List<string>();
        var reloaded = new List<string>();
        foreach (string modId in leaving)
        {
            if (choice.IsAtFault(modId))
                atFault.Add(modId);
            if (choice.ChangeOf(modId) == ModChange.Reload)
                reloaded.Add(modId);
            foreach (ModChangeStep step in _pipeline.UnloadInSteps(modId, _warnings))
                yield return step;
            _done++;
        }

        // A mod can fault while another one leaves; it has to go as well, and only an apply takes it out.
        PipelineResult? applied = null;
        if (arriving.Count > 0 || _pipeline.GetModsAtFault().Count > 0)
        {
            _apply = _pipeline.BeginApply(arriving);
            bool loading = false;
            while (_apply.Advance())
            {
                if (loading)
                    _done++;
                loading = _apply.Next.Stage == ModChangeStage.Loading;
                yield return _apply.Next;
            }
            applied = _apply.Result!;
        }
        _pipeline.EndFaultsOfAbsentMods(_warnings);

        Result = ResultOf(choice, applied, leaving, reloaded, atFault);
    }

    private CommitResult ResultOf(
        ModChoice choice, PipelineResult? applied, IReadOnlyList<string> leaving, List<string> reloaded, List<string> atFault)
    {
        bool success = applied is null || applied.Success;
        if (applied is not null)
        {
            _warnings.AddRange(applied.Warnings);
            atFault.AddRange(applied.UnloadedAtFault);
        }

        var inactive = new List<string>(leaving);
        if (success)
            inactive.RemoveAll(reloaded.Contains);
        if (applied is not null)
            inactive.AddRange(applied.UnloadedAtFault);

        var active = new List<string>();
        if (applied is not null && success)
        {
            foreach (string modId in applied.LoadedModIds)
            {
                if (!reloaded.Contains(modId))
                    active.Add(modId);
            }
        }

        return new CommitResult(
            success,
            applied is null || success ? Array.Empty<ValidationError>() : ById(choice, applied.Errors),
            _warnings,
            active,
            inactive)
        {
            UnloadedAtFault = atFault,
            ReloadedModIds = success ? reloaded : Array.Empty<string>(),
        };
    }

    // The pipeline is given paths, and what it cannot load it names by the path. A screen knows a mod by its id.
    private static ValidationError[] ById(ModChoice choice, IReadOnlyList<ValidationError> errors)
    {
        var named = new ValidationError[errors.Count];
        for (int i = 0; i < named.Length; i++)
            named[i] = errors[i] with { ModId = choice.IdAt(errors[i].ModId) };
        return named;
    }
}
