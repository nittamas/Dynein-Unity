#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Resolves reference slots supplied by the host, such as scene objects, assets or runtime context.
    /// </para>
    /// <para>
    /// 参照スロットの解決先。ホスト(コンポーネント等)が実装し、 シーン参照・アセット参照・実行時コンテキストの注入をノードへ提供する。
    /// </para>
    /// </summary>
    public interface IGraphBindings
    {
        bool TryResolve(string name, out object? value);
    }

    /// <summary>
    /// <para>
    /// Execution context holding Blackboard variables and host bindings. Executions sharing a graph
    /// definition still have separate context and node state.
    /// </para>
    /// <para>
    /// グラフ1実行分の実行時コンテキスト。 変数(ブラックボード)と、ホストが提供する参照解決(bindings)を持つ。 同じ GraphDefinition
    /// を複数実行しても、状態はこのコンテキストとノードインスタンス側に分離される。
    /// </para>
    /// </summary>
    public class GraphContext
    {
        /// <summary>Owner of the execution, typically a GraphComponentBase subclass or a Flow Set-specific object.</summary>
        public object? owner { get; set; }

        /// <summary>Optional resolver for reference slots.</summary>
        public IGraphBindings? bindings { get; set; }

        /// <summary>Optional host resolver for graph type names used by New, Call and GraphType.</summary>
        public IGraphTypeResolver? graphTypes { get; set; }

        /// <summary>
        /// <para>
        /// Development mode that warns about writes to undeclared variables and members, without rejecting the
        /// writes. It is inherited by called or spawned subgraphs.
        /// </para>
        /// <para>
        /// strict 変数モード(開発用)。true のとき、宣言されていない(= 実行開始時に存在しない) 変数・メンバへの Set / SetMember / CallWith
        /// 引数注入を警告する(書き込み自体は行う)。 Call / Spawn で呼び先インスタンスへ引き継がれる
        /// </para>
        /// </summary>
        public bool strictVariables { get; set; }

        /// <summary>Handle of the execution currently using this context; assigned by GraphRunner.</summary>
        public GraphExecution? execution { get; internal set; }

        internal GraphRaceScope? raceScope;

        /// <summary>
        /// <para>
        /// Starts an asynchronous operation immediately. Read node inputs before starting, respect the supplied
        /// cancellation token, and clean up in finally. Start, stop and resume on Unity's main thread. The
        /// parent graph cancels and awaits unfinished operations on exit.
        /// </para>
        /// <para>
        /// 非同期処理を直ちに開始する。用途セットの開始ノードは戻り値を出力する。 処理は渡されたトークンを尊重し、finally で後始末すること。 グラフ終了時に未完了の処理をキャンセルし、後始末まで待つ。
        /// 開始・停止・処理の継続は Unity メインスレッドで行うこと。 ノードの入力は開始前に読み取り、処理中に再評価しないこと。
        /// </para>
        /// </summary>
        public GraphOperation StartOperation(Func<CancellationToken, UniTask> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var owner = OperationOwner();
            var operation = new GraphOperation(owner.token);
            operation.Run(action, owner, raceScope).Forget();
            return operation;
        }

        /// <summary>
        /// <para>
        /// Starts an operation with a result retained in the returned handle after completion. The same
        /// cancellation and threading contract applies.
        /// </para>
        /// <para>
        /// 結果付き処理を開始する。結果は完了後のハンドルに保持される。
        /// </para>
        /// </summary>
        public GraphOperation<T> StartOperation<T>(Func<CancellationToken, UniTask<T>> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var owner = OperationOwner();
            var operation = new GraphOperation<T>(owner.token);
            operation.Run(async cancel => { operation.result = await action(cancel); }, owner, raceScope).Forget();
            return operation;
        }

        GraphExecution OperationOwner()
        {
            var owner = execution;
            if (owner == null || !owner.isRunning || owner.closing)
                throw new InvalidOperationException("Dynein: StartOperation requires a running graph that is not closing.");
            return owner;
        }

        /// <summary>Type system used for names and conversion; GraphRunner sets it from the compiled definition.</summary>
        public GraphTypeSystem types { get; set; } = GraphTypeSystem.Default;

        public void SetVariable(string name, object? value)
        {
            if (variableTypes == null || !variableTypes.TryGetValue(name, out var type)
                || !types.TryGetAssignment(type, out var handler))
            {
                variables[name] = value;
                return;
            }

            variables.TryGetValue(name, out var previous);
            // 通知する型で安全に旧値・新値を渡せるよう、登録済みの変換を利用する。
            object? Typed(object? raw)
            {
                if (raw == null || type.IsInstanceOfType(raw)) return raw;
                if (types.TryConvert(raw, type, out var converted)) return converted;
                throw new InvalidOperationException($"Dynein: Cannot convert variable \"{name}\" to {type.Name}");
            }
            previous = Typed(previous);
            value = Typed(value);
            variables[name] = value;
            if (ReferenceEquals(previous, value) || (type.IsValueType && Equals(previous, value))) return;
            handler(this, name, previous, value);
        }

        internal void BindVariables(GraphDefinition definition)
        {
            types = definition.types;
            variableTypes = definition.variableTypes;
        }

        public bool HasVariable(string name) => variables.ContainsKey(name);

        /// <summary>Reads a variable without converting its stored value.</summary>
        public bool TryGetRawVariable(string name, out object? value) => variables.TryGetValue(name, out value);

        /// <summary>Reads a variable, using a registered conversion when the stored type differs.</summary>
        public bool TryGetVariable<T>(string name, [MaybeNullWhen(false)] out T value)
        {
            if (variables.TryGetValue(name, out var v))
            {
                if (v is T t)
                {
                    value = t;
                    return true;
                }
                if (types.TryConvert(v, typeof(T), out var converted) && converted is T ct)
                {
                    value = ct;
                    return true;
                }
            }
            value = default;
            return false;
        }

        [return: NotNullIfNotNull(nameof(defaultValue))]
        public T? GetVariable<T>(string name, T? defaultValue = default)
            => TryGetVariable<T>(name, out var v) ? v : defaultValue;

        public bool TryResolveBinding<T>(string name, [MaybeNullWhen(false)] out T value)
        {
            if (bindings != null && bindings.TryResolve(name, out var v) && v is T t)
            {
                value = t;
                return true;
            }
            value = default;
            return false;
        }

        readonly Dictionary<string, object?> variables = new();
        IReadOnlyDictionary<string, Type>? variableTypes;
    }
}
