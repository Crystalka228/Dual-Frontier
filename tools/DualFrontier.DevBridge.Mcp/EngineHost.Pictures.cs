using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Imaging;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Client.Verdicts;
using ModelContextProtocol.Protocol;

namespace DualFrontier.DevBridge.Mcp;

internal sealed partial class EngineHost
{
    private Func<DevBridgeClient, Task<CallToolResult>> Screenshot(Running running, ToolArguments args, CancellationToken cancellation)
    {
        int? maxWidth = args.Whole("max_width", 1);
        return async client =>
        {
            BridgeResult<FrameImage> shot = await client.CaptureFrameAsync(cancellation).ConfigureAwait(false);
            if (!shot.IsOk)
            {
                return Problem(running, shot, "screenshot");
            }

            FrameImage frame = shot.Value!;
            string path = Path.Combine(running.Tracked.Run.Directory, $"shot-t{frame.Tick}-f{frame.FrameIndex}.png");
            frame.SavePng(path);
            running.Tracked.Keep(frame);
            running.Tracked.State.Tick = frame.Tick;

            (FrameImage seen, int factor) = ScaleDown(frame, maxWidth);
            string scaled = factor == 1 ? "" : $", scaled down {factor} times from {frame.Width}x{frame.Height}";
            return ToolAnswer.Of(
                running.Tracked.AsIntended("a picture was taken", $"tick {frame.Tick}"),
                $"tick {frame.Tick}, frame {frame.FrameIndex}, {seen.Width}x{seen.Height}{scaled}\nfull size: {path}",
                seen);
        };
    }

    private Func<DevBridgeClient, Task<CallToolResult>> Compare(Running running, ToolArguments args, CancellationToken cancellation)
    {
        string path = _references.PathOf(args.RequiredText("reference"));
        bool save = args.Flag("save_reference") ?? false;
        bool announced = args.Flag("expect_difference") ?? false;
        int tolerance = args.Whole("tolerance", 0, 255) ?? 0;
        int maxDifferent = args.Whole("max_different", 0) ?? 0;
        if (!save && !File.Exists(path))
        {
            throw new UsageException($"there is no reference {path}; save_reference=true makes one of the current picture");
        }

        return async client =>
        {
            FrameImage? expected = save ? null : FrameImage.LoadPng(path);
            BridgeResult<FrameImage> shot = await client.CaptureFrameAsync(cancellation).ConfigureAwait(false);
            if (!shot.IsOk)
            {
                return Problem(running, shot, "frame_compare");
            }

            FrameImage actual = shot.Value!;
            running.Tracked.Keep(actual);
            running.Tracked.State.Tick = actual.Tick;
            string seen = $"tick {actual.Tick}, frame {actual.FrameIndex}, {actual.Width}x{actual.Height}";
            if (expected is null)
            {
                bool replaced = File.Exists(path);
                _references.Create();
                actual.SavePng(path);
                return ToolAnswer.Of(
                    running.Tracked.AsIntended($"the reference {Path.GetFileName(path)} was {(replaced ? "replaced" : "saved")}", seen),
                    $"{seen}\n{path}",
                    actual);
            }

            return Verdict(running, expected, actual, path, seen, tolerance, maxDifferent, announced);
        };
    }

    private static CallToolResult Verdict(
        Running running, FrameImage expected, FrameImage actual, string referencePath, string seen,
        int tolerance, int maxDifferent, bool announced)
    {
        ImageComparison result = ImageComparison.Compare(expected, actual, tolerance);
        string? diffPath = null;
        if (result.Difference is not null)
        {
            diffPath = Path.Combine(running.Tracked.Run.Directory, "difference.png");
            result.Difference.SavePng(diffPath);
        }

        RunVerdict verdict = TrackedRun.JudgePictures(
            running.Tracked, result, maxDifferent, announced, $"the picture of tick {actual.Tick}", referencePath,
            diffPath, running.Tracked.State.LastFrame).Verdict;

        // What differs is drawn; pictures of other sizes have no drawing, so the one seen is shown.
        FrameImage? picture = result.Difference ?? (result.SizesDiffer ? actual : null);
        string shown = result.Difference is not null ? "the picture marks the differing pixels in magenta"
            : result.SizesDiffer ? "the picture is the one seen" : "";
        return ToolAnswer.Of(verdict, $"{seen}\n{result.Summary}\n{shown}".TrimEnd(), picture);
    }

    // Whole factors only and one pixel of each block, so that the hard edges of a tile game stay.
    private static (FrameImage, int) ScaleDown(FrameImage frame, int? maxWidth)
    {
        int factor = maxWidth is int width && width < frame.Width ? (frame.Width + width - 1) / width : 1;
        if (factor == 1)
        {
            return (frame, 1);
        }

        int w = Math.Max(1, frame.Width / factor);
        int h = Math.Max(1, frame.Height / factor);
        byte[] rgb = new byte[w * h * 3];
        for (int y = 0, target = 0; y < h; y++)
        {
            int row = Math.Min(frame.Height - 1, y * factor + factor / 2);
            for (int x = 0; x < w; x++, target += 3)
            {
                int source = (row * frame.Width + Math.Min(frame.Width - 1, x * factor + factor / 2)) * 3;
                frame.Rgb.AsSpan(source, 3).CopyTo(rgb.AsSpan(target));
            }
        }

        return (FrameImage.FromRgb(w, h, rgb), factor);
    }
}
