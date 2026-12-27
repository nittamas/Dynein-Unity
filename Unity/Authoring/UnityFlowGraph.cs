#nullable enable

using System;
using System.Collections.Generic;
using Dynein.Authoring;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace Dynein.Unity.Authoring
{
    /// <summary>
    /// <para>
    /// Authoring graph for the standard Unity Flow Set. Converts .unityflowgraph into .flow data executable
    /// by DyneinFlowRunner or a host using UnityFlowSet.registry.
    /// </para>
    /// <para>
    /// 標準 Unity 用途セットのグラフ(.unityflowgraph → .flow に変換)。 標準ノード + 標準 Unity ノード(GameObject / Transform /
    /// ベクトル演算など)が使える。 実行は DyneinFlowRunner(または UnityFlowSet.registry を使うホスト)。
    /// </para>
    /// </summary>
    [Serializable]
    [Graph(assetExtension)]
    public class UnityFlowGraph : Graph
    {
        public override void OnEnable() => FlowGraphExporter.RegisterEditorTypes(this);

        // 登録 enum を変数・定数の型候補に加える
        protected override IEnumerable<Type> BuildAvailableVariableTypes(IReadOnlyCollection<Type> baseSupportedTypes)
            => FlowGraphExporter.WithEditorTypes(this, baseSupportedTypes);
        protected override IEnumerable<Type> BuildAvailableConstantTypes(IReadOnlyCollection<Type> baseSupportedTypes)
            => FlowGraphExporter.WithEditorTypes(this, baseSupportedTypes);

        public const string assetExtension = "unityflowgraph";

        [MenuItem("Assets/Create/Dynein/Unity Flow Graph")]
        static void CreateAsset()
            => GraphAssetCreation.Prompt<UnityFlowGraph>("New UnityFlowGraph." + assetExtension, () => new Start());

        public override void OnGraphChanged(GraphLogger graphLogger)
            => FlowGraphDiagnostics.OnGraphChanged(this, graphLogger);

        /// <summary>Allows Dynein's additional implicit connections.</summary>
        public override bool IsConnectionAllowed(IPort output, IPort input)
            => FlowGraphConnections.IsAllowed(output, input) || base.IsConnectionAllowed(output, input);
    }

    static class UnityFlowGraphRegistration
    {
        [InitializeOnLoadMethod]
        static void Register()
            => FlowGraphExporter.Register<UnityFlowGraph>(UnityFlowGraph.assetExtension, UnityFlowSet.types);
    }

    /// <summary>ポートの色・アイコン</summary>
    [DataTypeStyleMapper(typeof(UnityFlowGraph))]
    sealed class UnityFlowGraphDataTypeStyles : FlowDataTypeStyles { }

    // ============================================================
    // 標準ノードの取り込み(GTK の同一アセンブリ掲載規則のためのサブクラス)
    // 継承元はコア側(Dynein.Authoring)にあり、他の用途セットはそちらを直接サブクラスするため
    // ここは終端でよい = sealed
    // ============================================================

    [Serializable] public sealed class Start : Dynein.Authoring.Start { }
    [Serializable] public sealed class Log : Dynein.Authoring.Log { }
    [Serializable] public sealed class Wait : Dynein.Authoring.Wait { }
    [Serializable] public sealed class WaitFrame : Dynein.Authoring.WaitFrame { }
    [Serializable] public sealed class If : Dynein.Authoring.If { }
    [Serializable] public sealed class Switch : Dynein.Authoring.Switch { }
    [Serializable] public sealed class Set : Dynein.Authoring.Set { }
    [Serializable] public sealed class Add : Dynein.Authoring.Add { }
    [Serializable] public sealed class Subtract : Dynein.Authoring.Subtract { }
    [Serializable] public sealed class Multiply : Dynein.Authoring.Multiply { }
    [Serializable] public sealed class Divide : Dynein.Authoring.Divide { }
    [Serializable] public sealed class Min : Dynein.Authoring.Min { }
    [Serializable] public sealed class Max : Dynein.Authoring.Max { }
    [Serializable] public sealed class Clamp : Dynein.Authoring.Clamp { }
    [Serializable] public sealed class Modulo : Dynein.Authoring.Modulo { }
    [Serializable] public sealed class And : Dynein.Authoring.And { }
    [Serializable] public sealed class Or : Dynein.Authoring.Or { }
    [Serializable] public sealed class Not : Dynein.Authoring.Not { }
    [Serializable] public sealed class Equal : Dynein.Authoring.Equal { }
    [Serializable] public sealed class Greater : Dynein.Authoring.Greater { }
    [Serializable] public sealed class GreaterOrEqual : Dynein.Authoring.GreaterOrEqual { }
    [Serializable] public sealed class Less : Dynein.Authoring.Less { }
    [Serializable] public sealed class LessOrEqual : Dynein.Authoring.LessOrEqual { }
    [Serializable] public sealed class ToString : Dynein.Authoring.ToString { }
    [Serializable] public sealed class ToInt : Dynein.Authoring.ToInt { }
    [Serializable] public sealed class ToFloat : Dynein.Authoring.ToFloat { }
    [Serializable] public sealed class ToBool : Dynein.Authoring.ToBool { }
    [Serializable] public sealed class FloatToString : Dynein.Authoring.FloatToString { }
    [Serializable] public sealed class IntToString : Dynein.Authoring.IntToString { }
    [Serializable] public sealed class GraphType : Dynein.Authoring.GraphType { }
    [Serializable] public sealed class New : Dynein.Authoring.New { }
    [Serializable] public sealed class Call : Dynein.Authoring.Call { }
    [Serializable] public sealed class CallWith : Dynein.Authoring.CallWith { }
    [Serializable] public sealed class Spawn : Dynein.Authoring.Spawn { }
    [Serializable] public sealed class Race : Dynein.Authoring.Race { }
    [Serializable] public sealed class IsRunning : Dynein.Authoring.IsRunning { }
    [Serializable] public sealed class Join : Dynein.Authoring.Join { }
    [Serializable] public sealed class Cancel : Dynein.Authoring.Cancel { }
    [Serializable] public sealed class GetMember : Dynein.Authoring.GetMember { }
    [Serializable] public sealed class GetMembers : Dynein.Authoring.GetMembers { }
    [Serializable] public sealed class SetMember : Dynein.Authoring.SetMember { }
    [Serializable] public sealed class Make : Dynein.Authoring.Make { }
}
