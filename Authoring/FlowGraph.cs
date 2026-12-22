#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// General-purpose authoring graph containing the standard nodes. To create a Flow Set, declare a Graph
    /// subclass and subclasses of the desired nodes in the same assembly, and register the graph with
    /// FlowGraphExporter.Register. Use class names as node display names, untyped ports for execution, and
    /// typed ports for values. Connections follow FlowGraphConnections, and Auto ports infer their type
    /// from connections.
    /// </para>
    /// <para>
    /// 標準ノードだけを持つ汎用の編集グラフ。用途セットを作るときは、同じアセンブリ内に Graph 派生と必要なノードの派生を定義し、FlowGraphExporter.Register
    /// で登録する。ノードの表示名はクラス名を使い、実行ピンは型なしポート、値は型付きポートで表す。接続規則は FlowGraphConnections に従い、Auto は接続から型を推論する。
    /// </para>
    /// </summary>
    [Serializable]
    [Graph(assetExtension)]
    public class FlowGraph : Graph
    {
        public const string assetExtension = "flowgraph";

        public override void OnEnable() => FlowGraphExporter.RegisterEditorTypes(this);

        // 登録 enum を変数・定数の型候補に加える
        protected override IEnumerable<Type> BuildAvailableVariableTypes(IReadOnlyCollection<Type> baseSupportedTypes)
            => FlowGraphExporter.WithEditorTypes(this, baseSupportedTypes);
        protected override IEnumerable<Type> BuildAvailableConstantTypes(IReadOnlyCollection<Type> baseSupportedTypes)
            => FlowGraphExporter.WithEditorTypes(this, baseSupportedTypes);

        [MenuItem("Assets/Create/Dynein/Flow Graph")]
        static void CreateAsset()
            => GraphAssetCreation.Prompt<FlowGraph>("New FlowGraph." + assetExtension, () => new Start());

        /// <summary>
        /// Schedules automatic type adaptation and reports graph diagnostics. Call the same helper from a
        /// custom graph's override.
        /// </summary>
        public override void OnGraphChanged(GraphLogger graphLogger)
            => FlowGraphDiagnostics.OnGraphChanged(this, graphLogger);

        /// <summary>Allows Dynein's additional implicit conversions. Use the same helper in custom graphs.</summary>
        public override bool IsConnectionAllowed(IPort output, IPort input)
            => FlowGraphConnections.IsAllowed(output, input) || base.IsConnectionAllowed(output, input);
    }

    /// <summary>
    /// <para>
    /// Additional connection rules for graphs: int to float and int/float to string. Potentially failing or
    /// lossy conversions such as float to int and string to number require explicit conversion nodes. Auto
    /// nodes can also widen their current numeric type to accept a connection.
    /// </para>
    /// <para>
    /// グラフの追加接続規則。int から float、および int / float から string への変換を許可する。float から
    /// int、文字列から数値など、情報欠落や失敗があり得る変換は明示的に行う。Auto ノードは接続に合わせた数値型の拡大も許可する。
    /// </para>
    /// </summary>
    public static class FlowGraphConnections
    {
        public static bool IsAllowed(IPort output, IPort input)
        {
            var source = output.DataType;
            var target = input.DataType;
            if (source == null || target == null || source == typeof(Untyped) || target == typeof(Untyped)) return false;
            if (FlowNodeBase.IsCompatible(target, source)) return true;
            return input.GetNode() is FlowNodeBase node
                   && (node.AcceptsAutoWidening(input, source) || (source == typeof(object) && node.AcceptsObjectSource(input)));
        }
    }
}
