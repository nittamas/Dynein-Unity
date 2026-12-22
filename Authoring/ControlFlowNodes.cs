#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Number of Switch cases, excluding Default.
    /// </para>
    /// <para>
    /// Switch のケース数。Default は含めない。
    /// </para>
    /// </summary>
    public enum SwitchCaseCount
    {
        [InspectorName("1")] One = 1,
        [InspectorName("2")] Two = 2,
        [InspectorName("3")] Three = 3,
        [InspectorName("4")] Four = 4,
        [InspectorName("5")] Five = 5,
        [InspectorName("6")] Six = 6,
        [InspectorName("7")] Seven = 7,
        [InspectorName("8")] Eight = 8,
        [InspectorName("9")] Nine = 9,
        [InspectorName("10")] Ten = 10,
        [InspectorName("11")] Eleven = 11,
        [InspectorName("12")] Twelve = 12,
        [InspectorName("13")] Thirteen = 13,
        [InspectorName("14")] Fourteen = 14,
        [InspectorName("15")] Fifteen = 15,
        [InspectorName("16")] Sixteen = 16,
    }

    [Serializable]
    [Node("Core")]
    public class Start : FlowNodeBase
    {
        public override string runtimeType => "Start";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecOutputPort(context, "out");
        }
    }

    [Serializable]
    [Node("Core")]
    public class Log : FlowNodeBase
    {
        public override string runtimeType => "Log";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<string>("message").Build();
        }
    }

    [Serializable]
    [Node("Core")]
    public class Wait : FlowNodeBase
    {
        public override string runtimeType => "Wait";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<float>("seconds").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Waits for the specified number of frames; an absent or nonpositive value waits one frame.
    /// </para>
    /// <para>
    /// 指定フレーム数待つ(未接続・0以下は1フレーム)。毎フレーム判定するループの骨格に使う
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class WaitFrame : FlowNodeBase
    {
        public override string runtimeType => "WaitFrame";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<int>("frames").WithDefaultValue(1).Build();
        }
    }

    /// <summary>
    /// <para>
    /// Branches on condition to the true or false execution output (runtime type Branch).
    /// </para>
    /// <para>
    /// condition 入力で分岐。true / false の実行ポートへ進む(ランタイム型は Branch)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class If : FlowNodeBase
    {
        public override string runtimeType => "Branch";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "true");
            AddExecOutputPort(context, "false");
            context.AddInputPort<bool>("condition").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Branches to the first matching case. Auto retains the concrete comparison type, including enums;
    /// value accepts dynamic object inputs. Default is execution output 0.
    /// </para>
    /// <para>
    /// 最初に一致したケースへ分岐する。Auto は enum を含む具体型を比較ポートに保持する。 value は動的な GetMember 出力を受けられるよう object のまま。Default
    /// は実行出力0。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Switch : FlowNodeBase
    {
        // CLR 名は編集アセットの型復元用のみ。.flow は比較バリアント名と型付きリテラルだけを使う。
        [SerializeField] string resolvedTypeName = "";
        [SerializeField] int dynamicCaseMask;
        [SerializeField] int caseReviewMask;
        [SerializeField] string previousCaseTypeName = "";

        Type? ResolvedType => TypeNames.Resolve(resolvedTypeName);
        int CaseCount => Math.Clamp((int)GetOption("count", SwitchCaseCount.Two), 1, 16);

        Type? EffectiveType => EffectiveValueType(resolvedTypeName);

        public override string runtimeType => "Switch" + (ToValueKindFromType(EffectiveType) ?? ValueKind.Object);

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<ValueKind>("type").WithDisplayName("Type").WithDefaultValue(ValueKind.Auto).Build();
            context.AddOption<SwitchCaseCount>("count").WithDisplayName("Count").WithDefaultValue(SwitchCaseCount.Two).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort("in").AsVertical().WithCapacity(PortCapacity.Multi).Build();
            var effectiveType = EffectiveType;
            AddObjectInputPort(context, "value", effectiveType);
            // 出力のラベルは空にする(行が入力の Case と揃うため。Default は value 行の右端に固定文字で出す = ViewPortNotes)
            context.AddOutputPort("default").WithDisplayName("").WithCapacity(PortCapacity.Single).Build();
            var type = effectiveType ?? typeof(object);
            int count = CaseCount;
            for (int i = 0; i < count; i++)
            {
                var name = "case" + i;
                // object 出力が既に接続されているケースを、型確定時に切断しない。
                // DefineNode 中は旧ポートを参照できないため、RefreshAutoType で記憶した接続型を使う。
                var portType = (dynamicCaseMask & (1 << i)) != 0 ? typeof(object) : type;
                var label = TypeLabel("Case " + (i + 1), type);
                if ((caseReviewMask & (1 << i)) != 0) label += EditorL10n.Tr(" [Review: Reselect value]");
                context.AddInputPort(name).WithDataType(portType).WithDisplayName(label).Build();
                context.AddOutputPort(name).WithDisplayName("").WithCapacity(PortCapacity.Single).Build();
            }
        }

        protected internal override IEnumerable<(string inputPortName, string text)> ViewPortNotes()
        {
            yield return ("value", "Default");
        }

        // 入力欄で選び直した case(保存しない。次の RefreshAutoType で再設定の確認に使って消す)
        [NonSerialized] int editedCaseMask;

        protected internal override void OnInputValueEdited(string portName)
        {
            if (portName.StartsWith("case", StringComparison.Ordinal) && int.TryParse(portName.Substring(4), out int index) && index is >= 0 and < 16)
                editedCaseMask |= 1 << index;
        }

        public override bool RefreshAutoType()
        {
            int count = CaseCount;
            int dynamicMask = 0;
            for (int i = 0; i < count; i++)
                if (ObjectNodeValidation.FindInputPort(this, "case" + i)?.FirstConnectedPort?.DataType == typeof(object))
                    dynamicMask |= 1 << i;
            bool changed = dynamicMask != dynamicCaseMask;
            dynamicCaseMask = dynamicMask;
            // The discriminant is authoritative; stale case wires must not prevent a new enum type.
            var inferred = InferConnectedInputType("value") ?? InferConnectedInputType();
            var previous = string.IsNullOrEmpty(previousCaseTypeName) ? ResolvedType : TypeNames.Resolve(previousCaseTypeName);
            changed |= RefreshValueType(ref resolvedTypeName, inferred);
            var type = EffectiveType;
            int edited = editedCaseMask;
            editedCaseMask = 0;
            if (previous != null && type != null && previous != type && (previous.IsEnum || type.IsEnum))
            {
                // Include temporarily hidden slots so shrinking Count cannot bypass review.
                caseReviewMask = 0xffff;
                edited = 0;   // 型が変わる前の編集は確認にならない
                changed = true;
            }
            // 型が同じなら保存名の書式違いは書き直さない(アセットの無用な差分を避ける)
            if (TypeNames.Resolve(previousCaseTypeName) != type) previousCaseTypeName = TypeNames.Of(type);
            for (int i = 0; i < count; i++)
            {
                if ((caseReviewMask & (1 << i)) == 0) continue;
                // 確認済みにするのは、新しい型の定数・データ出力を繋いだときと、入力欄で値を選び直したとき
                var source = ObjectNodeValidation.FindInputPort(this, "case" + i)?.FirstConnectedPort?.DataType;
                bool reselected = (edited & (1 << i)) != 0 && source == null;
                if (!reselected && (source == null || source != type)) continue;
                caseReviewMask &= ~(1 << i);
                changed = true;
            }
            return changed;
        }

        public override bool ShouldExportInput(IPort port)
            => !port.Name.StartsWith("case", StringComparison.Ordinal)
               || !int.TryParse(port.Name.Substring(4), out int index) || (caseReviewMask & (1 << index)) == 0;

        public override void ExportParams(Dictionary<string, object?> parameters)
            => parameters["count"] = CaseCount;

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if ((caseReviewMask & ((1 << CaseCount) - 1)) != 0)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Switch: The enum type changed. Reselect the value of each [Review] case or connect a constant of the new type. Unconfirmed cases are excluded from comparisons ({0})", assetPath));
            if (EffectiveType == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Switch: Type is unresolved. Exporting as an Object comparison ({0})", assetPath));
            if (ObjectNodeValidation.FindInputPort(this, "value")?.FirstConnectedPort == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Switch: value is not set. Continuing to Default ({0})", assetPath));
            // 不一致のまま Auto が確定したと誤認しないよう、型の衝突も通知する。
            Type? found = null;
            foreach (var port in GetInputPorts())
            {
                var source = port.FirstConnectedPort?.DataType;
                if (source == null || source == typeof(object)) continue;
                if (found != null && found != source && !IsWidening(found, source) && !IsWidening(source, found)
                    && GetOption("type", ValueKind.Auto) == ValueKind.Auto)
                {
                    Debug.LogWarning(EditorL10n.Tr("Dynein: Switch: Auto input types do not match. Check Type or the connections ({0})", assetPath));
                    break;
                }
                found = source;
            }
        }
    }

    /// <summary>
    /// <para>
    /// Assigns a variable. The connected type is displayed for clarity, but the resolved value is stored
    /// without conversion by the node.
    /// </para>
    /// <para>
    /// 変数に値を設定する。SetMember と同じ接続専用の object 入力。 接続値の具体型は表示用に保持し、型変換せずそのまま格納する。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Set : FlowNodeBase
    {
        // Keep the field name to preserve previously saved display metadata.
        [SerializeField] string resolvedValueTypeName = "";

        public override string runtimeType => "Set";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("variable").WithDisplayName("Variable").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            AddObjectInputPort(context, "value", TypeNames.Resolve(resolvedValueTypeName));
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["variable"] = GetOption("variable", "");
        }

        public override bool RefreshAutoType()
        {
            var source = ObjectNodeValidation.FindInputPort(this, "value")?.FirstConnectedPort;
            if (source == null) return false;
            // 型で比較する(保存名の書式違いでは書き直さない)
            if (TypeNames.Resolve(resolvedValueTypeName) == source.DataType) return false;
            resolvedValueTypeName = TypeNames.Of(source.DataType);
            return true;
        }

        public override bool ShouldExportInput(IPort port)
            => port.Name != "value" || port.FirstConnectedPort != null;

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (ObjectNodeValidation.FindInputPort(this, "value")?.FirstConnectedPort == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Set: value is not connected. Connect a constant or data output ({0})", assetPath));
        }
    }
}
