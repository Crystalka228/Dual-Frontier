namespace DualFrontier.Analyzers.Tests.Rules.Architecture;

/// <summary>
/// The part of the engine that DFK012_A and DFK012_B look at, under its full names: the
/// attribute, the two component surfaces and the base class of a system.
/// </summary>
internal static class SystemAccessFixture
{
    /// <summary>A source file: the usings, the engine, then <paramref name="body"/>.</summary>
    public static string With(string body) => Engine + body;

    private const string Engine = """
        using System;
        using App;
        using DualFrontier.Contracts.Analyzer;
        using DualFrontier.Contracts.Attributes;
        using DualFrontier.Contracts.Core;
        using DualFrontier.Contracts.Sdk;
        using DualFrontier.Core.ECS;
        using DualFrontier.Core.Interop;
        using PosAlias = App.Position;

        namespace DualFrontier.Contracts.Core
        {
            public interface IComponent { }
            public interface IEvent { }
            public readonly struct EntityId { }
        }

        namespace DualFrontier.Contracts.Attributes
        {
            [AttributeUsage(AttributeTargets.Class, Inherited = false)]
            public sealed class SystemAccessAttribute : Attribute
            {
                public SystemAccessAttribute(Type[] reads, Type[] writes) { }
            }

            public sealed class BridgeImplementationAttribute : Attribute { }
        }

        namespace DualFrontier.Contracts.Analyzer
        {
            public sealed class ReservedStubAttribute : Attribute { }
        }

        namespace DualFrontier.Contracts.Sdk
        {
            public interface ISystemContext
            {
                bool TryGetComponent<T>(EntityId id, out T value) where T : unmanaged, IComponent;
                bool HasComponent<T>(EntityId id) where T : unmanaged, IComponent;
                T GetComponent<T>(EntityId id) where T : unmanaged, IComponent;
                IDisposable AcquireSpan<T>() where T : unmanaged, IComponent;
                IDisposable BeginBatch<T>() where T : unmanaged, IComponent;
                int CreateComposite<T>() where T : unmanaged;
                void Publish<T>(T evt) where T : IEvent;
                void Subscribe<T>(Action<T> handler) where T : IEvent;
            }
        }

        namespace DualFrontier.Core.Interop
        {
            public sealed class NativeWorld
            {
                public bool TryGetComponent<T>(EntityId id, out T value) where T : unmanaged { value = default; return false; }
                public T GetComponent<T>(EntityId id) where T : unmanaged => default;
                public bool HasComponent<T>(EntityId id) where T : unmanaged => false;
                public int GetComponents<T>(EntityId[] ids, T[] values) where T : unmanaged => 0;
                public int GetComponentCount<T>() where T : unmanaged => 0;
                public IDisposable AcquireSpan<T>() where T : unmanaged => null;
                public IDisposable BeginBatch<T>() where T : unmanaged => null;
                public void AddComponent<T>(EntityId id, T value) where T : unmanaged { }
                public void AddComponents<T>(EntityId[] ids, T[] values) where T : unmanaged { }
                public void RemoveComponent<T>(EntityId id) where T : unmanaged { }
                public int CreateSet<T>() where T : unmanaged => 0;
            }
        }

        namespace DualFrontier.Core.ECS
        {
            public abstract class SystemBase
            {
                protected NativeWorld NativeWorld => null;
                protected object ManagedStore<T>() where T : class, IComponent => null;
            }
        }

        namespace App
        {
            public struct Position : IComponent { }
            public struct Needs : IComponent { }
            public struct Slot<T> : IComponent where T : unmanaged { }
            public struct Box<T> : IComponent { }
            public class Diary : IComponent { }
            public struct Hit : IEvent { }
            public struct Both : IEvent, IComponent { }
        }

        """;
}
