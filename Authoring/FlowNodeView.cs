#nullable enable

using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Dynein.Authoring
{
    /// <summary>
    /// Dynein ノードのノード上 UI(Unity 6.7 の公開 API NodeView)。
    /// - Count オプションを持つノード: Count 行の右端に − / + ボタン(既存のドロップダウンも残す)
    /// - ViewPickers を返すノード(GetMember / SetMember の Member、GetComponent の Type 等): その行の右端に候補を選ぶ ▼ ボタン(手入力も残す)
    /// - ViewPortNotes を返すノード(Switch の value 行の "Default"): その入力ポート行の右端に固定文字
    /// - Auto の未確定ポート: アイコンを「何でも受ける」ポートより暗い灰色に
    /// - ViewInputFieldDisabledReason を返す入力(Make の base 接続中の未接続メンバ): 入力欄を操作無効に
    /// GTK はノード型の基底クラスをたどって View を探すため、用途セットのサブクラスにも自動で付く。
    /// ボタンの処理はノード側(StepCount / SetOptionFromView)にあり、ここは配置だけを行う。
    /// オプション行は GTK の非公開クラスなので、公開の UI Toolkit だけで「ラベル文字列が一致する行」を探して差し込む。
    /// 行はオプション構成が変わると作り直されるため、差し込みは何度呼んでもよい作りにして再実行する
    /// </summary>
    class FlowNodeView : NodeView<FlowNodeBase>
    {
        const string optionsContainerName = "node-options";   // GTK NodeView.nodeOptionsContainerPartName
        const string buttonClass = "dynein-option-button";
        const string portContainerName = "port-container";     // GTK NodeView.portContainerPartName
        const string portClass = "ge-port";                    // GTK Port.ussClassName
        const string noteClass = "dynein-port-note";
        const string portIconClass = "ge-port__icon";          // GTK のポートの型アイコン
        const string constantEditorName = "constant-editor";   // GTK Port.constantEditorPartName(入力欄の入れ物)

        IVisualElementScheduledItem? inputFieldPoll;
        IVisualElementScheduledItem? statusPoll;

        public override void OnViewBuilt()
        {
            Attach();
            // 入力欄の無効化は接続の変化に追従する必要があるが、NodeView にはモデル更新の通知がない
            // (グラフ変更の通知はウィンドウの更新待ちで遅れ、取りこぼす)。使うノードだけ定期的に確かめる。
            // スケジューラはパネルに表示されている間だけ動き、変化がなければ何もしない
            if (Node.usesInputFieldDisabling && inputFieldPoll == null)
                inputFieldPoll = View.Root.schedule.Execute(UpdateInputFields).Every(200);
            // オプション行が作り直されたとき(行の再生成でコンテナの大きさが変わる)に差し直す
            View.Root.Q(optionsContainerName)?.RegisterCallback<GeometryChangedEvent>(_ => Attach());
            // ポートの再定義(型・Count の変更)で作り直された行にも、固定文字を差し直す
            View.Root.Q(portContainerName)?.RegisterCallback<GeometryChangedEvent>(_ => Attach());
        }

        public override void OnViewAttached() => Attach();

        void Attach()
        {
            UpdateInputFields();
            if (Node.HasTypeStatus)
            {
                UpdateStatus();
                // GTK がモデルの Subtitle を再描画した場合も表示だけを翻訳し直す。
                statusPoll ??= View.Root.schedule.Execute(UpdateStatus).Every(200);
            }
            if (Node.HasCountOption)
                AttachToOption("Count", () => new[]
                {
                    MakeButton("−", EditorL10n.Tr("Decrease Count by one"), () => Node.StepCount(-1)),
                    MakeButton("+", EditorL10n.Tr("Increase Count by one"), () => Node.StepCount(1)),
                });
            // 候補から選ぶ ▼ ボタン(Member・GetComponent の Type 等。何を出すかはノード側 ViewPickers が決める)
            foreach (var (optionLabel, tooltip, show) in Node.ViewPickers())
                AttachToOption(optionLabel, () =>
                {
                    Button? button = null;
                    button = MakeButton("▼", tooltip, () => show(button!.worldBound));
                    return new[] { button };
                });
            foreach (var (portName, text) in Node.ViewPortNotes())
                AttachPortNote(portName, text);
            TintUnresolvedPorts();
        }

        /// <summary>
        /// Auto の未確定ポートのアイコンを、「何でも受ける」object ポートより暗い灰色にする。
        /// どちらも型は object なので型別スタイル(FlowDataTypeStyles)では分けられず、ポート生成時の型解決状態で見分ける。
        /// object の確定状態にも追従するため、通常色へ戻す処理も行う
        /// </summary>
        void TintUnresolvedPorts()
        {
            foreach (var port in Node.GetInputPorts().Concat(Node.GetOutputPorts()))
            {
                if (port.DataType != typeof(object) || !FlowNodeBase.HasTrackedPortType(port)) continue;
                var label = View.Root.Query<Label>().Where(l => l.text == port.DisplayName).First();
                var row = label?.parent;
                while (row != null && !row.ClassListContains(portClass)) row = row.parent;
                if (row?.Q<Image>(className: portIconClass) is { } icon) icon.tintColor = FlowNodeBase.IsUnresolvedPort(port) ? FlowDataTypeStyles.unresolvedColor : FlowDataTypeStyles.anyColor;
            }
        }

        void UpdateStatus()
        {
            if (string.IsNullOrEmpty(Node.Subtitle) || View.Root.Q<Label>("subtitle") is not { } label) return;
            var localized = EditorL10n.Status(Node.Subtitle);
            if (label.text != localized) label.text = localized;
        }

        /// <summary>
        /// 入力欄の操作無効。GTK は接続されたポートの入力欄を自動で隠すが、無効化の公開 API はないため、
        /// ポート行の入力欄の入れ物(GTK の PortConstantEditorPart のルート)を SetEnabled で無効にする。
        /// GTK が毎回 SetEnabled し直すのは中の入力欄だけで、入れ物には触れないため状態が保たれる
        /// </summary>
        void UpdateInputFields()
        {
            foreach (var port in Node.GetInputPorts())
            {
                if (FindPortRow(port.Name)?.Q(constantEditorName) is not { } editor) continue;
                var reason = Node.ViewInputFieldDisabledReason(port);
                if (reason.Length == 0 && editor.enabledSelf && string.IsNullOrEmpty(editor.tooltip)) continue;
                editor.SetEnabled(reason.Length == 0);
                editor.tooltip = reason;
            }
        }

        /// <summary>
        /// 入力ポートの行(ge-port。接続部 + ラベル + 入力欄)。見つからなければ null。
        /// ポート行も GTK の非公開クラスなので、オプション行と同じくラベル文字列(ポートの表示名)で探す
        /// </summary>
        VisualElement? FindPortRow(string portName)
        {
            var displayName = Node.GetInputPorts().FirstOrDefault(p => p.Name == portName)?.DisplayName;
            var portLabel = View.Root.Q(portContainerName)?.Query<Label>().Where(l => l.text == displayName).First();
            if (displayName == null || portLabel == null) return null;
            var row = portLabel.parent;
            while (row != null && !row.ClassListContains(portClass)) row = row.parent;
            return row;
        }

        /// <summary>入力ポートの行の右端に固定文字を置く(Switch の value 行の "Default")</summary>
        void AttachPortNote(string portName, string text)
        {
            var displayName = Node.GetInputPorts().FirstOrDefault(p => p.Name == portName)?.DisplayName;
            var portLabel = View.Root.Q(portContainerName)?.Query<Label>().Where(l => l.text == displayName).First();
            if (displayName == null || portLabel == null) return;
            // ポート要素(接続部 + 入力欄の横並び)の右端へ置く。他の行の入力欄の右端 = 出力ピンの隣に揃う
            var row = portLabel.parent;
            while (row.parent != null && !row.ClassListContains(portClass)) row = row.parent;
            if (!row.ClassListContains(portClass)) row = portLabel.parent;
            if (row.Q(className: noteClass) is Label existing)
            {
                existing.text = text;
                return;
            }
            var note = new Label(text);
            note.AddToClassList(noteClass);
            note.style.flexGrow = 1;
            note.style.unityTextAlign = TextAnchor.MiddleRight;
            note.style.marginLeft = 8;
            row.Add(note);
        }

        /// <summary>ラベルが label のオプション行の右端にボタンを置く。行が見つからなければノード下端に置く</summary>
        void AttachToOption(string label, System.Func<Button[]> makeButtons)
        {
            var root = View.Root;
            var options = root.Q(optionsContainerName);
            var row = options?.Children().FirstOrDefault(field => field.Query<Label>().Where(l => l.text == label).First() != null);
            var host = row ?? FallbackRow(root, label);
            if (host.Q(className: buttonClass) != null) return;   // 差し込み済み

            if (row != null && row.hierarchy.childCount > 0)
            {
                // 行を横並びにし、既存の入力欄(行の最後の子)を残り幅に縮めてボタンの幅を空ける
                row.style.flexDirection = FlexDirection.Row;
                var input = row.hierarchy[row.hierarchy.childCount - 1];
                input.style.flexGrow = 1;
                input.style.flexShrink = 1;
                input.style.minWidth = 0;
            }
            foreach (var button in makeButtons()) host.hierarchy.Add(button);
        }

        static VisualElement FallbackRow(VisualElement root, string label)
        {
            string name = "dynein-fallback-" + label;
            var row = root.Q(name);
            if (row != null) return row;
            row = new VisualElement { name = name };
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.FlexEnd;
            root.Add(row);
            return row;
        }

        static Button MakeButton(string text, string tooltip, System.Action onClick)
        {
            var button = new Button(onClick) { text = text, tooltip = tooltip };
            button.AddToClassList(buttonClass);
            button.style.flexShrink = 0;
            button.style.width = 18;
            button.style.paddingLeft = button.style.paddingRight = 0;
            button.style.marginLeft = 1;
            button.style.marginRight = 0;
            return button;
        }

        /// <summary>GetMember / SetMember の ▼: object に接続した型のメンバ一覧をメニューで出す</summary>
        internal static void ShowMemberMenu(FlowNodeBase node, bool forWrite)
        {
            var candidates = ObjectNodeValidation.MemberCandidates(node, forWrite);
            string? current = null;
            node.GetNodeOptionByName("member")?.TryGetValue(out current);
            var menu = new GenericMenu();
            foreach (var member in candidates)
            {
                string name = member.name;
                menu.AddItem(new GUIContent(FlowNodeBase.TypeLabel(name, member.type)), name == current,
                    () => node.SetOptionFromView("member", name, EditorL10n.Tr("Select Member")));
            }
            if (candidates.Count == 0)
                menu.AddDisabledItem(new GUIContent(EditorL10n.Tr("No candidates. Connect a concrete type or subgraph to object")));
            menu.ShowAsContext();
        }
    }
}
