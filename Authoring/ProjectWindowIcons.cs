#nullable enable

using System.IO;
using UnityEditor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// 編集グラフ(.flowgraph / .aiflowgraph 等)の Project ビューのアイコン。
    /// 編集グラフは Unity 上では中身のわからない汎用ファイル(DefaultAsset)として取り込まれ、白紙のアイコンになる。
    /// GTK にアイコン指定の API はなく、取り込み方(インポーター)を変えると GTK のサブグラフ参照が壊れるため、
    /// 公開 API の EditorApplication.projectWindowItemOnGUI で、白紙アイコンの上に背景色を塗ってから描き直す。
    /// 効くのは Project ビューだけ(インスペクタの見出しやオブジェクト選択画面は白紙のまま)。
    /// 位置は Unity の Project ビューの実装に合わせる:
    /// - 一覧(1カラムのツリー / 2カラムの一覧): 渡される範囲の左端の 16px 四方
    /// - グリッド: 渡される範囲の上側の正方形(下は名前の欄)に縮小して置く
    /// </summary>
    static class ProjectWindowIcons
    {
        const string iconPath = "Packages/com.tankenworks.dynein/Editor/Icons/FlowEdit.png";
        const float listIconSize = 16f;
        const float listRowMaxHeight = 20f;   // これより高い範囲はグリッド表示

        // Project ビューの背景色(Unity の既定テーマの値)。白紙アイコンを隠すために塗る
        static readonly Color darkBackground = new(0.2f, 0.2f, 0.2f);
        static readonly Color darkSelected = new(0.173f, 0.365f, 0.529f);
        static readonly Color darkSelectedUnfocused = new(0.302f, 0.302f, 0.302f);
        static readonly Color lightBackground = new(0.745f, 0.745f, 0.745f);
        static readonly Color lightSelected = new(0.227f, 0.447f, 0.690f);
        static readonly Color lightSelectedUnfocused = new(0.682f, 0.682f, 0.682f);

        static Texture2D? icon;

        [InitializeOnLoadMethod]
        static void Hook() => EditorApplication.projectWindowItemOnGUI += OnItemGUI;

        static void OnItemGUI(string guid, Rect rect)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(guid)) return;
            if (!IsEditGraph(AssetDatabase.GUIDToAssetPath(guid))) return;
            if (icon == null) icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
            if (icon == null) return;

            bool grid = rect.height > listRowMaxHeight;
            var iconRect = grid
                ? new Rect(rect.x, rect.y, rect.width, rect.width)
                : new Rect(rect.x, rect.y + (rect.height - listIconSize) * 0.5f, listIconSize, listIconSize);
            // グリッドの選択はアイコンを塗らず名前の欄だけ色が付くため、背景は常に通常色
            bool selected = !grid && System.Array.IndexOf(Selection.assetGUIDs, guid) >= 0;
            EditorGUI.DrawRect(iconRect, BackgroundColor(selected));
            GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
        }

        static bool IsEditGraph(string path)
        {
            string extension = Path.GetExtension(path);
            if (string.IsNullOrEmpty(extension)) return false;
            foreach (var registered in FlowGraphExporter.RegisteredExtensions)
            {
                if (string.Equals(registered, extension, System.StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static Color BackgroundColor(bool selected)
        {
            // Project ビュー(ProjectBrowser は非公開クラス)にフォーカスがあるときだけ選択色が青くなる
            bool focused = EditorWindow.focusedWindow?.GetType().Name == "ProjectBrowser";
            if (EditorGUIUtility.isProSkin)
                return !selected ? darkBackground : focused ? darkSelected : darkSelectedUnfocused;
            return !selected ? lightBackground : focused ? lightSelected : lightSelectedUnfocused;
        }
    }
}
