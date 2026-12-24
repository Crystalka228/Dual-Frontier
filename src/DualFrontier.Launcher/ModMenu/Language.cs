using System;
using System.Globalization;
using DualFrontier.Core.Diagnostics;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>The languages the engine speaks to a player in.</summary>
internal enum Language
{
    English,
    Russian,
}

/// <summary>Which language a player gets.</summary>
internal static class Languages
{
    /// <summary>The variable of the environment that names the language, as <c>ru</c> or <c>en</c>.</summary>
    public const string Variable = "DUALFRONTIER_LANGUAGE";

    /// <summary>The one the environment names, or else that of the system.</summary>
    public static Language OfThisComputer()
    {
        string? named = Environment.GetEnvironmentVariable(Variable);
        if (!string.IsNullOrEmpty(named) && Named(named) is null)
        {
            EngineLog.Shared.Write(
                EngineLogLevel.Warning, "launcher", $"{Variable} is '{named}' and not 'ru' or 'en', so the language is that of the system");
        }
        return Choose(named, CultureInfo.CurrentUICulture);
    }

    /// <summary>
    /// The named language, or else Russian for a system in Russian, Ukrainian or Belarusian, and English for
    /// every other one.
    /// </summary>
    internal static Language Choose(string? named, CultureInfo system)
        => Named(named) ?? (system.TwoLetterISOLanguageName is "ru" or "uk" or "be" ? Language.Russian : Language.English);

    private static Language? Named(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "ru" => Language.Russian,
        "en" => Language.English,
        _ => null,
    };
}
