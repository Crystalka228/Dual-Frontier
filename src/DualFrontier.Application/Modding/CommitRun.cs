using System;
using System.Collections.Generic;

namespace DualFrontier.Application.Modding;

/// <summary>Where a commit is, for a screen.</summary>
/// <param name="Step">What it does next, or waits for.</param>
/// <param name="Done">The mods that are loaded, and those that are out. A mod that is exchanged counts twice.</param>
/// <param name="Total">The mods that it loads and takes out.</param>
internal readonly record struct CommitProgress(ModChangeStep Step, int Done, int Total);

/// <summary>
/// A commit of the mod menu as steps. One that brings a mod in is one apply: what comes is started beside what
/// leaves, and what leaves is released only once all of it has worked. One that only takes out unloads a mod after
/// the other, because it has nothing to prepare (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 1.2, stage ordering and
/// omission rules). It runs on the thread that owns the mod set, a step at a time, so that the same thread can draw
/// in between.
/// </summary>
internal sealed class CommitRun
{
    private readonly ModIntegrationPipeline _pipeline;
    private readonly List<ValidationWarning> _warnings = new();
    private readonly List<ValidationError> _notOnDisk = new();
    private readonly int _total;
    private IEnumerator<ModChangeStep>? _steps;
    private ModIntegrationPipeline.ApplyRun? _apply;
    private ModChangeStep _next = new(ModChangeStage.Checking, ModId: null);
    private int _done;

    public CommitRun(ModIntegrationPipeline pipeline, ModChoice choice)
    {
        _pipeline = pipeline;
        IReadOnlyList<string> leaving = choice.Leaving();
        IReadOnlyList<string> arriving = choice.Arriving(_warnings, _notOnDisk);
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
    /// Gives the commit up between two steps. A mod is in or out afterwards and never half way, and the last code
    /// of each one that is out has run. Returns what went wrong so far.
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
        // The disk can have changed since the choice was made, and a mod at fault that has left does not come back.
        var known = new List<ValidationError>(_notOnDisk);
        known.AddRange(_pipeline.JudgeBatch(leaving, arriving));
        if (known.Count > 0)
        {
            Result = new CommitResult(
                Success: false, ById(choice, known), _warnings, Array.Empty<string>(), Array.Empty<string>());
            yield break;
        }

        // Without a mod that comes in, nothing can refuse the commit but the way out itself, and a mod must be able
        // to leave also when a core system that it replaced cannot come back.
        bool isExchange = arriving.Count > 0;
        var atFault = new List<string>();
        if (!isExchange)
        {
            foreach (string modId in leaving)
            {
                if (choice.IsAtFault(modId))
                    atFault.Add(modId);
                foreach (ModChangeStep step in _pipeline.UnloadInSteps(modId, _warnings))
                    yield return step;
                _done++;
            }
        }

        // Without one that comes in: a mod can fault while another one leaves; it has to go as well, and only an
        // apply takes it out.
        PipelineResult? applied = null;
        if (isExchange || _pipeline.GetModsAtFault().Count > 0)
        {
            _apply = _pipeline.BeginApply(arriving, isExchange ? leaving : Array.Empty<string>());
            ModChangeStep begun = default;
            while (_apply.Advance())
            {
                if (isExchange && Counts(begun, leaving))
                    _done++;
                begun = _apply.Next;
                yield return begun;
            }
            applied = _apply.Result!;
        }
        _pipeline.EndFaultsOfAbsentMods(_warnings);

        Result = applied is null || !isExchange
            ? ResultOfTakingOut(choice, applied, leaving, atFault)
            : ResultOfAnExchange(choice, applied);
    }

    // A mod that has faulted since the choice was made leaves too, and the total does not know it.
    private static bool Counts(ModChangeStep done, IReadOnlyList<string> leaving) => done.Stage switch
    {
        ModChangeStage.Loading => true,
        ModChangeStage.Unloading => Contains(leaving, done.ModId),
        _ => false,
    };

    private static bool Contains(IReadOnlyList<string> modIds, string? modId)
    {
        foreach (string one in modIds)
        {
            if (StringComparer.Ordinal.Equals(one, modId))
                return true;
        }
        return false;
    }

    private CommitResult ResultOfTakingOut(
        ModChoice choice, PipelineResult? applied, IReadOnlyList<string> leaving, List<string> atFault)
    {
        var inactive = new List<string>(leaving);
        if (applied is not null)
        {
            _warnings.AddRange(applied.Warnings);
            atFault.AddRange(applied.UnloadedAtFault);
            inactive.AddRange(applied.UnloadedAtFault);
        }

        bool success = applied is null || applied.Success;
        return new CommitResult(
            success,
            success ? Array.Empty<ValidationError>() : ById(choice, applied!.Errors),
            _warnings,
            Array.Empty<string>(),
            inactive)
        {
            UnloadedAtFault = atFault,
        };
    }

    private CommitResult ResultOfAnExchange(ModChoice choice, PipelineResult applied)
    {
        _warnings.AddRange(applied.Warnings);

        // In the order in which they left: a mod at fault does not wait for the commit. Nothing is loaded and
        // nothing released after a refusal, so those are all of them then.
        var left = new List<string>(applied.UnloadedAtFault);
        left.AddRange(applied.ReleasedModIds);
        var reloaded = new List<string>();
        var inactive = new List<string>();
        foreach (string modId in left)
            (Contains(applied.LoadedModIds, modId) ? reloaded : inactive).Add(modId);

        var active = new List<string>();
        foreach (string modId in applied.LoadedModIds)
        {
            if (!reloaded.Contains(modId))
                active.Add(modId);
        }

        return new CommitResult(applied.Success, ById(choice, applied.Errors), _warnings, active, inactive)
        {
            UnloadedAtFault = applied.UnloadedAtFault,
            ReloadedModIds = reloaded,
            WorldMayHaveChanged = applied.WorldMayHaveChanged,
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
