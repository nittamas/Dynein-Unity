#nullable enable

using UnityEngine;

namespace Dynein.Unity
{
    /// <summary>
    /// <para>
    /// Standard Unity Flow Set containing its type system and node registry. UnityFlowGraph shares its
    /// types. Compose custom Flow Sets using RegisterUnityTypes and RegisterUnityNodes.
    /// </para>
    /// <para>
    /// 標準 Unity 用途セットの定義(型システム + ノードレジストリ)。 標準ノードに加えて GameObject / Transform / ベクトル演算などの標準 Unity ノードが使える。
    /// エディタ側(UnityFlowGraph)もこの types を共有する。  ゲーム側の用途セットが「標準 + 標準 Unity + 独自」を組みたい場合は、 RegisterUnityTypes /
    /// RegisterUnityNodes を自分の型システム・レジストリへ適用する。
    /// </para>
    /// </summary>
    public static class UnityFlowSet
    {
        public static GraphTypeSystem types { get; } = CreateTypes();
        public static NodeRegistry registry { get; } = CreateRegistry();

        /// <summary>Registers Unity types and conversions in a Flow Set type system.</summary>
        public static void RegisterUnityTypes(GraphTypeSystem t)
        {
            t.RegisterType<Vector2>("vector2");
            t.RegisterType<Vector3>("vector3");
            t.RegisterType<Quaternion>("quaternion");
            t.RegisterType<Color>("color");
            t.RegisterType<GameObject>("gameobject");
            t.RegisterType<Transform>("transform");
            t.RegisterType<Component>("component");

            // 値型リテラル(Blackboard の初期値・入力欄の値を .flow に書く。{"x":1,"y":2,"z":3} 形式)
            t.RegisterLiteral<Vector2>();
            t.RegisterLiteral<Vector3>();
            t.RegisterLiteral<Quaternion>();
            t.RegisterLiteral<Color>();

            // Vector2 ↔ Vector3(Unity の暗黙変換と同じ。3→2 は z を捨てる)
            t.RegisterConversion<Vector2, Vector3>(v => v);
            t.RegisterConversion<Vector3, Vector2>(v => v);

            // Log などの文字列化用
            t.RegisterConversion<Vector2, string>(v => v.ToString());
            t.RegisterConversion<Vector3, string>(v => v.ToString());
            t.RegisterConversion<Quaternion, string>(v => v.ToString());
            t.RegisterConversion<Color, string>(v => v.ToString());
            t.RegisterConversion<GameObject, string>(v => v ? v.name : "(destroyed)");
        }

        /// <summary>Registers standard Unity nodes in a Flow Set node registry.</summary>
        public static void RegisterUnityNodes(NodeRegistry r)
            => r.RegisterAssembly(typeof(UnityFlowSet).Assembly);

        static GraphTypeSystem CreateTypes()
        {
            var t = GraphTypeSystem.CreateStandard();
            RegisterUnityTypes(t);
            return t;
        }

        static NodeRegistry CreateRegistry()
        {
            var r = NodeRegistry.CreateWithStandardNodes(types);
            RegisterUnityNodes(r);
            return r;
        }
    }
}
