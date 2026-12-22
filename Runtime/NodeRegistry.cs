#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Maps runtime type names to node classes for a Flow Set. Register only supported nodes and share the
    /// same GraphTypeSystem across compilation, execution and authoring. Reflection metadata is cached at
    /// registration.
    /// </para>
    /// <para>
    /// 用途セットのランタイム型名と実行ノードクラスの対応表。利用可能なノードを登録し、コンパイル・実行・エディタで同じ型システムを共有する。リフレクション情報は登録時にキャッシュする。
    /// </para>
    /// </summary>
    public sealed class NodeRegistry
    {
        /// <summary>Shared registry of standard nodes. Use CreateWithStandardNodes to extend it independently.</summary>
        public static NodeRegistry Default => defaultRegistry ??= CreateWithStandardNodes();

        /// <summary>Type system for this Flow Set.</summary>
        public GraphTypeSystem types { get; }

        public NodeRegistry(GraphTypeSystem? types = null) => this.types = types ?? GraphTypeSystem.Default;

        /// <summary>Creates a new registry with standard nodes, optionally using a supplied type system.</summary>
        public static NodeRegistry CreateWithStandardNodes(GraphTypeSystem? types = null)
        {
            var registry = new NodeRegistry(types);
            registry.RegisterAssembly(typeof(NodeRegistry).Assembly);
            return registry;
        }

        internal sealed class Entry
        {
            public Entry(string typeName, Type type)
            {
                this.typeName = typeName;
                this.type = type;
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    fields[f.Name] = f;
                }
            }

            public readonly string typeName;
            public readonly Type type;
            public readonly Dictionary<string, FieldInfo> fields = new();

            public GraphNodeCore Create() => (GraphNodeCore)Activator.CreateInstance(type);
        }

        readonly Dictionary<string, Entry> entries = new();
        static NodeRegistry? defaultRegistry;

        /// <summary>Registers a node under its GraphNodeType attribute name.</summary>
        public void Register<T>() where T : GraphNodeCore, new() => Register(typeof(T));

        public void Register(Type type)
        {
            var attr = type.GetCustomAttribute<GraphNodeTypeAttribute>();
            if (attr == null) throw new ArgumentException($"{type.Name} is missing [GraphNodeType]");
            Register(attr.name, type);
        }

        public void Register(string typeName, Type type)
        {
            if (!typeof(GraphNodeCore).IsAssignableFrom(type) || type.IsAbstract)
                throw new ArgumentException($"{type.Name} is not a concrete GraphNodeCore class");
            entries[typeName] = new Entry(typeName, type);
        }

        /// <summary>Registers all node classes marked with GraphNodeType in the assembly.</summary>
        public void RegisterAssembly(Assembly assembly)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.IsAbstract) continue;
                if (!typeof(GraphNodeCore).IsAssignableFrom(type)) continue;
                if (type.GetCustomAttribute<GraphNodeTypeAttribute>() == null) continue;
                Register(type);
            }
        }

        internal Entry Get(string typeName)
        {
            if (entries.TryGetValue(typeName, out var entry)) return entry;
            throw new GraphFormatException($"Unregistered node type \"{typeName}\"");
        }
    }
}
