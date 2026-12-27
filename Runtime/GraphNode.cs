#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Base for all runtime nodes. Each execution creates separate node instances, so fields may hold
    /// execution state. Public fields receive params; GetInput methods resolve inputs. GetInput&lt;T&gt;
    /// tries registered conversions and returns the specified default on failure.
    /// </para>
    /// <para>
    /// 全ノード共通の基底。データ入力の読み出しと出力の書き込み機構を持つ。 GraphInstance から実行ごとにインスタンス化されるため、フィールドに実行状態を持ってよい。
    /// パラメータ(params)は public フィールドに注入され、データ入力(inputs)は GetInput 系で読む。  GetInput&lt;T&gt; は解決した値が T でなければ
    /// GraphTypeSystem の登録変換を試し、 変換できなければ既定値を返す。
    /// </para>
    /// </summary>
    public abstract class GraphNodeCore
    {
        /// <summary>Reads a single input; returns defaultValue when absent or unresolved to T.</summary>
        [return: NotNullIfNotNull(nameof(defaultValue))]
        protected T? GetInput<T>(string name, T? defaultValue = default)
        {
            var source = inputs.GetSingle(name);
            if (source == null) return defaultValue;
            return ConvertResolved(source.Resolve(instance), defaultValue);
        }

        /// <summary>Reads a single input without converting the resolved value.</summary>
        protected object? GetInputRaw(string name) => inputs.GetSingle(name)?.Resolve(instance);

        /// <summary>
        /// <para>
        /// Whether a single input is defined, distinguishing an absent input from an input that resolves to
        /// null.
        /// </para>
        /// <para>
        /// 単一入力の定義があるか。未設定と、解決した値が null の入力を区別する。
        /// </para>
        /// </summary>
        protected bool HasInput(string name) => inputs.GetSingle(name) != null;

        /// <summary>Number of elements in a variadic input.</summary>
        protected int GetInputCount(string name) => inputs.GetArray(name)?.Length ?? 0;

        /// <summary>Reads one element of a variadic input, with the supplied fallback.</summary>
        [return: NotNullIfNotNull(nameof(defaultValue))]
        protected T? GetInputElement<T>(string name, int index, T? defaultValue = default)
            => GetInputs(name).Get(index, defaultValue);

        /// <summary>Looks up a variadic input once. Each Get still evaluates its source on demand.</summary>
        protected InputElements GetInputs(string name) => new(this, inputs.GetArray(name));

        /// <summary>Read-only view of a variadic input for this node instance.</summary>
        protected readonly struct InputElements
        {
            readonly GraphNodeCore node;
            readonly InputSource[]? sources;

            internal InputElements(GraphNodeCore node, InputSource[]? sources)
            {
                this.node = node;
                this.sources = sources;
            }

            public int Count => sources?.Length ?? 0;

            [return: NotNullIfNotNull(nameof(defaultValue))]
            public T? Get<T>(int index, T? defaultValue = default)
            {
                if (sources == null || index < 0 || index >= sources.Length) return defaultValue;
                return node.ConvertResolved(sources[index].Resolve(node.instance), defaultValue);
            }
        }

        /// <summary>Writes the value of an output port for downstream nodes.</summary>
        protected void SetOutput(int port, object? value)
        {
            if (port == 0)
            {
                firstOutput = value;
                return;
            }
            if (outputs == null || port > outputs.Length) Array.Resize(ref outputs, port);
            outputs[port - 1] = value;
        }

        T ConvertResolved<T>(object? raw, T defaultValue)
        {
            if (raw is T t) return t;
            if (instance.context.types.TryConvert(raw, typeof(T), out var converted) && converted is T ct) return ct;
            return defaultValue;
        }

        internal object? GetOutputValue(int port)
            => port == 0 ? firstOutput
                : outputs != null && port > 0 && port <= outputs.Length ? outputs[port - 1] : null;

        /// <summary>Logs a warning at most once per node instance.</summary>
        protected void WarnOnce(string message)
        {
            if (warned) return;
            warned = true;
            GraphHost.LogWarning(message);
        }

        /// <summary>Graph definition containing this node.</summary>
        protected GraphDefinition definition => instance.definition;

        internal GraphInstance instance = default!;
        internal CompiledInputs inputs = CompiledInputs.empty;
        object? firstOutput;
        object?[]? outputs;
        bool warned;
    }

    /// <summary>
    /// <para>
    /// Base for flow nodes, which have execution ports. Wrap side effects in try/finally so cancellation
    /// cleans them up; cancellation may occur during any await.
    /// </para>
    /// <para>
    /// フローノード(実行ピンを持つ)の基底。  実装規約: - 副作用を起こすノードは、キャンセル時に副作用を畳む処理を try/finally で書くこと。   キャンセルはどの await
    /// 中にも飛んでくる前提で実装する。
    /// </para>
    /// </summary>
    public abstract class GraphNode : GraphNodeCore
    {
        /// <summary>Return this port index to end the graph normally; an unconnected output also ends it.</summary>
        public const int endPort = -1;

        /// <summary>
        /// <para>
        /// Executes the node and returns the next execution output port index. May span frames; propagate
        /// OperationCanceledException on cancellation.
        /// </para>
        /// <para>
        /// ノードを実行し、進む実行出力ポート番号を返す。 フレームをまたいでよい。キャンセルされた場合は OperationCanceledException を伝播させること。
        /// </para>
        /// </summary>
        public abstract UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel);
    }

    /// <summary>
    /// <para>
    /// Base for data nodes. Each downstream read evaluates the node anew, without caching. Implement
    /// Evaluate synchronously and without side effects; write results with SetOutput.
    /// </para>
    /// <para>
    /// データノード(実行ピンなし・純粋関数)の基底。 フローノードが入力を読んだ瞬間に pull 評価される(毎回再評価・キャッシュなし)。 同期・副作用なしで実装すること。Evaluate 内で
    /// SetOutput に結果を書く。
    /// </para>
    /// </summary>
    public abstract class GraphDataNode : GraphNodeCore
    {
        public abstract void Evaluate(GraphContext context);
    }

    /// <summary>
    /// <para>
    /// Declares the runtime type name for a node. NodeRegistry.RegisterAssembly collects these attributes;
    /// the name matches type in the runtime format.
    /// </para>
    /// <para>
    /// ノードのランタイム型名を宣言する。NodeRegistry.RegisterAssembly が収集する。 この名前がランタイムフォーマットの "type" と対応する。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class GraphNodeTypeAttribute : Attribute
    {
        public string name { get; }
        public GraphNodeTypeAttribute(string name) => this.name = name;
    }
}
