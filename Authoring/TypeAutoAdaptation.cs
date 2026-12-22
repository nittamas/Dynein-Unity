#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Coordinates automatic type adaptation. Auto ports infer a type from connections, widening int to
    /// float and narrowing when connections are removed; they retain the last type when disconnected. Valid
    /// explicit preferences are retained, and incompatible connections are reported. Unresolved types
    /// export using each node's fallback with a warning. Call Schedule after graph changes; it defers
    /// mutations until the graph is unlocked.
    /// </para>
    /// <para>
    /// 型自動適応を管理する。Auto は接続から型を推論し、int / float
    /// の拡大・縮小や切断時の前回型の保持を行う。有効な明示指定は保持し、矛盾する接続は表示する。未確定のまま変換すると各ノードの既定型を使用して警告する。グラフ変更後に Schedule
    /// を呼び、変更ロック解除後に適応する。
    /// </para>
    /// </summary>
    public static class TypeAutoAdaptation
    {
        static readonly HashSet<Graph> pending = new();

        /// <summary>
        /// Type 欄への実効型の書き戻し(INodeOption.TrySetValue)を許可する区間。
        /// delayCall 経路の Apply だけ true にし、エクスポート時の Apply は読み取り専用にする
        /// (保存処理中にアセットを dirty にしない。OnGraphChanged 中は GTK の変更ロックで例外になる)
        /// </summary>
        internal static bool optionWriteEnabled { get; private set; }

        // Undo / Redo の通知時刻。GraphChanges では Undo とユーザー操作を区別できないため(同じ形で届く)、
        // 直前に undoRedoEvent が来たかで見分ける。undoRedoEvent → OnGraphChanged の順に届く(delayCall より後)ので、
        // 次の OnGraphChanged で消費する。関係ない Undo(シーン等)で残らないよう 1 秒で無効にする。
        // - 入力欄の編集の通知: Undo はコマンド前の状態(それまでの反応を含む)へ戻すので、反応すると戻した状態を上書きしてしまう。
        //   Redo はコマンド直後・反応前(delayCall 前)の状態へ戻すので、元の操作と同じく反応させる(除外しない)
        // - 表示: Undo / Redo で GTK が描き直すのは元のコマンドが触った要素だけ。delayCall で変えたポート(型・ラベル・定数)は
        //   古い表示のまま残るため、Undo / Redo の後はグラフの Dynein ノードを全部再描画させる
        static double undoRedoTime = double.NegativeInfinity;
        static bool undoing;
        static readonly HashSet<Graph> refreshAll = new();
        [InitializeOnLoadMethod]
        static void HookUndo() => Undo.undoRedoEvent += (in UndoRedoInfo info) =>
        {
            undoRedoTime = EditorApplication.timeSinceStartup;
            undoing = !info.isRedo;
        };

        /// <summary>
        /// OnGraphChanged から呼ぶ(Schedule より前)。ユーザーが入力欄を編集した入力ポート(ChangedPorts の Data)をノードへ伝える。
        /// Undo 由来の変更は伝えない。Undo / Redo の後は次の Schedule で全ノードを再描画させる(上記)
        /// </summary>
        internal static void NoteInputEdits(Graph graph, GraphChanges? changes)
        {
            bool fromUndoRedo = EditorApplication.timeSinceStartup - undoRedoTime < 1.0;
            undoRedoTime = double.NegativeInfinity;
            if (fromUndoRedo && graph != null) refreshAll.Add(graph);
            if ((fromUndoRedo && undoing) || changes == null) return;
            foreach (var node in changes.ChangedNodes)
            {
                if (node.Node is not FlowNodeBase flowNode) continue;
                foreach (var port in node.ChangedPorts)
                    if ((port.ChangeKinds & ChangeKind.Data) != 0 && port.Port is { Direction: PortDirection.Input } input)
                        flowNode.OnInputValueEdited(input.Name);
            }
        }

        /// <summary>Schedules type inference after graph changes have completed.</summary>
        public static void Schedule(Graph graph)
        {
            if (graph == null || !pending.Add(graph)) return;
            EditorApplication.delayCall += () =>
            {
                pending.Remove(graph);
                optionWriteEnabled = true;
                try
                {
                    var changed = Apply(graph);
                    if (refreshAll.Remove(graph))
                        foreach (var node in graph.GetNodes())
                            if (node is FlowNodeBase flowNode && !changed.Contains(flowNode)) changed.Add(flowNode);
                    if (changed.Count > 0) NotifyView(changed);
                }
                catch (Exception e)
                {
                    Debug.LogWarning(EditorL10n.Tr("Dynein: Automatic type adaptation failed ({0})", e.Message));
                }
                finally
                {
                    optionWriteEnabled = false;
                }
            };
        }

        /// <summary>
        /// Resolves connected types and redefines changed ports until stable. Returns nodes whose view needs
        /// refreshing.
        /// </summary>
        public static List<FlowNodeBase> Apply(Graph graph)
        {
            var changedNodes = new List<FlowNodeBase>();
            int limit = 1;
            foreach (var node in graph.GetNodes()) limit++;
            for (int i = 0; i < limit; i++)
            {
                bool changed = false;
                foreach (var node in graph.GetNodes())
                {
                    if (node is not FlowNodeBase flowNode) continue;
                    bool redefined = flowNode.RefreshAutoType();
                    if (redefined)
                    {
                        flowNode.DefineNode();
                        changed = true;
                    }
                    bool statusChanged = flowNode.UpdateTypeStatus();
                    if ((redefined || statusChanged) && !changedNodes.Contains(flowNode)) changedNodes.Add(flowNode);
                }
                if (!changed) break;
            }
            // 型確定で残った Constant<object> を型付き定数へ(直接入力値が保存で消えないように)
            foreach (var node in graph.GetNodes())
                if (node is FlowNodeBase flowNode && flowNode.FixRetainedObjectConstants() && !changedNodes.Contains(flowNode))
                    changedNodes.Add(flowNode);
            return changedNodes;
        }

        static bool viewNotifyWarning;

        /// <summary>
        /// delayCall での変更は GTK のコマンド外なので、開いているグラフビューに通知されない
        /// (ノードを動かすまで「未解決」等の古い表示が残る)。そこで開いているウィンドウの
        /// GraphModelState へ「変更あり(Data)」を直接記録して再描画させる。
        /// 公開 API の空 Undo スコープ(UndoBeginRecordGraph/End)でも通知はできるが、
        /// 接続のたびに中身のない Undo 段が1つ増え、記録開始で Redo 履歴も消えるため使わない。
        /// 内部 API が変わって失敗した場合は1回警告し、従来どおり次の操作時の再描画に任せる
        /// </summary>
        static void NotifyView(List<FlowNodeBase> nodes)
        {
            try
            {
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                var toolkit = typeof(Graph).Assembly;
                var elementType = toolkit.GetType("Unity.GraphToolkit.Editor.GraphElementModel", true)!;
                var models = Array.CreateInstance(elementType, nodes.Count);
                var implementation = typeof(Node).GetField("m_Implementation", any)!;
                for (int i = 0; i < nodes.Count; i++)
                    models.SetValue(implementation.GetValue(nodes[i]), i);
                if (models.GetValue(0) is not { } first) return;

                var graphModel = elementType.GetProperty("GraphModel", any)!.GetValue(first)!;
                var graphObject = graphModel.GetType().GetProperty("GraphObject", any)!.GetValue(graphModel);
                var windowType = toolkit.GetType("Unity.GraphToolkit.Editor.Implementation.GraphToolkitWindow", true)!;
                var window = windowType.GetMethod("GetOpenedWindow", any)!.Invoke(null, new[] { graphObject });
                if (window == null) return; // ウィンドウを開いていなければ描画の更新は不要
                var graphView = windowType.GetProperty("GraphView", any)!.GetValue(window)!;
                var viewModel = graphView.GetType().GetProperty("GraphViewModel", any)!.GetValue(graphView)!;
                if (viewModel.GetType().GetProperty("GraphModelState", any)!.GetValue(viewModel) is not { } state
                    || state.GetType().GetProperty("GraphModel", any)!.GetValue(state) != graphModel) return;

                using var updater = (IDisposable)state.GetType().GetProperty("UpdateScope", any)!.GetValue(state)!;
                var hintType = toolkit.GetType("Unity.GraphToolkit.Editor.ChangeHint", true)!;
                var markChanged = updater.GetType().GetMethod("MarkChanged",
                    new[] { typeof(IReadOnlyList<>).MakeGenericType(elementType), hintType })!;
                markChanged.Invoke(updater, new[] { models, hintType.GetField("Data", any)!.GetValue(null) });
            }
            catch (Exception e)
            {
                if (viewNotifyWarning) return;
                viewNotifyWarning = true;
                Debug.LogWarning(EditorL10n.Tr("Dynein: Could not immediately update the graph view after type adaptation. Move a node to refresh the view ({0}: {1})", e.GetType().Name, e.Message));
            }
        }
    }
}
