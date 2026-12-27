#nullable enable

using System;
using System.Collections.Generic;
using Dynein.Authoring;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Unity.Authoring
{
    /// <summary>
    /// <para>
    /// Coordinate space for Transform operations; defaults to World.
    /// </para>
    /// <para>
    /// Transform 操作の座標系(Space オプション)。既定は World
    /// </para>
    /// </summary>
    public enum TransformSpace
    {
        World,
        Local,
    }

    // owner に依存するノードは他の用途セットへの取り込みを防ぐため sealed にする。
    // SetActive / Destroy は派生先で runtimeType を差し替え、対象の解決方法を変更できる。

    /// <summary>
    /// <para>
    /// Outputs the executing owner's GameObject and Transform.
    /// </para>
    /// <para>
    /// 実行元(自分)の GameObject / Transform
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class Self : FlowNodeBase
    {
        public override string runtimeType => "Self";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddOutputPort<GameObject>("gameObject").Build();
            context.AddOutputPort<Transform>("transform").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Gets a component by type name in the selected scope, falling back to owner when target cannot be resolved; returns null if not
    /// found. The Type picker stores the fully qualified name; a resolved type is used for the output port.
    /// </para>
    /// <para>
    /// 指定範囲からコンポーネントを型名で取得(対象を解決できなければ自分)。見つからなければ null。 Type 行の ▼ で、プロジェクト内のコンポーネント型を検索して選べる(完全名で入る)。 型を解決できれば
    /// out をその型にする(後段の GetMember / SetMember がメンバ候補を出せる)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class GetComponent : FlowNodeBase
    {
        public override string runtimeType => "GetComponent";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("type").WithDisplayName("Type").Build();
            context.AddOption<ComponentSearchScope>("scope").WithDisplayName("Scope").WithDefaultValue(ComponentSearchScope.Self).Build();
            context.AddOption<bool>("includeInactive").WithDisplayName("Include Inactive").WithDefaultValue(false).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("target").Build();
            var name = GetOption("type", "");
            if (name.Length != 0 && UnityComponentType.Resolve(name) is { } type)
                context.AddOutputPort("out").WithDataType(type).WithDisplayName(TypeLabel("out", type)).Build();
            else
                context.AddOutputPort<Component>("out").Build();
        }

        protected override IEnumerable<(string optionLabel, string tooltip, Action<Rect> show)> ViewPickers()
        {
            yield return ("Type", EditorL10n.Tr("Search for and select a component type"), rect => ComponentTypeDropdown.Open(rect,
                fullName => SetOptionFromView("type", fullName, EditorL10n.Tr("Select component type"))));
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["type"] = GetOption("type", "");
            parameters["scope"] = GetOption("scope", ComponentSearchScope.Self).ToString();
            parameters["includeInactive"] = GetOption("includeInactive", false);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            var name = GetOption("type", "");
            if (name.Length == 0)
                Debug.LogWarning(EditorL10n.Tr("Dynein: GetComponent: Type is not specified ({0})", assetPath));
            else if (UnityComponentType.Resolve(name) == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: GetComponent: Cannot resolve component type \"{0}\" (class name or fully qualified name) ({1})", name, assetPath));
        }
    }

    /// <summary>
    /// <para>Tests whether a value exists, including Unity's destroyed-object null semantics.</para>
    /// <para>値の存在確認。Unity の破棄済みオブジェクトも無効とする。</para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class IsValid : FlowNodeBase
    {
        public override string runtimeType => "IsValid";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("value").Build();
            context.AddOutputPort<bool>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Gets the target Transform, using owner if unconnected and returning null if not found.
    /// </para>
    /// <para>
    /// 対象の Transform を取得する(target 未接続は自分)。見つからなければ null
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class GetTransform : FlowNodeBase
    {
        public override string runtimeType => "GetTransform";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<Transform>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Standard SetActive node, also available for subclassing in custom Flow Sets.
    /// </para>
    /// <para>
    /// 標準 SetActive。用途別にも直接継承できる。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class SetActive : FlowNodeBase
    {
        public override string runtimeType => "SetActive";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<bool>("active").WithDefaultValue(true).Build();
        }
    }

    /// <summary>
    /// <para>
    /// Standard Destroy node, also available for subclassing in custom Flow Sets.
    /// </para>
    /// <para>
    /// 標準 Destroy。用途別にも直接継承できる。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Destroy : FlowNodeBase
    {
        public override string runtimeType => "Destroy";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
        }
        // 未接続を許容する用途では、この検証も override して空にする。
        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
            => UnityPorts.WarnIfNotConnected(this, "target", assetPath, EditorL10n.Tr("Connect the target to destroy. Connect Self to destroy the owner"));
    }

    /// <summary>
    /// <para>
    /// Instantiates a GameObject; absent position and rotation retain the source values.
    /// </para>
    /// <para>
    /// GameObject を複製する。position / rotation 未接続は元の位置・回転のまま
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class Instantiate : FlowNodeBase
    {
        public override string runtimeType => "Instantiate";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<GameObject>("original").Build();
            context.AddInputPort<Vector3>("position").Build();
            context.AddInputPort<Quaternion>("rotation").Build();
            context.AddOutputPort<GameObject>("instance").Build();
        }

        /// <summary>Exports position and rotation only when connected, ignoring the embedded input fields.</summary>
        public override bool ShouldExportInput(IPort port)
            => (port.Name != "position" && port.Name != "rotation") || port.FirstConnectedPort != null;

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
            => UnityPorts.WarnIfNotConnected(this, "original", assetPath, EditorL10n.Tr("Connect the GameObject to instantiate"));
    }

    // ============================================================
    // Transform(Space オプションでワールド/ローカルを切り替え。既定は World)
    // ============================================================

    /// <summary>
    /// <para>Changes the parent, optionally retaining the world transform. A null parent detaches the target.</para>
    /// <para>親を変更する。ワールド座標系の姿勢を維持するかを指定できる。parent が null なら親から切り離す。</para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class SetParent : FlowNodeBase
    {
        public override string runtimeType => "SetParent";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<object>("parent").Build();
            context.AddInputPort<bool>("worldPositionStays").WithDefaultValue(true).Build();
        }
    }

    [Serializable]
    public abstract class TransformNodeBase : FlowNodeBase
    {
        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<TransformSpace>("space").WithDisplayName("Space").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["local"] = GetOption("space", TransformSpace.World) == TransformSpace.Local;
        }
    }

    /// <summary>
    /// <para>
    /// Reads position; uses owner for an unconnected target.
    /// </para>
    /// <para>
    /// 位置を読む(target 未接続は自分)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class GetPosition : TransformNodeBase
    {
        public override string runtimeType => "GetPosition";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<Vector3>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Sets position; uses owner for an unconnected target.
    /// </para>
    /// <para>
    /// 位置を設定する(target 未接続は自分)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class SetPosition : TransformNodeBase
    {
        public override string runtimeType => "SetPosition";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<Vector3>("position").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Reads quaternion and Euler rotation; uses owner for an unconnected target.
    /// </para>
    /// <para>
    /// 回転を読む(target 未接続は自分)。Quaternion とオイラー角の両方を出力する
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class GetRotation : TransformNodeBase
    {
        public override string runtimeType => "GetRotation";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<Quaternion>("rotation").Build();
            context.AddOutputPort<Vector3>("euler").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Sets rotation; uses owner for an unconnected target. Quaternion input takes priority, otherwise uses
    /// Euler input or its embedded value.
    /// </para>
    /// <para>
    /// 回転を設定する(target 未接続は自分)。rotation 接続を優先、なければ euler(入力欄の値も可)を使う
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class SetRotation : TransformNodeBase
    {
        public override string runtimeType => "SetRotation";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<Quaternion>("rotation").Build();
            context.AddInputPort<Vector3>("euler").Build();
        }

        /// <summary>Exports rotation only if connected, so an embedded quaternion does not override Euler angles.</summary>
        public override bool ShouldExportInput(IPort port)
            => port.Name != "rotation" || port.FirstConnectedPort != null;
    }

    /// <summary>
    /// <para>
    /// Translates by delta; uses owner for an unconnected target. Local space follows the object's
    /// orientation.
    /// </para>
    /// <para>
    /// 平行移動する(delta を加算。target 未接続は自分)。Space=Local で自分の向き基準
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class Translate : TransformNodeBase
    {
        public override string runtimeType => "Translate";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<Vector3>("delta").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Adds Euler rotation; uses owner for an unconnected target. Local space uses the object's axes.
    /// </para>
    /// <para>
    /// 回転を加える(オイラー角。target 未接続は自分)。Space=Local で自分の軸基準
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class Rotate : TransformNodeBase
    {
        public override string runtimeType => "Rotate";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<Vector3>("euler").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Faces the connected at object, otherwise the point position (including an embedded value). Uses
    /// owner for an unconnected target.
    /// </para>
    /// <para>
    /// 指定方向へ向ける(target 未接続は自分)。at(オブジェクト)接続を優先、なければ point(座標。入力欄の値も可)を見る
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public sealed class LookAt : FlowNodeBase
    {
        public override string runtimeType => "LookAt";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddInputPort<object>("at").Build();
            context.AddInputPort<Vector3>("point").Build();
        }
    }
}
