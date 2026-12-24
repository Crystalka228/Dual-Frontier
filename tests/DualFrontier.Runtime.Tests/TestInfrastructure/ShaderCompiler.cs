using System.Diagnostics;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>The compiler the build turns the shaders into SPIR-V with (target CompileShaders).</summary>
internal static class ShaderCompiler
{
    /// <summary>
    /// The version of <c>tools/glslangValidator.exe</c>, which the committed files are made with. Another version may
    /// give other instructions for the same source, and that is no defect of the source.
    /// </summary>
    public const string Version = "16.2.0";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static string Program => OperatingSystem.IsWindows()
        ? Path.Combine(Repository.Root, "tools", "glslangValidator.exe")
        : "glslangValidator";

    /// <summary>Why this computer cannot compare the shaders with their sources, or null.</summary>
    public static string? Lack { get; } = FindLack();

    /// <summary>The words of the SPIR-V that a source gives.</summary>
    public static byte[] Compile(string source, string target)
    {
        BoundedChildProcess.Result result = BoundedChildProcess.Run(
            new ProcessStartInfo(Program, ["-V", source, "-o", target]), Limit, Limit);
        return result.ExitCode == 0
            ? File.ReadAllBytes(target)
            : throw new InvalidOperationException($"{source} does not compile: {result.Stdout}");
    }

    private static string? FindLack()
    {
        try
        {
            BoundedChildProcess.Result result = BoundedChildProcess.Run(
                new ProcessStartInfo(Program, ["--version"]), Limit, Limit);
            return result.Stdout.Contains($":{Version}", StringComparison.Ordinal)
                ? null
                : $"Requires glslangValidator {Version}, which made the committed files; this one is another version.";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return $"Requires glslangValidator {Version} on the PATH.";
        }
    }
}

/// <summary>A <see cref="FactAttribute"/> skipped without the compiler that made the committed shaders.</summary>
public sealed class RequiresShaderCompilerFactAttribute : FactAttribute
{
    public RequiresShaderCompilerFactAttribute() => Skip = ShaderCompiler.Lack;
}
