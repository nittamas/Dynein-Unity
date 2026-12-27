#nullable enable

using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Checks errors that block export: unresolved Blackboard variable types, connected obsolete GetMembers
    /// ports, duplicate entry/exit assignments, and assignment expressions containing flow nodes. The same
    /// checks drive graph error badges and prevent overwriting .flow data.
    /// </para>
    /// <para>
    /// エクスポートを止めるエラーを検査する。対象は型未解決の Blackboard 変数、GetMembers
    /// の接続済み旧ポート、開始・終了時代入の重複とフローノードを含む代入式。同じ検査でグラフのエラーバッジを表示し、.flow の上書きを防ぐ。
    /// </para>
    /// </summary>
    public static class FlowGraphDiagnostics
    {
        internal sealed class Error
        {
            public readonly string message;
            public readonly object? context; // null はグラフ上に表示先がない(Console のみ)
            public readonly GraphLogAction? action;

            public Error(string message, object? context, GraphLogAction? action = null)
            {
                this.message = message;
                this.context = context;
                this.action = action;
            }
        }

        /// <summary>Call from a graph's OnGraphChanged to schedule type adaptation and display graph diagnostics.</summary>
        public static void OnGraphChanged(Graph graph, GraphLogger logger)
        {
            TypeAutoAdaptation.NoteInputEdits(graph, logger.GraphChanges);
            TypeAutoAdaptation.Schedule(graph);
            // GTK は Blackboard の変数(IVariable)や null を context にしたログを表示しないため、ノード・ポートに付けたものだけ出す
            foreach (var error in Collect(graph, VariableInitializers.Collect(graph)))
                if (error.context != null) logger.LogError(error.message, error.context, error.action);
        }

        static List<Error> Collect(Graph graph, Dictionary<string, List<IVariableNode>> initializers)
        {
            var errors = new List<Error>();
            foreach (var variable in graph.GetVariables())
            {
                if (variable.DataType != null && variable.DataType.FullName != "Unity.GraphToolkit.Unknown") continue;
                string message = EditorL10n.Tr("Cannot resolve the type of variable \"{0}\" (moved, renamed, or deleted). Add [MovedFrom] to the type or recreate the variable", variable.Name);
                bool referenced = false;
                foreach (var node in graph.GetNodes())
                {
                    if (!References(node, variable.Name)) continue;
                    errors.Add(new Error(message, node));
                    referenced = true;
                }
                if (!referenced) errors.Add(new Error(message, null));
            }
            foreach (var node in graph.GetNodes())
                if (node is GetMembers members) members.CollectErrors(errors);
            foreach (var pair in initializers)
            {
                int exitCount = 0;
                foreach (var node in pair.Value)
                    if (VariableInitializers.IsOnExit(node)) exitCount++;
                foreach (var node in pair.Value)
                {
                    bool onExit = VariableInitializers.IsOnExit(node);
                    int count = onExit ? exitCount : pair.Value.Count - exitCount;
                    var timing = onExit ? "On Exit" : "On Enter";
                    if (count > 1)
                        errors.Add(new Error(EditorL10n.Tr("Variable \"{0}\" has {2} Set-mode nodes for {1}; only one is allowed", pair.Key, timing, count), node));
                    foreach (var flowNode in VariableInitializers.FindFlowNodes(node))
                        errors.Add(new Error(EditorL10n.Tr("The {1} assignment expression for variable \"{0}\" contains the flow node {2}. Use data nodes only", pair.Key, timing, flowNode.GetType().Name), node));
                }
            }
            return errors;
        }

        static bool References(INode node, string variableName)
        {
            if (node is IVariableNode variableNode) return variableNode.Variable?.Name == variableName;
            return node is Set set && set.GetNodeOptionByName("variable") is { } option
                   && option.TryGetValue<string>(out var name) && name == variableName;
        }

        /// <summary>エクスポート用: エラーを Console へ出す(アセットへのリンク付き)。エラーがあれば true</summary>
        internal static bool ReportForExport(Graph graph, string assetPath, Object? asset,
            Dictionary<string, List<IVariableNode>> initializers)
        {
            var errors = Collect(graph, initializers);
            if (errors.Count == 0) return false;
            var logged = new HashSet<string>(); // 同じ変数を参照する複数ノードの重複を1件にまとめる
            foreach (var error in errors)
                if (logged.Add(error.message))
                    Debug.LogError(EditorL10n.Tr("Dynein: {0}. Conversion aborted (.flow was not updated) ({1})", error.message, assetPath), asset);
            return true;
        }
    }

    /// <summary>
    /// Set モードの変数ノード = 実行開始・終了時の代入式。
    /// GTK のシリアライズされる Subtitle を設定表示と保存に共用する。
    /// 出力 Out は通常の変数読み出し。
    /// </summary>
    internal static class VariableInitializers
    {
        const string enterLabel = "On Enter";
        const string exitLabel = "On Exit";

        public static bool IsOnExit(IVariableNode node) => node.Subtitle == exitLabel;

        public static void SetTiming(Graph graph, IVariableNode node, bool onExit)
        {
            if (node.Mode != VariableNodeMode.Set) return;
            graph.UndoBeginRecordGraph(EditorL10n.Tr("Dynein: Set variable timing"));
            try { node.Subtitle = onExit ? exitLabel : enterLabel; }
            finally { graph.UndoEndRecordGraph(); }
        }

        /// <summary>変数名 → その変数の Set モードノード(開始・終了それぞれ1個まで)</summary>
        public static Dictionary<string, List<IVariableNode>> Collect(Graph graph)
        {
            var result = new Dictionary<string, List<IVariableNode>>();
            foreach (var node in graph.GetNodes())
            {
                if (node is not IVariableNode { Mode: VariableNodeMode.Set, Variable: { } variable } setNode) continue;
                if (!result.TryGetValue(variable.Name, out var list)) result[variable.Name] = list = new List<IVariableNode>();
                list.Add(setNode);
            }
            return result;
        }

        public static IPort? ValuePort(IVariableNode node) => node.GetInputPortByName("Value");

        /// <summary>代入式に含まれるフローノードを列挙する。変数への参照はそこで探索を止める。</summary>
        public static List<INode> FindFlowNodes(IVariableNode setNode)
        {
            var flowNodes = new List<INode>();
            var visited = new HashSet<INode>();

            void Visit(IPort? port)
            {
                if (port?.FirstConnectedPort?.GetNode() is not FlowNodeBase node || !visited.Add(node)) return;
                if (HasExecPort(node)) flowNodes.Add(node);
                else foreach (var input in node.GetInputPorts()) Visit(input);
            }

            Visit(ValuePort(setNode));
            return flowNodes;
        }

        static bool HasExecPort(INode node)
        {
            foreach (var port in node.GetInputPorts())
                if (port.DataType == typeof(Untyped)) return true;
            foreach (var port in node.GetOutputPorts())
                if (port.DataType == typeof(Untyped)) return true;
            return false;
        }
    }
}
