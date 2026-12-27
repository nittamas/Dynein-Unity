#nullable enable

using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    // ============================================================
    // フローノード
    // ============================================================

    /// <summary>
    /// <para>
    /// Entry node, used as the starting point when entry is not specified.
    /// </para>
    /// <para>
    /// エントリポイント。ランタイムフォーマットに "entry" 指定がない場合、このノードが起点になる
    /// </para>
    /// </summary>
    [GraphNodeType("Start")]
    public sealed class StartNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
            => UniTask.FromResult(0);
    }

    [GraphNodeType("Log")]
    public sealed class LogNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            GraphHost.Log(GetInput("message", ""), definition.name);
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Waits for the specified seconds of game time (affected by Unity's Time.timeScale).
    /// </para>
    /// <para>
    /// 指定秒数待つ(ゲーム時間。Unity では Time.timeScale の影響を受ける)
    /// </para>
    /// </summary>
    [GraphNodeType("Wait")]
    public sealed class WaitNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await GraphHost.scheduler.Delay(GetInput("seconds", 0f), cancel);
            return 0;
        }
    }

    /// <summary>
    /// <para>
    /// Waits for at least one frame, even if the input is absent or less than one.
    /// </para>
    /// <para>
    /// 指定フレーム数待つ(1未満は1に切り上げ。未接続で 0 が来ても1フレーム待ちになる)。 毎フレーム判定するループの骨格に使う。
    /// </para>
    /// </summary>
    [GraphNodeType("WaitFrame")]
    public sealed class WaitFrameNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await GraphHost.scheduler.DelayFrame(Math.Max(1, GetInput("frames", 1)), cancel);
            return 0;
        }
    }

    /// <summary>
    /// <para>
    /// Branches on condition: true goes to port 0, false to port 1.
    /// </para>
    /// <para>
    /// condition 入力で分岐する。true → ポート0、false → ポート1
    /// </para>
    /// </summary>
    [GraphNodeType("Branch")]
    public sealed class BranchNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
            => UniTask.FromResult(GetInput("condition", false) ? 0 : 1);
    }

    /// <summary>
    /// <para>
    /// Reads value once, then compares case0 through case15. Default is port 0; case i uses port i+1.
    /// Unspecified cases are skipped without changing output indices.
    /// </para>
    /// <para>
    /// value を一度読み、case0..case15 を順に比較する。Default=0、一致ケース=i+1。 未設定ケースは読み飛ばす。入力は配列に詰めず、欠番があっても出力番号を保つ。
    /// </para>
    /// </summary>
    public abstract class SwitchNode<T> : GraphNode
    {
        public int count = 2;
        protected virtual T? defaultValue => default;
        protected abstract bool Matches(T? value, T? candidate);

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (count < 1 || count > 16)
            {
                WarnOnce("Dynein: Switch: count must be between 1 and 16. Continuing to Default");
                return UniTask.FromResult(0);
            }
            if (!HasInput("value"))
            {
                WarnOnce("Dynein: Switch: value is not set. Continuing to Default");
                return UniTask.FromResult(0);
            }

            var value = GetInput("value", defaultValue);
            for (int i = 0; i < count; i++)
            {
                if (HasInput(caseNames[i]) && Matches(value, GetInput(caseNames[i], defaultValue)))
                    return UniTask.FromResult(i + 1);
            }
            return UniTask.FromResult(0);
        }

        static readonly string[] caseNames =
        {
            "case0", "case1", "case2", "case3", "case4", "case5", "case6", "case7",
            "case8", "case9", "case10", "case11", "case12", "case13", "case14", "case15"
        };
    }

    [GraphNodeType("SwitchBool")]
    public sealed class SwitchBoolNode : SwitchNode<bool>
    {
        protected override bool Matches(bool value, bool candidate) => value == candidate;
    }

    [GraphNodeType("SwitchInt")]
    public sealed class SwitchIntNode : SwitchNode<int>
    {
        protected override bool Matches(int value, int candidate) => value == candidate;
    }

    [GraphNodeType("SwitchFloat")]
    public sealed class SwitchFloatNode : SwitchNode<float>
    {
        protected override bool Matches(float value, float candidate) => value == candidate;
    }

    [GraphNodeType("SwitchString")]
    public sealed class SwitchStringNode : SwitchNode<string>
    {
        protected override string defaultValue => "";
        protected override bool Matches(string? value, string? candidate) => string.Equals(value, candidate, StringComparison.Ordinal);
    }

    [GraphNodeType("SwitchObject")]
    public sealed class SwitchObjectNode : SwitchNode<object?>
    {
        protected override bool Matches(object? value, object? candidate) => Equals(value, candidate);
    }

    /// <summary>
    /// <para>
    /// Stores the resolved input value as a graph variable without node-level conversion.
    /// </para>
    /// <para>
    /// value 入力の値を変数に格納する。値は解決されたままの型で格納される。
    /// </para>
    /// </summary>
    [GraphNodeType("Set")]
    public sealed class SetNode : GraphNode
    {
        public string variable = "";

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            if (context.strictVariables && !context.HasVariable(variable))
                WarnOnce($"Dynein: Set: Created undeclared variable \"{variable}\" (strict)");
            context.SetVariable(variable, GetInputRaw("value"));
            return UniTask.FromResult(0);
        }
    }

    // ============================================================
    // 数値演算(データノード)
    // 可変個入力 "operands" を左から畳み込み、出力ポート0に書く。
    // int 版と float 版は別ノード(エディタの Type オプションで切り替わる)。
    // ============================================================

    public abstract class IntFoldNode : GraphDataNode
    {
        protected abstract int Fold(int accumulator, int value);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            int accumulator = operands.Get(0, 0);
            for (int i = 1; i < count; i++)
            {
                accumulator = Fold(accumulator, operands.Get(i, 0));
            }
            SetOutput(0, accumulator);
        }
    }

    public abstract class FloatFoldNode : GraphDataNode
    {
        protected abstract float Fold(float accumulator, float value);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            float accumulator = operands.Get(0, 0f);
            for (int i = 1; i < count; i++)
            {
                accumulator = Fold(accumulator, operands.Get(i, 0f));
            }
            SetOutput(0, accumulator);
        }
    }

    [GraphNodeType("AddInt")]
    public sealed class AddIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value) => accumulator + value;
    }

    [GraphNodeType("SubtractInt")]
    public sealed class SubtractIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value) => accumulator - value;
    }

    [GraphNodeType("MultiplyInt")]
    public sealed class MultiplyIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value) => accumulator * value;
    }

    /// <summary>
    /// <para>
    /// Integer division, truncating toward zero. Division by zero logs a warning and returns zero.
    /// </para>
    /// <para>
    /// 整数除算(C#準拠の切り捨て)。0除算は警告を出して0
    /// </para>
    /// </summary>
    [GraphNodeType("DivideInt")]
    public sealed class DivideIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value)
        {
            if (value == 0)
            {
                GraphHost.LogWarning("Dynein: Divide(Int): Division by zero; returning zero");
                return 0;
            }
            return accumulator / value;
        }
    }

    /// <summary>
    /// <para>
    /// Integer remainder. Division by zero logs a warning and returns zero.
    /// </para>
    /// <para>
    /// 剰余(int のみ)。0除算は警告を出して0
    /// </para>
    /// </summary>
    [GraphNodeType("ModuloInt")]
    public sealed class ModuloIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value)
        {
            if (value == 0)
            {
                GraphHost.LogWarning("Dynein: Modulo: Division by zero; returning zero");
                return 0;
            }
            return accumulator % value;
        }
    }

    [GraphNodeType("AddFloat")]
    public sealed class AddFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value) => accumulator + value;
    }

    [GraphNodeType("SubtractFloat")]
    public sealed class SubtractFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value) => accumulator - value;
    }

    [GraphNodeType("MultiplyFloat")]
    public sealed class MultiplyFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value) => accumulator * value;
    }

    /// <summary>
    /// <para>
    /// Float division. Division by zero logs a warning and returns zero.
    /// </para>
    /// <para>
    /// 0除算は警告を出して0
    /// </para>
    /// </summary>
    [GraphNodeType("DivideFloat")]
    public sealed class DivideFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value)
        {
            if (value == 0f)
            {
                GraphHost.LogWarning("Dynein: Divide(Float): Division by zero; returning zero");
                return 0f;
            }
            return accumulator / value;
        }
    }

    [GraphNodeType("MinInt")]
    public sealed class MinIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value) => Math.Min(accumulator, value);
    }

    [GraphNodeType("MaxInt")]
    public sealed class MaxIntNode : IntFoldNode
    {
        protected override int Fold(int accumulator, int value) => Math.Max(accumulator, value);
    }

    [GraphNodeType("MinFloat")]
    public sealed class MinFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value) => Math.Min(accumulator, value);
    }

    [GraphNodeType("MaxFloat")]
    public sealed class MaxFloatNode : FloatFoldNode
    {
        protected override float Fold(float accumulator, float value) => Math.Max(accumulator, value);
    }

    /// <summary>
    /// <para>
    /// Clamps to inclusive bounds, swapping reversed bounds with a warning.
    /// </para>
    /// <para>
    /// 上下限を含む範囲に収める。逆転した上下限は警告して入れ替える。
    /// </para>
    /// </summary>
    [GraphNodeType("ClampInt")]
    public sealed class ClampIntNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            int value = GetInput("value", 0);
            int min = GetInput("min", 0);
            int max = GetInput("max", 1);
            if (min > max)
            {
                GraphHost.LogWarning("Dynein: Clamp(Int): min > max; swapped the bounds");
                (min, max) = (max, min);
            }
            SetOutput(0, value < min ? min : value > max ? max : value);
        }
    }

    /// <summary>
    /// <para>
    /// Clamps to inclusive bounds, propagating NaN and swapping reversed bounds with a warning.
    /// </para>
    /// <para>
    /// 上下限を含む範囲に収める。NaN は伝播させ、逆転した上下限は警告して入れ替える。
    /// </para>
    /// </summary>
    [GraphNodeType("ClampFloat")]
    public sealed class ClampFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            float value = GetInput("value", 0f);
            float min = GetInput("min", 0f);
            float max = GetInput("max", 1f);
            if (min > max)
            {
                GraphHost.LogWarning("Dynein: Clamp(Float): min > max; swapped the bounds");
                (min, max) = (max, min);
            }
            SetOutput(0, Math.Min(Math.Max(value, min), max));
        }
    }

    // ============================================================
    // 論理演算(データノード)
    // ============================================================

    /// <summary>
    /// <para>
    /// Returns true only if all inputs are true; zero inputs returns false.
    /// </para>
    /// <para>
    /// 全入力が true のときだけ true(入力0個は false)
    /// </para>
    /// </summary>
    [GraphNodeType("And")]
    public sealed class AndNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = count > 0;
            for (int i = 0; i < count; i++)
            {
                if (operands.Get(i, false)) continue;
                value = false;
                break;
            }
            SetOutput(0, value);
        }
    }

    /// <summary>
    /// <para>
    /// Returns true if any input is true.
    /// </para>
    /// <para>
    /// どれか1つでも true なら true
    /// </para>
    /// </summary>
    [GraphNodeType("Or")]
    public sealed class OrNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            bool value = false;
            var operands = GetInputs("operands");
            int count = operands.Count;
            for (int i = 0; i < count; i++)
            {
                if (!operands.Get(i, false)) continue;
                value = true;
                break;
            }
            SetOutput(0, value);
        }
    }

    [GraphNodeType("Not")]
    public sealed class NotNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, !GetInput("value", false));
    }

    // ============================================================
    // 比較(データノード)
    // 可変個入力をチェーン式に判定し、全ペアが成立したら true。
    // 例: Equal(a,b,c) = 全て同じ / Greater(a,b,c) = a>b>c (降順)
    // ============================================================

    public abstract class IntChainCompareNode : GraphDataNode
    {
        protected abstract bool Pair(int left, int right);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = true;
            int previous = operands.Get(0, 0);
            for (int i = 1; i < count; i++)
            {
                int current = operands.Get(i, 0);
                if (!Pair(previous, current))
                {
                    value = false;
                    break;
                }
                previous = current;
            }
            SetOutput(0, value);
        }
    }

    public abstract class FloatChainCompareNode : GraphDataNode
    {
        protected abstract bool Pair(float left, float right);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = true;
            float previous = operands.Get(0, 0f);
            for (int i = 1; i < count; i++)
            {
                float current = operands.Get(i, 0f);
                if (!Pair(previous, current))
                {
                    value = false;
                    break;
                }
                previous = current;
            }
            SetOutput(0, value);
        }
    }

    [GraphNodeType("EqualInt")]
    public sealed class EqualIntNode : IntChainCompareNode
    {
        protected override bool Pair(int left, int right) => left == right;
    }

    [GraphNodeType("GreaterInt")]
    public sealed class GreaterIntNode : IntChainCompareNode
    {
        protected override bool Pair(int left, int right) => left > right;
    }

    [GraphNodeType("GreaterOrEqualInt")]
    public sealed class GreaterOrEqualIntNode : IntChainCompareNode
    {
        protected override bool Pair(int left, int right) => left >= right;
    }

    [GraphNodeType("LessInt")]
    public sealed class LessIntNode : IntChainCompareNode
    {
        protected override bool Pair(int left, int right) => left < right;
    }

    [GraphNodeType("LessOrEqualInt")]
    public sealed class LessOrEqualIntNode : IntChainCompareNode
    {
        protected override bool Pair(int left, int right) => left <= right;
    }

    /// <summary>
    /// <para>
    /// Compares floats for exact equality.
    /// </para>
    /// <para>
    /// float の完全一致比較。
    /// </para>
    /// </summary>
    [GraphNodeType("EqualFloat")]
    public sealed class EqualFloatNode : FloatChainCompareNode
    {
        protected override bool Pair(float left, float right) => left == right;
    }

    [GraphNodeType("GreaterFloat")]
    public sealed class GreaterFloatNode : FloatChainCompareNode
    {
        protected override bool Pair(float left, float right) => left > right;
    }

    [GraphNodeType("GreaterOrEqualFloat")]
    public sealed class GreaterOrEqualFloatNode : FloatChainCompareNode
    {
        protected override bool Pair(float left, float right) => left >= right;
    }

    [GraphNodeType("LessFloat")]
    public sealed class LessFloatNode : FloatChainCompareNode
    {
        protected override bool Pair(float left, float right) => left < right;
    }

    [GraphNodeType("LessOrEqualFloat")]
    public sealed class LessOrEqualFloatNode : FloatChainCompareNode
    {
        protected override bool Pair(float left, float right) => left <= right;
    }

    [GraphNodeType("EqualBool")]
    public sealed class EqualBoolNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = true;
            bool previous = operands.Get(0, false);
            for (int i = 1; i < count; i++)
            {
                bool current = operands.Get(i, false);
                if (previous != current)
                {
                    value = false;
                    break;
                }
                previous = current;
            }
            SetOutput(0, value);
        }
    }

    /// <summary>
    /// <para>
    /// Compares adjacent object inputs using object.Equals; null equals null.
    /// </para>
    /// <para>
    /// オブジェクト・参照の一致(チェーン式・object.Equals 比較)。null 同士は一致扱い
    /// </para>
    /// </summary>
    [GraphNodeType("EqualObject")]
    public sealed class EqualObjectNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = true;
            object? previous = operands.Get<object?>(0, null);
            for (int i = 1; i < count; i++)
            {
                object? current = operands.Get<object?>(i, null);
                if (!Equals(previous, current))
                {
                    value = false;
                    break;
                }
                previous = current;
            }
            SetOutput(0, value);
        }
    }

    [GraphNodeType("EqualString")]
    public sealed class EqualStringNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            bool value = true;
            string previous = operands.Get(0, "");
            for (int i = 1; i < count; i++)
            {
                string current = operands.Get(i, "");
                if (!string.Equals(previous, current, StringComparison.Ordinal))
                {
                    value = false;
                    break;
                }
                previous = current;
            }
            SetOutput(0, value);
        }
    }

    // ============================================================
    // 型変換(データノード)
    // 型が違うポートは UI 上で直結できないため、これらを挟む。
    // 変換の実体は GetInput<T> が参照する GraphTypeSystem の登録変換
    // (数値化の失敗は 0、bool は "true"/"false" のみ)。
    // ============================================================

    [GraphNodeType("IntToFloat")]
    public sealed class IntToFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", 0f));
    }

    [GraphNodeType("FloatToInt")]
    public sealed class FloatToIntNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", 0));
    }

    /// <summary>
    /// <para>
    /// Formats an integer using optional minDigits (default 1), alwaysSign and grouping parameters.
    /// </para>
    /// <para>
    /// int → string。params(すべて省略可)で書式を指定する。省略時は既定変換と同じ結果になる - minDigits: 整数部の最小桁数(0 埋め。既定 1) - alwaysSign:
    /// 正の値に "+" を付ける - grouping: 3桁ごとに "," で区切る
    /// </para>
    /// </summary>
    [GraphNodeType("IntToString")]
    public sealed class IntToStringNode : GraphDataNode
    {
        public int minDigits = 1;
        public bool alwaysSign;
        public bool grouping;

        public override void Evaluate(GraphContext context)
            => SetOutput(0, GraphValue.FormatInt(GetInput("value", 0), minDigits, alwaysSign, grouping));
    }

    /// <summary>
    /// <para>
    /// Formats a float with fixed decimal places including trailing zeros. Optional decimals (default 2),
    /// alwaysSign and grouping parameters control formatting.
    /// </para>
    /// <para>
    /// float → string(小数固定・末尾の 0 は残す)。params(すべて省略可)で書式を指定する。 省略時は既定変換(小数2桁)と同じ結果になる - decimals: 小数桁数(既定 2)
    /// - alwaysSign: 正の値に "+" を付ける - grouping: 整数部を3桁ごとに "," で区切る
    /// </para>
    /// </summary>
    [GraphNodeType("FloatToString")]
    public sealed class FloatToStringNode : GraphDataNode
    {
        public int decimals = GraphValue.defaultFloatDecimals;
        public bool alwaysSign;
        public bool grouping;

        public override void Evaluate(GraphContext context)
            => SetOutput(0, GraphValue.FormatFloat(GetInput("value", 0f), decimals, alwaysSign, grouping));
    }

    [GraphNodeType("StringToInt")]
    public sealed class StringToIntNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", 0));
    }

    [GraphNodeType("StringToFloat")]
    public sealed class StringToFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", 0f));
    }

    [GraphNodeType("BoolToString")]
    public sealed class BoolToStringNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", ""));
    }

    [GraphNodeType("StringToBool")]
    public sealed class StringToBoolNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", false));
    }
}
