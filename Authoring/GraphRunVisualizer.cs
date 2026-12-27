#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;
using GraphVisualization = Unity.GraphToolkit.Editor.GraphVisualization;

namespace Dynein.Authoring
{
    /// <summary>
    /// 実行中ノードの可視化。
    /// GraphWindowFollow が選んだ owner の実行(root + 子孫)を受け取り、
    /// グラフごとに GraphVisualization の Context を1つ作って現在ノードを強調する。
    ///
    /// - ノード番号 → 編集ノードの対応は保存せず、エクスポータの BuildNodeIndices で再計算する。
    ///   総数が `.flow` の nodeCount と違う = 編集後に未変換なので、そのアセットは表示しない
    /// - 直前 → 現在の実行ワイヤーは、直前ノードの実行出力ポート(Untyped)から接続先を引いて求める
    ///   (ポート ID はランタイムに保存されないため)
    /// - GTK 呼び出しはすべて try/catch。可視化の失敗が Play を壊さないようにする
    /// </summary>
    static class GraphRunVisualizer
    {
        /// <summary>この実行を追跡対象に加える(root / 子孫の判定は呼び出し側)</summary>
        public static void Track(GraphExecution execution)
        {
            if (states.ContainsKey(execution)) return;
            states.Add(execution, new State());

            // 実行途中で owner を選択した場合も、次の遷移を待たず現在ノードを表示する。
            if (execution.currentNodeIndex >= 0) OnNodeEntered(execution);
        }

        public static bool IsTracked(GraphExecution execution) => states.ContainsKey(execution);

        /// <summary>ノード遷移。直前ノードを消し、現在ノードと通過ワイヤーを再生する</summary>
        public static void OnNodeEntered(GraphExecution execution)
        {
            if (!states.TryGetValue(execution, out var state)) return;
            var view = GetView(execution.definition);
            if (view == null) return;

            int previous = state.lastIndex;
            int current = execution.currentNodeIndex;
            state.lastIndex = current;
            if (current < 0) return;

            ClearNode(view, previous);
            HighlightNode(view, current);
            if (previous >= 0) PlayWire(view, previous, current);
        }

        /// <summary>実行終了。強調を消し、そのグラフを使う実行が無くなったら Context を捨てる</summary>
        public static void OnEnded(GraphExecution execution)
        {
            if (!states.TryGetValue(execution, out var state)) return;
            var view = GetView(execution.definition);
            if (view != null) ClearNode(view, state.lastIndex);
            states.Remove(execution);
            ReleaseUnusedViews();
        }

        /// <summary>全解除(選択変更・Play 終了)</summary>
        public static void Clear()
        {
            states.Clear();
            foreach (var view in views.Values) Dispose(view);
            views.Clear();
        }

        class State
        {
            public int lastIndex = -1;
        }

        class View
        {
            public Graph? graph;
            public GraphVisualization.Context? context;
            public Dictionary<int, INode> nodeByIndex = new();
            /// <summary>このアセットは表示できない(未変換・GTK 例外など)。警告は1回だけ</summary>
            public bool broken;
        }

        static View? GetView(GraphDefinition? definition)
        {
            var asset = definition?.sourceAsset;
            if (asset == null) return null;
            var authoringPath = GraphWindowFollow.FindAuthoringPath(asset);
            if (authoringPath == null) return null;

            if (views.TryGetValue(authoringPath, out var view)) return view.broken ? null : view;

            view = new View();
            views.Add(authoringPath, view);
            try
            {
                view.graph = FlowGraphExporter.LoadRegistered(authoringPath);
                if (view.graph == null) throw new InvalidOperationException(EditorL10n.Tr("Cannot load the authoring graph"));

                var indices = FlowGraphExporter.BuildNodeIndices(view.graph, out var totalNodeCount);
                if (totalNodeCount != definition!.nodeCount)
                {
                    view.broken = true;
                    Debug.LogWarning(EditorL10n.Tr("Dynein: The number of nodes in \"{0}\" ({1}) differs from the converted data ({2}). Reconvert the graph", authoringPath, totalNodeCount, definition.nodeCount));
                    return null;
                }
                // 展開されたノード(GetMembers)は全番号を同じ編集ノードへ向ける
                foreach (var pair in indices)
                {
                    view.nodeByIndex[pair.Value] = pair.Key;
                }

                view.context = GraphVisualization.Registry.CreateVisualizationContext(view.graph.ID);
                view.context.NodeCustomizationEnabled = true;
                view.context.WireCustomizationEnabled = true;
            }
            catch (Exception e)
            {
                view.broken = true;
                Warn(EditorL10n.Tr("Failed to initialize running-node visualization for \"{0}\"", authoringPath), e);
                return null;
            }
            return view;
        }

