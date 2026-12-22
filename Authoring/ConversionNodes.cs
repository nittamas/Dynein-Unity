#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Converts int, float or bool to string; Type defaults to Auto.
    /// </para>
    /// <para>
    /// string へ変換。Type オプションで入力型(Int/Float/Bool。既定 Auto)を選ぶ
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class ToString : FlowNodeBase
    {
        public enum FromKind { Int, Float, Bool, Auto }

        [SerializeField] FromKind resolvedFrom = FromKind.Auto;

        public override string runtimeType
        {
            get
            {
                var from = EffectiveFrom();
                return (from == FromKind.Auto ? FromKind.Int : from) + "ToString";
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<FromKind>("from").WithDisplayName("Type").WithDefaultValue(FromKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var kind = EffectiveFrom() switch
            {
                FromKind.Float => ValueKind.Float,
                FromKind.Bool => ValueKind.Bool,
                FromKind.Auto => ValueKind.Auto,
                _ => ValueKind.Int,
            };
            AddValueInputPort(context, "value", kind);
            context.AddOutputPort<string>("out").Build();
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType("value");
            var inferred = source == typeof(int) ? FromKind.Int
                : source == typeof(float) ? FromKind.Float
                : source == typeof(bool) ? FromKind.Bool
                : FromKind.Auto;
            return RefreshOption("from", FromKind.Auto, ref resolvedFrom, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveFrom() == FromKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: ToString: Input type is unresolved. Connect int/float/bool or specify Type. Exporting as Int ({0})", assetPath));
        }

        FromKind EffectiveFrom() => EffectiveOption("from", FromKind.Auto, resolvedFrom);
    }

    /// <summary>
    /// <para>
    /// Converts float or string to int. Floats are truncated; invalid numeric text yields zero.
    /// </para>
    /// <para>
    /// int へ変換(float は切り捨て、文字列の数値化失敗は 0)。Type オプションで入力型(Float/String。既定 Auto)を選ぶ
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class ToInt : FlowNodeBase
    {
        public enum FromKind { Float, String, Auto }

        [SerializeField] FromKind resolvedFrom = FromKind.Auto;

        public override string runtimeType
        {
            get
            {
                var from = EffectiveFrom();
                return (from == FromKind.Auto ? FromKind.Float : from) + "ToInt";
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<FromKind>("from").WithDisplayName("Type").WithDefaultValue(FromKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var kind = EffectiveFrom() switch
            {
                FromKind.String => ValueKind.String,
                FromKind.Auto => ValueKind.Auto,
                _ => ValueKind.Float,
            };
            AddValueInputPort(context, "value", kind);
            context.AddOutputPort<int>("out").Build();
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType("value");
            var inferred = source == typeof(float) ? FromKind.Float
                : source == typeof(string) ? FromKind.String
                : FromKind.Auto;
            return RefreshOption("from", FromKind.Auto, ref resolvedFrom, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveFrom() == FromKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: ToInt: Input type is unresolved. Connect float/string or specify Type. Exporting as Float ({0})", assetPath));
        }

        FromKind EffectiveFrom() => EffectiveOption("from", FromKind.Auto, resolvedFrom);
    }

    /// <summary>
    /// <para>
    /// Converts int or string to float; invalid numeric text yields zero.
    /// </para>
    /// <para>
    /// float へ変換(文字列の数値化失敗は 0)。Type オプションで入力型(Int/String。既定 Auto)を選ぶ
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class ToFloat : FlowNodeBase
    {
        public enum FromKind { Int, String, Auto }

        [SerializeField] FromKind resolvedFrom = FromKind.Auto;

        // float → float の変換はないので、int ポートへ float を受けて広げることはしない
        protected override bool widensOnConnection => false;

        public override string runtimeType
        {
            get
            {
                var from = EffectiveFrom();
                return (from == FromKind.Auto ? FromKind.Int : from) + "ToFloat";
            }
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<FromKind>("from").WithDisplayName("Type").WithDefaultValue(FromKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var kind = EffectiveFrom() switch
            {
                FromKind.String => ValueKind.String,
                FromKind.Auto => ValueKind.Auto,
                _ => ValueKind.Int,
            };
            AddValueInputPort(context, "value", kind);
            context.AddOutputPort<float>("out").Build();
        }

        public override bool RefreshAutoType()
        {
            var source = InferConnectedInputType("value");
            var inferred = source == typeof(int) ? FromKind.Int
                : source == typeof(string) ? FromKind.String
                : FromKind.Auto;
            return RefreshOption("from", FromKind.Auto, ref resolvedFrom, inferred);
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (EffectiveFrom() == FromKind.Auto)
                Debug.LogWarning(EditorL10n.Tr("Dynein: ToFloat: Input type is unresolved. Connect int/string or specify Type. Exporting as Int ({0})", assetPath));
        }

        FromKind EffectiveFrom() => EffectiveOption("from", FromKind.Auto, resolvedFrom);
    }

    /// <summary>
    /// <para>
    /// Converts string to bool; only "true" (case-insensitive) is true.
    /// </para>
    /// <para>
    /// bool へ変換("true"/"false" のみ)。入力は string 固定
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class ToBool : FlowNodeBase
    {
        public override string runtimeType => "StringToBool";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<string>("value").Build();
            context.AddOutputPort<bool>("out").Build();
        }
    }

    // ============================================================
    // 書式付きの文字列化
    // 桁数・符号・桁区切りを指定したいときに使う。指定が不要なら直結か ToString(既定変換)でよい
    // ============================================================

    /// <summary>
    /// <para>
    /// Number of decimal places for FloatToString.
    /// </para>
    /// <para>
    /// FloatToString の小数桁数
    /// </para>
    /// </summary>
    public enum DecimalDigits
    {
        [InspectorName("0")] Zero = 0,
        [InspectorName("1")] One = 1,
        [InspectorName("2")] Two = 2,
        [InspectorName("3")] Three = 3,
        [InspectorName("4")] Four = 4,
        [InspectorName("5")] Five = 5,
        [InspectorName("6")] Six = 6,
    }

    /// <summary>
    /// <para>
    /// Minimum integer digits for IntToString, padded with zeros.
    /// </para>
    /// <para>
    /// IntToString の整数部の最小桁数(不足分は 0 で埋める)
    /// </para>
    /// </summary>
    public enum IntegerDigits
    {
        [InspectorName("1")] One = 1,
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
    /// Sign display; Always adds a plus sign to positive values, but not zero.
    /// </para>
    /// <para>
    /// 符号の表示。Always は正の値に "+" を付ける(0 には付けない)
    /// </para>
    /// </summary>
    public enum NumberSign
    {
        Auto,
        Always,
    }

    /// <summary>
    /// <para>
    /// Formats a float with fixed decimal places, retaining trailing zeros. Grouping inserts thousands
    /// separators; int inputs are also accepted.
    /// </para>
    /// <para>
    /// float を小数桁数固定で文字列化する(末尾の 0 は残す。例: Decimals=3 で 1.5 → "1.500")。 Grouping は整数部を3桁ごとに "," で区切る。int
    /// も直結できる
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class FloatToString : FlowNodeBase
    {
        public override string runtimeType => "FloatToString";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<DecimalDigits>("decimals").WithDisplayName("Decimals").WithDefaultValue(DecimalDigits.Three).Build();
            context.AddOption<NumberSign>("sign").WithDisplayName("Sign").WithDefaultValue(NumberSign.Auto).Build();
            context.AddOption<bool>("grouping").WithDisplayName("Grouping").WithDefaultValue(false).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<float>("value").Build();
            context.AddOutputPort<string>("out").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            // Runtime の既定(2桁)とエディタの既定(3桁)が違うので、桁数は常に書き出す
            parameters["decimals"] = (long)GetOption("decimals", DecimalDigits.Three);
            if (GetOption("sign", NumberSign.Auto) == NumberSign.Always) parameters["alwaysSign"] = true;
            if (GetOption("grouping", false)) parameters["grouping"] = true;
        }
    }

    /// <summary>
    /// <para>
    /// Formats an integer with a minimum digit count and optional thousands separators.
    /// </para>
    /// <para>
    /// int を書式付きで文字列化する。Min Digits は整数部の最小桁数(例: 3 で 7 → "007")、 Grouping は3桁ごとに "," で区切る
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class IntToString : FlowNodeBase
    {
        public override string runtimeType => "IntToString";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<IntegerDigits>("minDigits").WithDisplayName("Min Digits").WithDefaultValue(IntegerDigits.One).Build();
            context.AddOption<NumberSign>("sign").WithDisplayName("Sign").WithDefaultValue(NumberSign.Auto).Build();
            context.AddOption<bool>("grouping").WithDisplayName("Grouping").WithDefaultValue(false).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<int>("value").Build();
            context.AddOutputPort<string>("out").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            var minDigits = (int)GetOption("minDigits", IntegerDigits.One);
            if (minDigits > 1) parameters["minDigits"] = (long)minDigits;
            if (GetOption("sign", NumberSign.Auto) == NumberSign.Always) parameters["alwaysSign"] = true;
            if (GetOption("grouping", false)) parameters["grouping"] = true;
        }
    }
}
