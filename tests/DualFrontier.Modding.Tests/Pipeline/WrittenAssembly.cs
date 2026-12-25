using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The assembly of a mod that a test writes, for what no fixture project can hold: a type whose base is in
/// an assembly that is nowhere, or a component that the next version of the mod lays out in another way.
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

    /// <summary>A public class with one public static field that takes anything.</summary>
    internal WrittenAssembly WithStaticField(string name, string field)
    {
        TypeBuilder type = _module.DefineType(name, TypeAttributes.Public);
        type.DefineField(field, typeof(object), FieldAttributes.Public | FieldAttributes.Static);
        type.CreateType();
        return this;
    }

    /// <summary>A public unmanaged component with the fields.</summary>
    internal WrittenAssembly WithComponent(string name, out Type type, params Type[] fields)
    {
        TypeBuilder builder = _module.DefineType(
            name, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout, typeof(ValueType),
            [typeof(IComponent)]);
        for (int i = 0; i < fields.Length; i++)
            builder.DefineField("Field" + i, fields[i], FieldAttributes.Public);
        type = builder.CreateType();
        return this;
    }

    /// <summary>
    /// An <see cref="IMod"/> that does nothing, but what the arguments say: its <c>Initialize</c> registers a
    /// component, or throws.
    /// </summary>
    internal WrittenAssembly WithEntryPoint(
        string name, bool isPublic = true, Type? registers = null, bool throwsInInitialize = false)
    {
        TypeBuilder type = _module.DefineType(
            name, isPublic ? TypeAttributes.Public : TypeAttributes.NotPublic, typeof(object), [typeof(IMod)]);
        foreach (MethodInfo method in typeof(IMod).GetMethods())
        {
            Type[] parameters = Array.ConvertAll(method.GetParameters(), parameter => parameter.ParameterType);
            ILGenerator body = type.DefineMethod(
                method.Name, MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), parameters).GetILGenerator();
            if (method.Name == nameof(IMod.Initialize))
            {
                if (registers is not null)
                {
                    body.Emit(OpCodes.Ldarg_1);
                    body.Emit(OpCodes.Callvirt, typeof(IModApi).GetMethod(nameof(IModApi.RegisterComponent))!.MakeGenericMethod(registers));
                }
                if (throwsInInitialize)
                    body.ThrowException(typeof(InvalidOperationException));
            }
            body.Emit(OpCodes.Ret);
        }
        type.CreateType();
        return this;
    }

    internal void SaveTo(string directory)
        => _assembly.Save(Path.Combine(directory, _assembly.GetName().Name + ".dll"));

    /// <summary>Loads it into <paramref name="context"/> without a file.</summary>
    internal Assembly LoadInto(AssemblyLoadContext context)
    {
        using var file = new MemoryStream();
        _assembly.Save(file);
        file.Position = 0;
        return context.LoadFromStream(file);
    }
}