        static void HighlightNode(View view, int index)
        {
            if (!view.nodeByIndex.TryGetValue(index, out var node) || view.context == null) return;
            try
            {
                var reference = view.context.GetNodeReference(node.ID);
                reference.FillAmount = 1f;
                view.context.Motion.Play(reference);
            }
            catch (Exception e)
            {
                Warn(EditorL10n.Tr("Failed to highlight a running node"), e);
            }
        }

        static void ClearNode(View view, int index)
        {
            if (index < 0 || !view.nodeByIndex.TryGetValue(index, out var node) || view.context == null) return;
            try
            {
                var reference = view.context.GetNodeReference(node.ID);
                view.context.Motion.Stop(reference);
                reference.ClearCustomization();
            }
            catch (Exception e)
            {
                Warn(EditorL10n.Tr("Failed to clear a running-node highlight"), e);
            }
        }

        /// <summary>直前ノードの実行出力(Untyped)のうち、現在ノードへ繋がっているものを1本再生する</summary>
        static void PlayWire(View view, int previousIndex, int currentIndex)
        {
            if (view.graph == null || view.context == null) return;
            if (!view.nodeByIndex.TryGetValue(previousIndex, out var previous)) return;
            if (!view.nodeByIndex.TryGetValue(currentIndex, out var current)) return;
            if (ReferenceEquals(previous, current)) return;
            try
            {
                foreach (var port in previous.GetOutputPorts())
                {
                    if (port.DataType != typeof(Untyped)) continue;
                    var target = port.FirstConnectedPort;
                    if (target == null || !ReferenceEquals(target.GetNode(), current)) continue;

                    var wire = view.graph.GetWire(port, target);
                    if (wire == null) continue;
                    view.context.Motion.Play(view.context.GetWireReference(wire.OutputPort.ID, wire.InputPort.ID));
                    return;
                }
            }
            catch (Exception e)
            {
                Warn(EditorL10n.Tr("Failed to animate an execution wire"), e);
            }
        }

        /// <summary>どの実行からも使われなくなった Context を捨てる</summary>
        static void ReleaseUnusedViews()
        {
            var used = new HashSet<string>();
            foreach (var execution in states.Keys)
            {
                var asset = execution.definition?.sourceAsset;
                var path = asset == null ? null : GraphWindowFollow.FindAuthoringPath(asset);
                if (path != null) used.Add(path);
            }
            List<string>? remove = null;
            foreach (var pair in views)
            {
                if (used.Contains(pair.Key)) continue;
                (remove ??= new List<string>()).Add(pair.Key);
            }
            if (remove == null) return;
            foreach (var path in remove)
            {
                Dispose(views[path]);
                views.Remove(path);
            }
        }

        static void Dispose(View view)
        {
            try
            {
                view.context?.ClearAllVisualization();
                view.context?.Dispose();
            }
            catch (Exception e)
            {
                Warn(EditorL10n.Tr("Failed to clean up running-node visualization"), e);
            }
            view.context = null;
        }

        static void Warn(string message, Exception e)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning(EditorL10n.Tr("Dynein: {0} (this warning will not be repeated): {1}", message, e.GetBaseException().Message));
        }

        static readonly Dictionary<GraphExecution, State> states = new();
        static readonly Dictionary<string, View> views = new();
        static bool warned;
    }
}
