using System;
using System.IO;

namespace DualFrontier.Modding.Tests.Sharing;

/// <summary>
/// The mods that the build deployed beside the tests, one directory each under <c>Fixtures/</c> with the
/// name of its assembly (TESTING_STRATEGY section 2.3, fixture mod projects). A test asks for a mod by its
/// purpose and not by a path.
/// </summary>
internal static class TestModPaths
{
    /// <summary>The directory of the mod whose assembly has this name.</summary>
    public static string Of(string assemblyName)
        => Path.Combine(AppContext.BaseDirectory, "Fixtures", assemblyName);

    /// <summary>The shared mod that defines <c>SharedTestEvent</c>.</summary>
    public static string SharedEvents => Of("tests.shared.events");

    /// <summary>Publishes <c>SharedTestEvent</c>.</summary>
    public static string PublisherMod => Of("Fixture.PublisherMod");

    /// <summary>Subscribes to <c>SharedTestEvent</c>.</summary>
    public static string SubscriberMod => Of("Fixture.SubscriberMod");

    /// <summary>
    /// A regular mod that exports an event and a contract type, which only a shared mod may do
    /// (MOD_OS_ARCHITECTURE section 5.7, contract types must live in shared mods).
    /// </summary>
    public static string BadRegularMod => Of("Fixture.BadRegularMod");

    /// <summary>
    /// A shared mod with an <c>IMod</c>, which it may not have (MOD_OS_ARCHITECTURE section 5.4,
    /// restrictions on shared mods).
    /// </summary>
    public static string BadSharedModWithIMod => Of("tests.bad.shared");

    public static string DependsOnAnother => Of("Fixture.RegularMod_DependsOnAnother");
    public static string DependedOn => Of("Fixture.RegularMod_DependedOn");
    public static string CyclicA => Of("Fixture.RegularMod_CyclicA");
    public static string CyclicB => Of("Fixture.RegularMod_CyclicB");
    public static string MissingRequired => Of("Fixture.RegularMod_MissingRequired");
    public static string MissingOptional => Of("Fixture.RegularMod_MissingOptional");
    public static string BadApiVersion => Of("Fixture.RegularMod_BadApiVersion");
    public static string DepsBadVersion => Of("Fixture.RegularMod_DepsBadVersion");
    public static string DependsOnBadApi => Of("Fixture.RegularMod_DependsOnBadApi");
    public static string ReplacesCombat => Of("Fixture.RegularMod_ReplacesCombat");
    public static string ReplacesCombatAlt => Of("Fixture.RegularMod_ReplacesCombat_Alt");
    public static string ReplacesProtected => Of("Fixture.RegularMod_ReplacesProtected");
    public static string ReplacesUnknown => Of("Fixture.RegularMod_ReplacesUnknown");
}
