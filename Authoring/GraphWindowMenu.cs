#nullable enable

using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dynein.Authoring
{
    /// <summary>
    /// グラフウィンドウの右クリックメニューと、Blackboard の既定表示。
    /// 公開 API だけで作る: [GraphMenu]・IGraphWindow・GraphDatabase.GetGraphAssetPath・EditorWindow.TryGetOverlay。
    /// - 右クリックメニュー: Blackboard の表示切替(チェック付き)と、ランタイムデータ(.flow)への変換
    /// - 既定表示: Dynein のグラフウィンドウが初めてフォーカスされたとき、オーバーレイを有効にして Blackboard を表示する
    ///   (ウィンドウごとにセッション中 1 回だけ。ユーザーが閉じた Blackboard をフォーカスのたびに開き直さない)
    /// 属性の対象は typeof(Graph)(用途セットのグラフ型は FlowGraph を継承しないため)。登録外のグラフ型では何もしない
    /// </summary>
    static class GraphWindowMenu
    {
        const string blackboardOverlayId = "gtf-blackboard"; // GTK の Blackboard オーバーレイの id
        const string shownKeyPrefix = "Dynein.GraphWindowMenu.Shown.";

        [GraphMenu(typeof(Graph))]
        static void OnGraphMenu(GraphMenuContext context)
        {
            var graph = context.Graph;
            if (!FlowGraphExporter.IsRegisteredGraphType(graph?.GetType())) return;

            context.AppendSeparator();
            if (context.ClickedObject is IVariableNode { Mode: VariableNodeMode.Set } setNode)
            {
                context.AppendAction(EditorL10n.Tr("Timing/On Enter"),
                    _ => VariableInitializers.SetTiming(graph!, setNode, onExit: false),
                    _ => !VariableInitializers.IsOnExit(setNode) ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
                context.AppendAction(EditorL10n.Tr("Timing/On Exit"),
                    _ => VariableInitializers.SetTiming(graph!, setNode, onExit: true),
                    _ => VariableInitializers.IsOnExit(setNode) ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
                context.AppendSeparator();
            }
            var window = FindWindow(graph!);
            if (window != null)
                context.AppendAction(EditorL10n.Tr("Blackboard"),
                    _ => SetBlackboardVisible(window, !IsBlackboardVisible(window)),
                    _ => IsBlackboardVisible(window) ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);

            // 開いているグラフ(未保存の編集を含む、画面に見えている内容)を変換する。保存時の自動変換と同じ処理
            var path = GraphDatabase.GetGraphAssetPath(graph!);
            if (!string.IsNullOrEmpty(path))
                context.AppendAction(EditorL10n.Tr("Convert To Runtime Data (.flow)"), () => FlowGraphExporter.Export(path));
        }

        static EditorWindow? FindWindow(Graph graph)
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
                if (window is IGraphWindow graphWindow && ReferenceEquals(graphWindow.Graph, graph)) return window;
            return null;
        }

        // 「オーバーレイを有効にする」が切れていると Blackboard の displayed が true でも見えないため、両方を見る
        static bool IsBlackboardVisible(EditorWindow window)
            => window.overlayCanvas.overlaysEnabled && window.TryGetOverlay(blackboardOverlayId, out var overlay) && overlay.displayed;

        static void SetBlackboardVisible(EditorWindow window, bool visible)
        {
            if (!window.TryGetOverlay(blackboardOverlayId, out var overlay)) return;
            if (visible) window.overlayCanvas.overlaysEnabled = true;
            overlay.displayed = visible;
        }

        [InitializeOnLoadMethod]
        static void HookFocus() => EditorWindow.windowFocusChanged += () =>
        {
            if (EditorWindow.focusedWindow is not IGraphWindow) return;
            var window = EditorWindow.focusedWindow;
            // 開いた直後はグラフの読み込み・オーバーレイの初期化前のことがあるため 1 フレーム待つ
            EditorApplication.delayCall += () => ShowBlackboardOnce(window);
        };

        static void ShowBlackboardOnce(EditorWindow window)
        {
            if (window == null || !FlowGraphExporter.IsRegisteredGraphType((window as IGraphWindow)?.Graph?.GetType())) return;
            var key = shownKeyPrefix + window.GetEntityId();
            if (SessionState.GetBool(key, false)) return;
            SessionState.SetBool(key, true);
            SetBlackboardVisible(window, true);
        }
    }
}
