using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Verdicts;

namespace DualFrontier.DevBridge.Cli;

internal sealed partial class CliApp
{
    private async Task<Outcome> CompareAsync()
    {
        _args.Allow(1, 2, "tolerance", "max-different", "diff", "expect-difference");
        int tolerance = _args.Int("tolerance", 0) ?? 0;
        int maxDifferent = _args.Int("max-different", 0) ?? 0;
        if (tolerance > 255)
        {
            throw new UsageException("--tolerance is 0 to 255");
        }

        string referencePath = Path.GetFullPath(_args.Words[0], _context.CurrentDirectory);
        if (!File.Exists(referencePath))
        {
            throw new UsageException($"there is no picture {referencePath}");
        }

        FrameImage reference = FrameImage.LoadPng(referencePath);
        if (_args.Words.Count == 2)
        {
            string actualPath = Path.GetFullPath(_args.Words[1], _context.CurrentDirectory);
            if (!File.Exists(actualPath))
            {
                throw new UsageException($"there is no picture {actualPath}");
            }

            StateStore files = Store();
            SessionState? running = files.Load();
            return Verdict(
                reference, FrameImage.LoadPng(actualPath), actualPath, running, files,
                Path.Combine(running?.RunDirectory ?? files.Directory, "difference.png"));
        }

        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<FrameImage> shot = await attachment.Client!.CaptureFrameAsync().ConfigureAwait(false);
            if (!shot.IsOk)
            {
                return Problem(attachment, shot, _commandLine);
            }

            KeepAsLast(attachment, shot.Value!);
            return Verdict(
                reference, shot.Value!, attachment.State.LastFrame!, attachment.State, Store(),
                Path.Combine(attachment.Run.Directory, "difference.png"));
        }).ConfigureAwait(false);

        Outcome Verdict(
            FrameImage expected, FrameImage actual, string actualName, SessionState? state, StateStore store,
            string defaultDiff)
        {
            ImageComparison result = ImageComparison.Compare(expected, actual, tolerance);
            bool same = result.Matches(maxDifferent);
            string? diffPath = null;
            if (result.Difference is not null)
            {
                diffPath = _args.Value("diff") is string named
                    ? Path.GetFullPath(named, _context.CurrentDirectory)
                    : defaultDiff;
                result.Difference.SavePng(diffPath);
            }

            RunFailure failure = new(
                FailureCodes.ImagesDiffer, "the picture differs from the reference",
                $"comparing {actualName} with {referencePath}",
                result.Summary + (diffPath is null ? "" : $"; the difference is drawn in {diffPath}"));
            bool announced = _args.Has("expect-difference");
            FailureExpectation? expectation = announced
                ? new FailureExpectation(FailureCodes.ImagesDiffer, null)
                : Expectation(state?.Expect);
            IReadOnlyList<string> log = state is null
                ? []
                : LogFile.Tail(Path.Combine(state.RunDirectory, "engine.log"), 40);
            RunVerdict verdict = RunVerdict.Judge(
                same ? [] : [failure], expectation, runEnded: announced,
                $"the pictures match: {result.Summary}", $"comparing {actualName} with {referencePath}",
                actualName, log);

            // A difference that was announced here is confirmed and does not count against the run.
            if (state is not null && !same && !announced)
            {
                state.Add(failure);
                store.Save(state);
            }

            return new Outcome
            {
                Verdict = verdict,
                Result = new JsonObject
                {
                    ["match"] = same, ["differentPixels"] = result.DifferentPixels,
                    ["greatestDifference"] = result.GreatestDifference, ["sizesDiffer"] = result.SizesDiffer,
                    ["difference"] = diffPath, ["actual"] = actualName,
                },
            };
        }
    }
}
