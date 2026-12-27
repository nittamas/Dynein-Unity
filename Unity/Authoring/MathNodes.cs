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
    /// Vector port type. Auto infers from connections; unresolved Auto exports as Vector3 with a warning.
    /// </para>
    /// <para>
    /// ベクトルポートの型(Type オプション)。 Auto は「最初に繋いだ型に自動適応」(未確定のままのエクスポートは Vector3 扱い + 警告)
    /// </para>
    /// </summary>
    public enum VectorType
    {
        Vector3,
        Vector2,
        Auto,
    }

    /// <summary>
    /// <para>
    /// Lerp value type. Auto infers from connections.
    /// </para>
    /// <para>
    /// Lerp の値型(Type オプション)。Auto は最初に繋いだ型に自動適応
    /// </para>
    /// </summary>
    public enum LerpKind
    {
        Float,
        Vector2,
        Vector3,
        Auto,
        Color,
    }

    /// <summary>
    /// <para>MoveTowards value type. Auto infers from connections.</para>
    /// <para>MoveTowards の型。Auto は接続から型を決定する。</para>
    /// </summary>
    public enum MoveTowardsKind
    {
        Float,
        Vector2,
        Vector3,
        Auto,
    }

    // owner に依存しないため、他の用途セットから継承して利用できる。

    /// <summary>
    /// <para>
    /// Base for nodes with vector inputs and Type. Auto infers Vector2 or Vector3 from connections;
    /// unresolved Auto exports as Vector3 with a warning.
    /// </para>
    /// <para>
    /// ベクトル入力を持つノードの基底。Type(Vector3/Vector2/Auto)を持ち、 Auto(既定)は最初に繋いだベクトル型に確定する(未確定の間ポートは object)。
    /// 未確定のままエクスポートすると Vector3 として書き出し、警告する
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class VectorTypedNodeBase : FlowNodeBase
    {
        [SerializeField] VectorType resolvedType = VectorType.Auto;

        /// <summary>Input port names used for type inference; empty means all typed inputs.</summary>
        protected virtual string[] inferencePorts => Array.Empty<string>();

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<VectorType>("type").WithDisplayName("Type").WithDefaultValue(VectorType.Auto).Build();
        }

        protected VectorType EffectiveVectorType()
        {
            return EffectiveOption("type", VectorType.Auto, resolvedType);
        }

        /// <summary>Returns the effective vector type for export, falling back to Vector3.</summary>
        protected VectorType ExportVectorType()
        {
            var type = EffectiveVectorType();
            return type == VectorType.Auto ? VectorType.Vector3 : type;
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType(inferencePorts);
            var inferred = source == typeof(Vector3) ? VectorType.Vector3
                : source == typeof(Vector2) ? VectorType.Vector2
                : VectorType.Auto;
            return RefreshOption("type", VectorType.Auto, ref resolvedType, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveVectorType() == VectorType.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Type is unresolved. Connect Vector2/Vector3 or specify Type. Exporting as Vector3 ({1})", GetType().Name, assetPath));
        }
    }

    /// <summary>
    /// <para>
    /// Base for variadic vector folds with Type and Count; Auto infers the vector type.
    /// </para>
    /// <para>
    /// ベクトルの畳み込み演算の基底(Type と Count を持つ。Auto は接続に自動適応)
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class VectorFoldNodeBase : VariadicDataNodeBase
    {
        [SerializeField] VectorType resolvedType = VectorType.Auto;

        protected abstract string baseRuntimeType { get; }
        public override string runtimeType => baseRuntimeType + ExportVectorType();

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<VectorType>("type").WithDisplayName("Type").WithDefaultValue(VectorType.Auto).Build();
            base.OnDefineOptions(context);
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveVectorType();
            int count = GetInputPortCount();
            for (int i = 0; i < count; i++)
            {
                UnityPorts.AddVectorInput(context, i.ToString(), type);
            }
            UnityPorts.AddVectorOutput(context, "out", type);
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType();
            var inferred = source == typeof(Vector3) ? VectorType.Vector3
                : source == typeof(Vector2) ? VectorType.Vector2
                : VectorType.Auto;
            return RefreshOption("type", VectorType.Auto, ref resolvedType, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveVectorType() == VectorType.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Type is unresolved. Connect Vector2/Vector3 or specify Type. Exporting as Vector3 ({1})", GetType().Name, assetPath));
        }

        VectorType EffectiveVectorType()
        {
            return EffectiveOption("type", VectorType.Auto, resolvedType);
        }

        VectorType ExportVectorType()
        {
            var type = EffectiveVectorType();
            return type == VectorType.Auto ? VectorType.Vector3 : type;
        }
    }

    [Serializable]
    [Node("Unity")]
    public class AddVector : VectorFoldNodeBase
    {
        protected override string baseRuntimeType => "Add";
    }

    [Serializable]
    [Node("Unity")]
    public class SubtractVector : VectorFoldNodeBase
    {
        protected override string baseRuntimeType => "Subtract";
    }

    /// <summary>
    /// <para>
    /// Scales a vector by a float; a negative factor reverses its direction.
    /// </para>
    /// <para>
    /// ベクトルの float 倍(向きはそのまま長さを変える。-1 で反転)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class ScaleVector : VectorTypedNodeBase
    {
        public override string runtimeType => "Scale" + ExportVectorType();
        protected override string[] inferencePorts => new[] { "value" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveVectorType();
            UnityPorts.AddVectorInput(context, "value", type);
            context.AddInputPort<float>("scale").WithDefaultValue(1f).Build();
            UnityPorts.AddVectorOutput(context, "out", type);
        }
    }

    /// <summary>
    /// <para>
    /// Normalizes a vector; zero remains zero.
    /// </para>
    /// <para>
    /// 正規化(長さ1)。ゼロベクトルはゼロベクトルのまま
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class NormalizeVector : VectorTypedNodeBase
    {
        public override string runtimeType => "Normalize" + ExportVectorType();
        protected override string[] inferencePorts => new[] { "value" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveVectorType();
            UnityPorts.AddVectorInput(context, "value", type);
            UnityPorts.AddVectorOutput(context, "out", type);
        }
    }

    /// <summary>
    /// <para>
    /// Returns vector length.
    /// </para>
    /// <para>
    /// ベクトルの長さ
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class VectorLength : VectorTypedNodeBase
    {
        public override string runtimeType => "Length" + ExportVectorType();
        protected override string[] inferencePorts => new[] { "value" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            UnityPorts.AddVectorInput(context, "value", EffectiveVectorType());
            context.AddOutputPort<float>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Returns the dot product of two vectors, including their magnitudes.
    /// </para>
    /// <para>
    /// 2つのベクトルの内積。入力の長さを含めて計算する。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Dot : VectorTypedNodeBase
    {
        public override string runtimeType => "Dot" + ExportVectorType();
        protected override string[] inferencePorts => new[] { "a", "b" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveVectorType();
            UnityPorts.AddVectorInput(context, "a", type);
            UnityPorts.AddVectorInput(context, "b", type);
            context.AddOutputPort<float>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Returns the distance between two points.
    /// </para>
    /// <para>
    /// 2点間の距離
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Distance : VectorTypedNodeBase
    {
        public override string runtimeType => "Distance" + ExportVectorType();
        protected override string[] inferencePorts => new[] { "a", "b" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveVectorType();
            UnityPorts.AddVectorInput(context, "a", type);
            UnityPorts.AddVectorInput(context, "b", type);
            context.AddOutputPort<float>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Linearly interpolates Float, Vector2, Vector3 or Color with t clamped to 0–1. Auto infers from a/b;
    /// unresolved Auto exports as Float with a warning.
    /// </para>
    /// <para>
    /// 線形補間(t は 0〜1 にクランプ)。Type オプションで Float / Vector2 / Vector3 / Color を切り替える。 既定は Auto: a / b
    /// に最初に繋いだ型に確定する(未確定のままのエクスポートは Float 扱い + 警告)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Lerp : FlowNodeBase
    {
        [SerializeField] LerpKind resolvedKind = LerpKind.Auto;

        public override string runtimeType
        {
            get
            {
                var kind = EffectiveKind();
                return "Lerp" + (kind == LerpKind.Auto ? LerpKind.Float : kind);
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<LerpKind>("type").WithDisplayName("Type").WithDefaultValue(LerpKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var kind = EffectiveKind();
            AddPort(context, "a", kind, input: true);
            AddPort(context, "b", kind, input: true);
            context.AddInputPort<float>("t").Build();
            AddPort(context, "out", kind, input: false);
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType("a", "b");
            var inferred = source == typeof(float) ? LerpKind.Float
                : source == typeof(Vector2) ? LerpKind.Vector2
                : source == typeof(Vector3) ? LerpKind.Vector3
                : source == typeof(Color) ? LerpKind.Color
                : LerpKind.Auto;
            return RefreshOption("type", LerpKind.Auto, ref resolvedKind, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveKind() == LerpKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Lerp: Type is unresolved. Connect float/Vector2/Vector3/Color to a / b or specify Type. Exporting as Float ({0})", assetPath));
        }

        LerpKind EffectiveKind()
        {
            return EffectiveOption("type", LerpKind.Auto, resolvedKind);
        }

        static void AddPort(IPortDefinitionContext context, string name, LerpKind kind, bool input)
        {
            var type = kind == LerpKind.Auto ? null : kind == LerpKind.Vector2 ? typeof(Vector2)
                : kind == LerpKind.Vector3 ? typeof(Vector3) : kind == LerpKind.Color ? typeof(Color) : typeof(float);
            if (input && kind == LerpKind.Color)
                TrackPortType(context.AddInputPort<Color>(name).WithDefaultValue(Color.white).WithDisplayName(TypeLabel(name, type)).Build(), type);
            else if (input) TrackPortType(context.AddInputPort(name).WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel(name, type)).Build(), type);
            else TrackPortType(context.AddOutputPort(name).WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel(name, type)).Build(), type);
        }
    }

    /// <summary>
    /// <para>Moves a float or vector towards its target by at most maxDelta per evaluation.</para>
    /// <para>float またはベクトルを1回の評価で最大 maxDelta だけ目標値に近づける。</para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class MoveTowards : FlowNodeBase
    {
        [SerializeField] MoveTowardsKind resolvedKind = MoveTowardsKind.Auto;

        public override string runtimeType
            => "MoveTowards" + (EffectiveKind() == MoveTowardsKind.Auto ? MoveTowardsKind.Float : EffectiveKind());

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<MoveTowardsKind>("type").WithDisplayName("Type").WithDefaultValue(MoveTowardsKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var kind = EffectiveKind();
            Type? type = kind == MoveTowardsKind.Auto ? null : kind == MoveTowardsKind.Vector2 ? typeof(Vector2)
                : kind == MoveTowardsKind.Vector3 ? typeof(Vector3) : typeof(float);
            TrackPortType(context.AddInputPort("current").WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel("current", type)).Build(), type);
            TrackPortType(context.AddInputPort("target").WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel("target", type)).Build(), type);
            context.AddInputPort<float>("maxDelta").Build();
            TrackPortType(context.AddOutputPort("out").WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel("out", type)).Build(), type);
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType("current", "target");
            var inferred = source == typeof(float) ? MoveTowardsKind.Float
                : source == typeof(Vector2) ? MoveTowardsKind.Vector2
                : source == typeof(Vector3) ? MoveTowardsKind.Vector3
                : MoveTowardsKind.Auto;
            return RefreshOption("type", MoveTowardsKind.Auto, ref resolvedKind, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveKind() == MoveTowardsKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: MoveTowards: Type is unresolved. Connect float/Vector2/Vector3 to current / target or specify Type. Exporting as Float ({0})", assetPath));
        }

        MoveTowardsKind EffectiveKind() => EffectiveOption("type", MoveTowardsKind.Auto, resolvedKind);
    }

    /// <summary>
    /// <para>Interpolates two rotations spherically with t clamped to 0–1.</para>
    /// <para>2つの回転を球面線形補間する。t は 0〜1 にクランプ。</para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Slerp : FlowNodeBase
    {
        public override string runtimeType => "Slerp";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<Quaternion>("a").WithDefaultValue(Quaternion.identity).Build();
            context.AddInputPort<Quaternion>("b").WithDefaultValue(Quaternion.identity).Build();
            context.AddInputPort<float>("t").Build();
            context.AddOutputPort<Quaternion>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Converts Vector3 to Vector2, discarding z.
    /// </para>
    /// <para>
    /// Vector3 → Vector2(z を捨てる)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class ToVector2 : FlowNodeBase
    {
        public override string runtimeType => "Vector3ToVector2";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<Vector3>("value").Build();
            context.AddOutputPort<Vector2>("out").Build();
        }
    }

    /// <summary>
    /// <para>Converts Vector2 to Vector3 with z set to zero.</para>
    /// <para>Vector2 を Vector3 に変換する (z = 0)。</para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class ToVector3 : FlowNodeBase
    {
        public override string runtimeType => "Vector2ToVector3";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<Vector2>("value").Build();
            context.AddOutputPort<Vector3>("out").Build();
        }
    }

    // ============================================================
    // Quaternion / 時間 / 乱数
    // ============================================================

    /// <summary>
    /// <para>
    /// Creates a quaternion from Euler angles in degrees.
    /// </para>
    /// <para>
    /// オイラー角(度)から Quaternion を作る
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Euler : FlowNodeBase
    {
        public override string runtimeType => "Euler";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<float>("x").Build();
            context.AddInputPort<float>("y").Build();
            context.AddInputPort<float>("z").Build();
            context.AddOutputPort<Quaternion>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Outputs time, deltaTime and unscaledDeltaTime; combine with WaitFrame for frame-rate-independent
    /// updates.
    /// </para>
    /// <para>
    /// 時間(time / deltaTime / unscaledDeltaTime)。WaitFrame ループと組み合わせてフレームレート非依存の移動に使う
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Time : FlowNodeBase
    {
        public override string runtimeType => "Time";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddOutputPort<float>("time").Build();
            context.AddOutputPort<float>("deltaTime").Build();
            context.AddOutputPort<float>("unscaledDeltaTime").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Samples a random int (max exclusive) or float (max inclusive). Every pull samples again; use Set to
    /// retain a sample.
    /// </para>
    /// <para>
    /// 乱数(Int: min 以上 max 未満 / Float: min 以上 max 以下)。 データノードなので読まれるたびに再抽選される。同じ値を使い回すときは Set で変数に格納する
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Unity")]
    public class Random : FlowNodeBase
    {
        [SerializeField] NumberType resolvedType = NumberType.Auto;

        public override string runtimeType
        {
            get
            {
                var type = EffectiveType();
                return "Random" + (type == NumberType.Auto ? NumberType.Int : type);
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            // min / max はリテラル入力が主なので、既定は Auto ではなく Int(Auto を選べば接続に適応する)
            context.AddOption<NumberType>("type").WithDisplayName("Type").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = EffectiveType();
            var kind = type == NumberType.Auto ? ValueKind.Auto : ToValueKind(type);
            AddValueInputPort(context, "min", kind);
            AddValueInputPort(context, "max", kind);
            AddValueOutputPort(context, "out", kind);
        }

        public override bool RefreshAutoType()
        {
            var inferred = ToNumberTypeFromType(InferConnectedInputType("min", "max"));
            return RefreshOption("type", NumberType.Int, ref resolvedType, inferred ?? NumberType.Auto);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveType() == NumberType.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Random: Type is unresolved. Connect int / float or specify Type. Exporting as Int ({0})", assetPath));
        }

        NumberType EffectiveType()
        {
            return EffectiveOption("type", NumberType.Int, resolvedType);
        }
    }
}
