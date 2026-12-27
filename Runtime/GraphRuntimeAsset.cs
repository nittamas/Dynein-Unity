#nullable enable

using System;
using UnityEngine;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// An imported subgraph reference, mapping a graph type name to an asset.
    /// </para>
    /// <para>
    /// .flow の imports 1件(グラフ型名 → 参照アセット)。 インポータが JSON の imports([{name, path}])からアセット参照へ解決して埋める。
    /// </para>
    /// </summary>
    [Serializable]
    public struct GraphImport
    {
        public string name;
        public GraphRuntimeAsset asset;
    }

    /// <summary>
    /// <para>
    /// Asset containing compiled-runtime-format JSON (.flow), imported by GraphRuntimeAssetImporter. Its
    /// dedicated type distinguishes executable graph assets from other TextAssets in object pickers.
    /// </para>
    /// <para>
    /// ランタイムフォーマット (.flow) の JSON を保持する専用アセット型。GraphRuntimeAssetImporter が生成し、アセット選択では通常の TextAsset と区別できる。
    /// </para>
    /// </summary>
    [Icon("Packages/com.tankenworks.dynein/Editor/Icons/FlowAsset.png")]
    public sealed class GraphRuntimeAsset : ScriptableObject
    {
        [TextArea(10, 40)]
        public string json = "";

        /// <summary>
        /// <para>
        /// Imported subgraph references used for runtime type resolution. GUID-based asset references survive
        /// asset moves and renames and become build dependencies.
        /// </para>
        /// <para>
        /// このグラフが参照するサブグラフ。インポート後は GUID ベースのアセット参照なので サブグラフの移動・リネームに耐え、ビルドにも通常のアセット依存として含まれる。
        /// 実行時の型名解決(GraphDefinition.imports)に使われる。
        /// </para>
        /// </summary>
        public GraphImport[] imports = Array.Empty<GraphImport>();
    }
}
