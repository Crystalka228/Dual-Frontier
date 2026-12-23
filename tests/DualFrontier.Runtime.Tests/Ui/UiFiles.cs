using DualFrontier.Runtime.Ui;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>The files the views are drawn with, as they lie in the repository.</summary>
internal static class UiFiles
{
    public static string AssetRoot { get; } = Path.Combine(Repository.Root, "assets");
    public static string Atlas { get; } = Path.Combine(AssetRoot, "fonts", "ui.dfatlas");
    public static UiFonts Fonts { get; } = UiFonts.Load(Atlas);
}
