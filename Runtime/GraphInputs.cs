#nullable enable

using System.Collections.Generic;

namespace Dynein
{
    /// <summary>
    /// ノード入力の解決元(コンパイル済み・イミュータブル・全実行インスタンスで共有)。
    /// 3形態: リテラル(const) / 変数参照(var) / 他ノードの出力(node+port)
    /// </summary>
    internal abstract class InputSource
    {
        public abstract object? Resolve(GraphInstance instance);
    }

    sealed class ConstSource : InputSource
    {
        public ConstSource(object? value) => this.value = value;
        public override object? Resolve(GraphInstance instance) => value;
        readonly object? value;
    }

    sealed class VariableSource : InputSource
    {
        public VariableSource(string name) => this.name = name;
        public override object? Resolve(GraphInstance instance)
            => instance.context.TryGetRawVariable(name, out var value) ? value : null;
        readonly string name;
    }

    sealed class NodeOutputSource : InputSource
    {
        public NodeOutputSource(int nodeIndex, int port)
        {
            this.nodeIndex = nodeIndex;
            this.port = port;
        }

        public override object? Resolve(GraphInstance instance) => instance.EvaluateOutput(nodeIndex, port);

        public readonly int nodeIndex;
        public readonly int port;
    }

    /// <summary>ノード1個分の入力バインディング(名前 → 解決元)。可変個入力は配列で持つ</summary>
    internal sealed class CompiledInputs
    {
        public static readonly CompiledInputs empty = new();

        public void SetSingle(string name, InputSource source)
        {
            singles ??= new Dictionary<string, InputSource>();
            singles[name] = source;
        }

        public void SetArray(string name, InputSource[] sources)
        {
            arrays ??= new Dictionary<string, InputSource[]>();
            arrays[name] = sources;
        }

        public InputSource? GetSingle(string name)
            => singles != null && singles.TryGetValue(name, out var s) ? s : null;

        public InputSource[]? GetArray(string name)
            => arrays != null && arrays.TryGetValue(name, out var a) ? a : null;

        /// <summary>全解決元を列挙する(サイクル検出用)</summary>
        public IEnumerable<InputSource> All()
        {
            if (singles != null)
            {
                foreach (var s in singles.Values) yield return s;
            }
            if (arrays != null)
            {
                foreach (var array in arrays.Values)
                {
                    foreach (var s in array) yield return s;
                }
            }
        }

        Dictionary<string, InputSource>? singles;
        Dictionary<string, InputSource[]>? arrays;
    }
}
