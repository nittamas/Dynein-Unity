#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Executes a compiled graph from its entry node, following returned execution port indices until the
    /// flow ends.
    /// </para>
    /// <para>
    /// コンパイル済み GraphDefinition を実行する。 エントリノードから始め、各ノードが返す出力ポート番号に従って遷移し、 遷移先がなくなったら Completed。
    /// </para>
    /// </summary>
    public static class GraphRunner
    {
        /// <summary>Starts a compiled graph and returns its execution handle.</summary>
        /// <param name="definition">Compiled graph definition.</param>
        /// <param name="context">Execution context for this run.</param>
        /// <param name="cancel">External cancellation token.</param>
        /// <param name="parent">Calling execution (Call, CallWith, Spawn or Race), or null for a host-started root.</param>
        public static GraphExecution Run(GraphDefinition definition, GraphContext context, CancellationToken cancel = default, GraphExecution? parent = null)
        {
            var execution = new GraphExecution(definition, context, cancel, parent);
            // 実行中フローのハンドル。CancelFlow(ブランチキャンセル)と子への親受け渡しに使う
            context.execution = execution;
            RunToEnd(execution).Forget();
            return execution;
        }

        /// <summary>
        /// 実行して task を完了させる。最初の待ちまでは Run の中で同期的に進むので、
        /// 実行中(GraphTrace の通知中など)に task を読んでも正しく待てるよう、完了は GraphExecution 側で管理する。
        /// 待機側の続きが GraphTrace.ended より先に動かないよう、完了は通知の後
        /// </summary>
        static async UniTaskVoid RunToEnd(GraphExecution execution)
        {
            try { execution.Finish(await RunAsync(execution)); }
            catch (Exception e) { execution.Fail(e); }
            finally { execution.ReleaseCancellation(); }
        }

        static async UniTask<GraphResult> RunAsync(GraphExecution execution)
        {
            var definition = execution.definition;
            var context = execution.context;
            var cancel = execution.token;
            var status = GraphStatus.Completed;
            GraphInstance? instance = null;
            void Fault(Exception e)
            {
                status = GraphStatus.Faulted;
                execution.exception ??= e;
                GraphHost.LogError($"Dynein: Graph \"{definition.name}\" stopped due to an exception");
                GraphHost.LogException(e);
            }
            try
            {
                context.BindVariables(definition);
                instance = new GraphInstance(definition, context);
                ApplyDefaults(definition, context);
                int current = definition.entryIndex;
                int steps = 0;
                GraphTrace.NotifyStarted(execution);
                cancel.ThrowIfCancellationRequested();
                // Set モードの On Enter は呼び出しのたびに評価する。
                foreach (var variable in definition.variables)
                    if (variable.init is { } init) context.SetVariable(variable.name, init.Resolve(instance));
                while (current >= 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    execution.currentNodeIndex = current;
                    GraphTrace.NotifyNodeEntered(execution);
                    // エントリと実行遷移先はコンパイル時にフローノードであることを検証済み
                    var node = (GraphNode)instance.nodes[current];
                    int port = await node.ExecuteAsync(context, cancel);
                    current = definition.NextIndex(current, port);

                    // 同期ノードだけのループ(サイクル)でフレームを専有しないための保険
                    if ((++steps & 63) == 0) await GraphHost.scheduler.Yield(cancel);
                }
            }
            catch (OperationCanceledException)
            {
                status = GraphStatus.Cancelled;
            }
            catch (Exception e)
            {
                Fault(e);
            }
            finally
            {
                try { await execution.DrainOperations(); }
                catch (Exception e) { Fault(e); }
                // キャンセル済みでも実行する。1変数の終了処理が失敗しても残りは試す。
                if (instance != null)
                    foreach (var variable in definition.variables)
                    {
                        if (variable.exit is not { } exit) continue;
                        try { context.SetVariable(variable.name, exit.Resolve(instance)); }
                        catch (Exception e) { Fault(e); }
                    }
                execution.status = cancel.IsCancellationRequested && status == GraphStatus.Completed
                    ? GraphStatus.Cancelled : status;
                // どの終了理由でも必ず通知する(ログ出力が失敗しても観測側の状態を壊さない)
                execution.currentNodeIndex = -1;
                GraphTrace.NotifyEnded(execution);
            }
            return new GraphResult(execution.status, execution.exception);
        }

        /// <summary>
        /// Blackboard の既定値は未設定の変数にだけ適用する。
        /// ルートとサブグラフの生成で共通化し、自動 New の循環は拒否する。
        /// </summary>
        internal static void ApplyDefaults(GraphDefinition definition, GraphContext context, HashSet<object>? path = null)
        {
            object key = (object?)definition.sourceAsset ?? definition;
            if (path != null && !path.Add(key))
                throw new GraphFormatException($"Dynein: Automatic member instantiation in graph \"{definition.name}\" is circular");

            foreach (var variable in definition.variables)
            {
                if (context.HasVariable(variable.name)) continue;
                context.SetVariable(variable.name, ResolveDefault(variable));
            }
            path?.Remove(key);

            object? ResolveDefault(in GraphDefinition.VariableDefault variable)
            {
                if (variable.binding == GraphVariableBinding.None) return variable.value;
                if (!GraphTypeResolution.TryResolve(definition, context, variable.value, out var graph))
                {
                    GraphHost.LogWarning($"Dynein: Graph \"{definition.name}\", variable \"{variable.name}\": Cannot resolve graph type \"{variable.value}\" (check imports or the host's graphTypes)");
                    return null;
                }
                if (variable.binding == GraphVariableBinding.GraphType) return graph;

                // 自動 New が必要な場合だけ、ルートから現在の定義までの経路を保持する。
                path ??= new HashSet<object> { key };
                return new GraphObject(graph, context, path);
            }
        }
    }
}
