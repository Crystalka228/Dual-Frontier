using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The assembly of a mod that a test writes, for what no fixture project can hold: a type whose base is in
/// an assembly that is nowhere.
/// </summary>
internal sealed class WrittenAssembly
{
    private readonly PersistedAssemblyBuilder _assembly;
    private readonly ModuleBuilder _module;

    internal WrittenAssembly(string name)
    {
        _assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        _module = _assembly.DefineDynamicModule(name);
    }

    /// <summary>An interface in the assembly <paramref name="assemblyName"/>, which is written nowhere.</summary>
    internal static Type InterfaceOfAnAbsentAssembly(string assemblyName)
        => new PersistedAssemblyBuilder(new AssemblyName(assemblyName), typeof(object).Assembly)
            .DefineDynamicModule(assemblyName)
            .DefineType(
                assemblyName + ".IAbsent", TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract)
            .CreateType();

    /// <summary>A public interface, for a type of another assembly to be built on.</summary>
    internal WrittenAssembly WithInterface(string name, out Type type)
    {
        type = _module.DefineType(name, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract).CreateType();
        return this;
    }

    /// <summary>A public component that other mods may read.</summary>
    internal WrittenAssembly WithReadableComponent(string name, params Type[] more)
    {
        TypeBuilder type = _module.DefineType(name, TypeAttributes.Public, typeof(object), [typeof(IComponent), .. more]);
        type.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(ModAccessibleAttribute).GetConstructor([])!, [],
            [typeof(ModAccessibleAttribute).GetProperty(nameof(ModAccessibleAttribute.Read))!], [true]));
        type.CreateType();
        return this;
    }

    internal WrittenAssembly WithInternalEvent(string name)
    {
        _module.DefineType(name, TypeAttributes.NotPublic, typeof(object), [typeof(IEvent)]).CreateType();
        return this;
    }

    /// <summary>An <see cref="IMod"/> that does nothing.</summary>
    internal WrittenAssembly WithEntryPoint(string name, bool isPublic = true)
    {
        TypeBuilder type = _module.DefineType(
            name, isPublic ? TypeAttributes.Public : TypeAttributes.NotPublic, typeof(object), [typeof(IMod)]);
        foreach (MethodInfo method in typeof(IMod).GetMethods())
        {
            Type[] parameters = Array.ConvertAll(method.GetParameters(), parameter => parameter.ParameterType);
            type.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), parameters)
                .GetILGenerator().Emit(OpCodes.Ret);
        }
        type.CreateType();
        return this;
    }

    internal void SaveTo(string directory)
        => _assembly.Save(Path.Combine(directory, _assembly.GetName().Name + ".dll"));
}
