#nullable enable

using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Maps type-dependent port colors and icons. For each Flow Set, derive a mapper and attach
    /// [DataTypeStyleMapper(typeof(YourGraph))] to scope the styles to that graph type.
    /// </para>
    /// <para>
    /// 型ごとのポートの色とアイコンを設定する。用途セットごとに派生クラスを作り、[DataTypeStyleMapper(typeof(グラフ型))] を付けて対象グラフを限定する。
    /// </para>
    /// </summary>
    public abstract class FlowDataTypeStyles : DataTypeStyleMapper
    {
        const string subgraphIconPath = "Packages/com.tankenworks.dynein/Editor/Icons/Dynein.png";
        internal static readonly Color anyColor = new(0.8f, 0.8f, 0.8f);
        internal static readonly Color unresolvedColor = new(0.5f, 0.5f, 0.5f);

        protected FlowDataTypeStyles()
        {
            Register(typeof(object), anyColor);

            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(subgraphIconPath);
            // アイコンが null の Register はアイコンを消してしまうため、読めなければ色だけにする
            if (icon != null)
            {
                Register(typeof(GraphRuntimeAsset), icon, Color.white);
                Register(typeof(GraphObject), icon, Color.white);
            }
            else
            {
                Register(typeof(GraphRuntimeAsset), Color.white);
                Register(typeof(GraphObject), Color.white);
            }
        }
    }

    [DataTypeStyleMapper(typeof(FlowGraph))]
    sealed class FlowGraphDataTypeStyles : FlowDataTypeStyles { }
}
