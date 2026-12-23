using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Engine;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Runs;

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

            RunStore files = Store();
            KeptRun? running = files.Load();
            return Verdict(
                reference, FrameImage.LoadPng(actualPath), actualPath,
                running is null ? null : TrackedRun.Open(running, files),
                Path.Combine(running?.RunDirectory ?? files.Directory, "difference.png"));
        }

        return await WithEngineAsync(async attachment =>
        {
            BridgeResult<FrameImage> shot = await attachment.Client!.CaptureFrameAsync().ConfigureAwait(false);
            if (!shot.IsOk)
            {
                return Problem(attachment, shot, _commandLine);
            }

            string kept = attachment.Tracked.Keep(shot.Value!);
            return Verdict(
                reference, shot.Value!, kept, attachment.Tracked,
                Path.Combine(attachment.Run.Directory, "difference.png"));
        }).ConfigureAwait(false);

        Outcome Verdict(
            FrameImage expected, FrameImage actual, string actualName, TrackedRun? tracked, string defaultDiff)
        {
            ImageComparison result = ImageComparison.Compare(expected, actual, tolerance);
            string? diffPath = null;
            if (result.Difference is not null)
            {
                diffPath = _args.Value("diff") is string named
                    ? Path.GetFullPath(named, _context.CurrentDirectory)
                    : defaultDiff;
                result.Difference.SavePng(diffPath);
            }

            PictureVerdict picture = TrackedRun.JudgePictures(
                tracked, result, maxDifferent, _args.Has("expect-difference"), actualName, referencePath, diffPath,
                actualName);
            return new Outcome
            {
                Verdict = picture.Verdict,
                Result = new JsonObject
                {
                    ["match"] = picture.Same, ["differentPixels"] = result.DifferentPixels,
                    ["greatestDifference"] = result.GreatestDifference, ["sizesDiffer"] = result.SizesDiffer,
                    ["difference"] = diffPath, ["actual"] = actualName,
                },
            };
        }
    }
}
