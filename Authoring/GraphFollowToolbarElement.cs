#nullable enable

using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine.UIElements;

namespace Dynein.Authoring
{
    /// <summary>
    /// グラフウィンドウのツールバーに出す選択追従トグル。
    /// 属性の対象は `typeof(Graph)` なので全グラフ型のウィンドウに作られる。
    /// Dynein に登録されていないグラフ型(他ツールのグラフ)では自分を隠す。
    /// </summary>
    [GraphToolbarElement("dynein-follow-selection", typeof(Graph), 1000)]
    class GraphFollowToolbarElement : Toggle, IAccessContainerWindow
    {
        public EditorWindow? containerWindow
        {
            get => window;
            set
            {
                window = value;
                // 登録グラフ型のウィンドウ以外では表示しない(用途セットのグラフ型は FlowGraph を継承していないため typeof(Graph) で登録している)
                var graph = (value as IGraphWindow)?.Graph;
                style.display = FlowGraphExporter.IsRegisteredGraphType(graph?.GetType()) ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        public GraphFollowToolbarElement()
        {
            label = EditorL10n.Tr("Follow");
            tooltip = EditorL10n.Tr("In Play mode, follow the graph executed by the selected GameObject and highlight running nodes");
            style.display = DisplayStyle.None; // containerWindow が設定されるまでは隠しておく
            SetValueWithoutNotify(GraphWindowFollow.enabled);
            this.RegisterValueChangedCallback(e => GraphWindowFollow.enabled = e.newValue);
        }

        EditorWindow? window;
    }
}
