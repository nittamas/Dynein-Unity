#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Numeric port type. Auto starts with object ports and infers int or float from connections, retaining
    /// the inferred type.
    /// </para>
    /// <para>
    /// 数値ポートの型(Add 等の Type オプション)。 Auto は「最初に繋いだ型に自動適応」: ポートは object(何でも接続可)で始まり、 int / float
    /// の接続を検知するとその型に確定する(確定結果はノードに保持される)
    /// </para>
    /// </summary>
    public enum NumberType
    {
        Int,
        Float,
        Auto,
    }

    /// <summary>
    /// <para>
    /// Value port type. Object accepts any typed input; Equal uses object equality. Auto infers a concrete
    /// type, including enums.
    /// </para>
    /// <para>
    /// 値ポートの型(Equal / GetMember / Switch の Type オプション)。 Object は任意のオブジェクト(object ポート。あらゆる型付きポートから接続できる)。
    /// Equal で Object を選ぶと参照・オブジェクト比較(EqualObject)になる。 Auto は接続・メンバ情報から具体型を解決する(enum 型も保持する)。
    /// </para>
    /// </summary>
    public enum ValueKind
    {
        Bool,
        Int,
        Float,
        String,
        Object,
        Auto,
    }

    /// <summary>
    /// <para>
    /// Number of variadic inputs (2–8). Chain nodes if more inputs are needed.
    /// </para>
    /// <para>
    /// 可変個入力数 (2〜8)。さらに入力が必要ならノードを連結する。
    /// </para>
    /// </summary>
    public enum InputCount
    {
        [InspectorName("2")] Two = 2,
        [InspectorName("3")] Three = 3,
        [InspectorName("4")] Four = 4,
        [InspectorName("5")] Five = 5,
        [InspectorName("6")] Six = 6,
        [InspectorName("7")] Seven = 7,
        [InspectorName("8")] Eight = 8,
    }

    /// <summary>
    /// <para>
    /// Base for data nodes with numbered variadic inputs and one output. Count controls the number of
    /// inputs.
    /// </para>
    /// <para>
    /// 可変個入力("0","1",...)+単一出力のデータノード基底。Count オプション(ドロップダウン)で入力数を変える
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class VariadicDataNodeBase : FlowNodeBase
    {
        public override string? variadicInputsName => "operands";
        protected virtual int minInputCount => 2;

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            // 既定値なしだと 0(定義外)になり、ドロップダウンが空欄に見える。実効値は従来どおり2(GetInputPortCount)
            context.AddOption<InputCount>("count").WithDisplayName("Count").WithDefaultValue(InputCount.Two).Build();
        }

        protected int GetInputPortCount() => Mathf.Max(minInputCount, (int)GetOption("count", InputCount.Two));
    }

    /// <summary>
    /// <para>
    /// Numeric variadic node base with Type and Count. Auto infers int or float from connections;
    /// unresolved Auto exports as Int with a warning.
    /// </para>
    /// <para>
    /// 数値の可変個入力ノードの基底。Type(Int/Float/Auto)と Count を持つ。 Auto(既定)は最初に繋いだ int / float に確定する(未確定の間ポートは object)。
    /// 未確定のままエクスポートすると Int として書き出し、警告する
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class NumericVariadicNodeBase : VariadicDataNodeBase
    {
        [SerializeField] NumberType resolvedType = NumberType.Auto;

        protected abstract string baseRuntimeType { get; }

        /// <summary>True for a numeric output (fold); false for a bool output (comparison).</summary>
        protected abstract bool numberTypedOutput { get; }

        public override string runtimeType
        {
            get
            {
                var type = EffectiveType();
                return baseRuntimeType + (type == NumberType.Auto ? NumberType.Int : type);
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<NumberType>("type").WithDisplayName("Type").WithDefaultValue(NumberType.Auto).Build();
            base.OnDefineOptions(context);
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveType();
            var kind = type == NumberType.Auto ? ValueKind.Auto : ToValueKind(type);
            int count = GetInputPortCount();
            for (int i = 0; i < count; i++)
            {
                AddValueInputPort(context, i.ToString(), kind);
            }
            if (numberTypedOutput) AddValueOutputPort(context, "out", kind);
            else context.AddOutputPort<bool>("out").Build();
        }

        public override bool RefreshAutoType()
        {
            var inferred = ToNumberTypeFromType(InferConnectedInputType());
            return RefreshOption("type", NumberType.Auto, ref resolvedType, inferred ?? NumberType.Auto);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveType() == NumberType.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Type is unresolved. Connect int / float or specify Type. Exporting as Int ({1})", GetType().Name, assetPath));
        }

        NumberType EffectiveType()
        {
            return EffectiveOption("type", NumberType.Auto, resolvedType);
        }
    }

    /// <summary>
    /// <para>
    /// Base for numeric fold operations with a numeric output.
    /// </para>
    /// <para>
    /// 数値の畳み込み演算の基底(out は数値)
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class NumericFoldNodeBase : NumericVariadicNodeBase
    {
        protected override bool numberTypedOutput => true;
    }

    [Serializable]
    [Node("Core")]
    public class Add : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Add";
    }

    [Serializable]
    [Node("Core")]
    public class Subtract : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Subtract";
    }

    [Serializable]
    [Node("Core")]
    public class Multiply : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Multiply";
    }

    [Serializable]
    [Node("Core")]
    public class Divide : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Divide";
    }

    [Serializable]
    [Node("Core")]
    public class Min : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Min";
    }

    [Serializable]
    [Node("Core")]
    public class Max : NumericFoldNodeBase
    {
        protected override string baseRuntimeType => "Max";
    }

    /// <summary>
    /// <para>
    /// Clamps a numeric value to a range. Type supports inference; the three inputs are fixed.
    /// </para>
    /// <para>
    /// 数値の範囲制限。Type は既存の数値演算と同じ自動適応、入力は3個固定。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Clamp : FlowNodeBase
    {
        [SerializeField] NumberType resolvedType = NumberType.Auto;
        [SerializeField] NumberType maxPortType = NumberType.Auto;
        [SerializeField] bool initializeMaxValue;

        NumberType EffectiveType() => EffectiveOption("type", NumberType.Auto, resolvedType);

        public override string runtimeType
            => "Clamp" + (EffectiveType() == NumberType.Auto ? NumberType.Int : EffectiveType());

        protected override void OnDefineOptions(IOptionDefinitionContext context)
            => context.AddOption<NumberType>("type").WithDisplayName("Type").WithDefaultValue(NumberType.Auto).Build();

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveType();
            var kind = type == NumberType.Auto ? ValueKind.Auto : ToValueKind(type);
            // GTK creates embedded constants after OnDefinePorts returns.
            // Initialize max on the next refresh only when leaving Auto.
            if (maxPortType == NumberType.Auto && type != NumberType.Auto) initializeMaxValue = true;
            AddValueInputPort(context, "value", kind);
            AddValueInputPort(context, "min", kind);
            if (type == NumberType.Float)
                context.AddInputPort<float>("max").WithDisplayName(TypeLabel("max", typeof(float))).WithDefaultValue(1f).Build();
            else if (type == NumberType.Int)
                context.AddInputPort<int>("max").WithDisplayName(TypeLabel("max", typeof(int))).WithDefaultValue(1).Build();
            else
                AddValueInputPort(context, "max", kind);
            maxPortType = type;
            AddValueOutputPort(context, "out", kind);
        }

        public override bool RefreshAutoType()
        {
            if (initializeMaxValue)
            {
                var max = GetInputPortByName("max");
                if (max?.FirstConnectedPort != null) initializeMaxValue = false;
                else if (max?.DataType == typeof(float)) initializeMaxValue = !(max.TrySetValue(1f) || max.TrySetValue<object>(1f));
                else if (max?.DataType == typeof(int)) initializeMaxValue = !(max.TrySetValue(1) || max.TrySetValue<object>(1));
            }
            var inferred = ToNumberTypeFromType(InferConnectedInputType("value", "min", "max"));
            return RefreshOption("type", NumberType.Auto, ref resolvedType, inferred ?? NumberType.Auto);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveType() == NumberType.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Type is unresolved. Connect int / float or specify Type. Exporting as Int ({1})", GetType().Name, assetPath));
        }
    }

    /// <summary>
    /// <para>
    /// Integer remainder with two fixed inputs.
    /// </para>
    /// <para>
    /// 剰余(int のみ、2入力固定)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Modulo : FlowNodeBase
    {
        public override string runtimeType => "ModuloInt";
        public override string? variadicInputsName => "operands";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<int>("0").WithDisplayName("a").Build();
            context.AddInputPort<int>("1").WithDisplayName("b").Build();
            context.AddOutputPort<int>("out").Build();
        }
    }

    [Serializable]
    [Node("Core")]
    public class And : VariadicDataNodeBase
    {
        public override string runtimeType => "And";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            int count = GetInputPortCount();
            for (int i = 0; i < count; i++)
            {
                context.AddInputPort<bool>(i.ToString()).Build();
            }
            context.AddOutputPort<bool>("out").Build();
        }
    }

    [Serializable]
    [Node("Core")]
    public class Or : VariadicDataNodeBase
    {
        public override string runtimeType => "Or";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            int count = GetInputPortCount();
            for (int i = 0; i < count; i++)
            {
                context.AddInputPort<bool>(i.ToString()).Build();
            }
            context.AddOutputPort<bool>("out").Build();
        }
    }

    [Serializable]
    [Node("Core")]
    public class Not : FlowNodeBase
    {
        public override string runtimeType => "Not";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<bool>("value").Build();
            context.AddOutputPort<bool>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Tests whether all inputs are equal. Type supports primitive and object comparison; unresolved Auto
    /// exports as EqualObject.
    /// </para>
    /// <para>
    /// 全入力が同じとき true。Type オプションで bool/int/float/string/Object を切り替える。 既定は Auto: 最初に繋いだ型に確定する。未確定のままのエクスポートは
    /// Object 比較(EqualObject)になる
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Equal : VariadicDataNodeBase
    {
        [SerializeField] ValueKind resolvedKind = ValueKind.Auto;
        [SerializeField] string resolvedValueTypeName = "";

        public override string runtimeType
        {
            get
            {
                var kind = EffectiveKind();
                return "Equal" + (kind == ValueKind.Auto ? ValueKind.Object : kind);
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<ValueKind>("type").WithDisplayName("Type").WithDefaultValue(ValueKind.Auto).Build();
            base.OnDefineOptions(context);
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveValueType(resolvedValueTypeName, resolvedKind);
            int count = GetInputPortCount();
            for (int i = 0; i < count; i++)
            {
                var name = i.ToString();
                TrackPortType(context.AddInputPort(name).WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel(name, type)).Build(), type);
            }
            context.AddOutputPort<bool>("out").Build();
        }

        public override bool RefreshAutoType()
        {
            return RefreshValueType(ref resolvedValueTypeName, InferConnectedInputType(), resolvedKind);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            // 未確定は EqualObject(object.Equals)になる。数値の Equal とは意味が変わる
            // (boxed int 3 と boxed float 3.0f は不一致)ため、確定を促す
            if (EffectiveKind() == ValueKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Equal: Type is unresolved. Connect an input or specify Type. Exporting as an Object comparison ({0})", assetPath));
        }

        ValueKind EffectiveKind()
        {
            var type = EffectiveValueType(resolvedValueTypeName, resolvedKind);
            return type == null ? ValueKind.Auto : ToValueKindFromType(type) ?? ValueKind.Object;
        }
    }

    /// <summary>
    /// <para>
    /// Base for numeric chain comparisons; compares each adjacent pair and returns bool.
    /// </para>
    /// <para>
    /// 数値のチェーン比較の基底(Greater: 全ペアで左>右 = 降順。out は bool)
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class NumericCompareNodeBase : NumericVariadicNodeBase
    {
        protected override bool numberTypedOutput => false;
    }

    [Serializable]
    [Node("Core")]
    public class Greater : NumericCompareNodeBase
    {
        protected override string baseRuntimeType => "Greater";
    }

    [Serializable]
    [Node("Core")]
    public class GreaterOrEqual : NumericCompareNodeBase
    {
        protected override string baseRuntimeType => "GreaterOrEqual";
    }

    [Serializable]
    [Node("Core")]
    public class Less : NumericCompareNodeBase
    {
        protected override string baseRuntimeType => "Less";
    }

    [Serializable]
    [Node("Core")]
    public class LessOrEqual : NumericCompareNodeBase
    {
        protected override string baseRuntimeType => "LessOrEqual";
    }
}
