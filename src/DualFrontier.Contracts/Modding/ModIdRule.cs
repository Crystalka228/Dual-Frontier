using System.Text.RegularExpressions;

namespace DualFrontier.Contracts.Modding;

/// <summary>
/// What a legal mod id is, for the id of a mod and for the ids it depends on alike
/// (MOD_OS_ARCHITECTURE section 2.2, field reference). A mod whose id broke the rule could be
/// loaded, but no other mod could depend on it.
/// </summary>
internal static class ModIdRule
{
    /// <summary>The rule in words, to end the sentence "a mod id is ...".</summary>
    internal const string InWords =
        "small letters, digits and dots, with at least one dot and no empty part, " +
        "such as 'com.example.voidmagic'";

    // \z and not $, which would let a line break at the end pass.
    private static readonly Regex s_pattern =
        new(@"\A[a-z0-9]+(\.[a-z0-9]+)+\z", RegexOptions.Compiled);

    internal static bool IsLegal(string? id) => id is not null && s_pattern.IsMatch(id);
}
