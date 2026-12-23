using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// A mod with a type that is built on an assembly which is not there. A regular mod works without the type,
/// as one with an absent optional dependency must (MOD_OS_ARCHITECTURE section 2.2, field reference), and
/// the loader, the validator and the capability ledger agree on it. A shared mod is refused (section 5.3,
/// loader rules).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class TypesThatDoNotLoadTests
{
    [Fact]
    public void ARegularMod_WorksWithoutTheType_AndOwnsTheOthers()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.regular";
        string path = mods.Write(id, "regular");
        WriteMod(path, id, withEntryPoint: true);

        PipelineResult result = h.Apply(path);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        h.ActiveIds().Should().Equal(id);
        h.Pipeline.GetKernelCapabilitiesForTests().Capabilities
            .Should().BeEquivalentTo($"mod.{id}.read:{id}.Whole");
    }

    [Fact]
    public void ARegularMod_WithoutAnEntryPoint_IsToldWhatDidNotLoad()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.pointless";
        string path = mods.Write(id, "regular");
        WriteMod(path, id, withEntryPoint: false);

        PipelineResult result = h.Apply(path);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should()
            .Contain("does not contain an IMod implementation").And.Contain($"{id}.vendor");
    }

    [Fact]
    public void ASharedMod_IsRefused_ForTheMissingFile()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.types.shared";
        string path = mods.Write(id, "shared");
        WriteMod(path, id, withEntryPoint: false);

        PipelineResult result = h.Apply(path);

        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.Message.Should().Contain("Failed to load shared mod").And.Contain($"{id}.vendor");
        error.FileAtFault.Should().BeTrue();
    }

    /// <summary>
    /// Writes <c>{id}.dll</c> with a component that loads and one whose interface is in <c>{id}.vendor</c>,
    /// an assembly that is written nowhere.
    /// </summary>
    private static void WriteMod(string directory, string id, bool withEntryPoint)
    {
        Type absent = new PersistedAssemblyBuilder(new AssemblyName(id + ".vendor"), typeof(object).Assembly)
            .DefineDynamicModule(id + ".vendor")
            .DefineType(id + ".IAbsent", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract)
            .CreateType();

        var assembly = new PersistedAssemblyBuilder(new AssemblyName(id), typeof(object).Assembly);
        ModuleBuilder module = assembly.DefineDynamicModule(id);
        DefineReadableComponent(module, id + ".Whole");
        DefineReadableComponent(module, id + ".Broken", absent);
        if (withEntryPoint)
            DefineEntryPoint(module, id + ".Entry");
        assembly.Save(Path.Combine(directory, id + ".dll"));
    }

    private static void DefineReadableComponent(ModuleBuilder module, string name, params Type[] more)
    {
        TypeBuilder type = module.DefineType(name, TypeAttributes.Public, typeof(object), [typeof(IComponent), .. more]);
        type.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(ModAccessibleAttribute).GetConstructor([])!, [],
            [typeof(ModAccessibleAttribute).GetProperty(nameof(ModAccessibleAttribute.Read))!], [true]));
        type.CreateType();
    }

    private static void DefineEntryPoint(ModuleBuilder module, string name)
    {
        TypeBuilder type = module.DefineType(name, TypeAttributes.Public, typeof(object), [typeof(IMod)]);
        foreach (MethodInfo method in typeof(IMod).GetMethods())
        {
            Type[] parameters = Array.ConvertAll(method.GetParameters(), parameter => parameter.ParameterType);
            type.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), parameters)
                .GetILGenerator().Emit(OpCodes.Ret);
        }
        type.CreateType();
    }
}
