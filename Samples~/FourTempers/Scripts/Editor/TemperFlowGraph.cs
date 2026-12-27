using System;
using Dynein.Authoring;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace FourTempers.Authoring
{
    /// <summary>
    /// <para>
    /// The editor side of TemperFlowSet: the graph asset (.temperflowgraph) you edit. Whenever it is saved, it
    /// is converted to a .flow file of the same name, and only that file is used at run time. To make a Flow
    /// Set of your own, copy this file and change the names.
    /// </para>
    /// <para>
    /// TemperFlowSet のエディタ側。編集するグラフアセット(.temperflowgraph)を定義する。保存するたびに同名の .flow へ変換され、
    /// 実行時に使うのは .flow だけ。自分の用途セットを作るときは、このファイルをコピーして名前を変えればよい。
    /// </para>
    /// </summary>
    [Serializable]
    [Graph(assetExtension)]
    public sealed class TemperFlowGraph : Graph
    {
        public const string assetExtension = "temperflowgraph";

        [MenuItem("Assets/Create/Dynein/Four Tempers Flow Graph")]
        static void CreateAsset()
            => GraphAssetCreation.Prompt<TemperFlowGraph>("New TemperFlowGraph." + assetExtension, () => new Start());

        // Tells the exporter which extension and which types belong to this graph.
        // このグラフの拡張子と、使える型を、.flow への変換処理に登録する。
        [InitializeOnLoadMethod]
        static void Register()
            => FlowGraphExporter.Register<TemperFlowGraph>(assetExtension, TemperFlowSet.types);

        // The rest hands over to Dynein: type adaptation, error checks and extra connections.
        // 以下は Dynein に任せる。型の自動調整、エラー表示、型が違うポート同士の接続判定。
        public override void OnEnable() => FlowGraphExporter.RegisterEditorTypes(this);
        public override void OnGraphChanged(GraphLogger logger) => FlowGraphDiagnostics.OnGraphChanged(this, logger);
        public override bool IsConnectionAllowed(IPort output, IPort input)
            => FlowGraphConnections.IsAllowed(output, input) || base.IsConnectionAllowed(output, input);
    }

    [DataTypeStyleMapper(typeof(TemperFlowGraph))]
    sealed class TemperFlowDataTypeStyles : FlowDataTypeStyles { }

    // Graph Toolkit lists the nodes that are in the same assembly as the graph. Deriving from a standard
    // node is all it takes to offer it here; leaving one out keeps the node library short.
    // ノードの一覧には、グラフと同じアセンブリのノードだけが並ぶ。標準ノードは、派生クラスを置くだけで使えるようになる。
    // 使わないものは置かなければよく、その分だけ一覧が短くなる。
    [Serializable] public sealed class Start : Dynein.Authoring.Start { }
    [Serializable] public sealed class Wait : Dynein.Authoring.Wait { }
    [Serializable] public sealed class If : Dynein.Authoring.If { }
    [Serializable] public sealed class Set : Dynein.Authoring.Set { }
    [Serializable] public sealed class Add : Dynein.Authoring.Add { }
    [Serializable] public sealed class Call : Dynein.Authoring.Call { }
    [Serializable] public sealed class CallWith : Dynein.Authoring.CallWith { }
    [Serializable] public sealed class Race : Dynein.Authoring.Race { }
    [Serializable] public sealed class GetMember : Dynein.Authoring.GetMember { }
}
