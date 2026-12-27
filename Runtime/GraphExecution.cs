#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    public enum GraphStatus
    {
        Running,
        /// <summary>Reached an unconnected execution output or the end port normally.</summary>
        Completed,
        /// <summary>Stopped by Stop() or an external cancellation token.</summary>
        Cancelled,
        /// <summary>Stopped because a node threw an exception.</summary>
        Faulted,
    }

    public readonly struct GraphResult
    {
        public readonly GraphStatus status;
        public readonly Exception? exception;

        internal GraphResult(GraphStatus status, Exception? exception)
        {
            this.status = status;
            this.exception = exception;
        }
    }

    /// <summary>
    /// <para>
    /// Handle returned by GraphRunner.Run. Await task or inspect status to observe completion.
    /// </para>
    /// <para>
    /// GraphRunner.Run が返す実行ハンドル。task を await するか、status を参照して完了を確認する。
    /// </para>
    /// </summary>
    public sealed class GraphExecution
    {
        internal GraphExecution(GraphDefinition definition, GraphContext context, CancellationToken cancel, GraphExecution? parent)
        {
            this.definition = definition;
            this.context = context;
            this.parent = parent;
            cancellation = cancel.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancel)
                : new CancellationTokenSource();
            if (parent != null && parent.isRunning && cancel == parent.token)
            {
                cancellationParent = parent;
                parent.RetainCancellation();
            }
        }

        public GraphStatus status { get; internal set; } = GraphStatus.Running;
        public Exception? exception { get; internal set; }
        public bool isRunning => status == GraphStatus.Running;
        public string graphName => definition.name;

        /// <summary>Graph definition of this execution.</summary>
        public GraphDefinition definition { get; }

        /// <summary>Context of this execution (a GraphObject for a subgraph).</summary>
        public GraphContext context { get; }

        /// <summary>Index of the current node, or -1 after execution.</summary>
        public int currentNodeIndex { get; internal set; } = -1;

        /// <summary>Parent execution that called or spawned this graph; null for a host-started root.</summary>
        public GraphExecution? parent { get; }

        /// <summary>
        /// <para>
        /// Awaitable completion of the entire run; supports multiple awaiters. Errors are represented in
        /// GraphResult instead of thrown.
        /// </para>
        /// <para>
        /// 実行全体を表すタスク。複数回 await 可。例外は投げず GraphResult に畳まれる
        /// </para>
        /// </summary>
        public UniTask<GraphResult> task => outcome is { } result
            ? UniTask.FromResult(result)
            : (completion ??= new()).Task;

        // 完了ソースは、終了前に task が読まれたときだけ作る(await しない実行・同期完了でのアロケーションを避ける)
        GraphResult? outcome;
        UniTaskCompletionSource<GraphResult>? completion;

        internal void Finish(GraphResult result)
        {
            outcome = result;
            completion?.TrySetResult(result);
        }

        /// <summary>GraphResult に畳めなかった例外(ホストのログ出力の失敗など)。待機側を待たせ続けないために渡す</summary>
        internal void Fail(Exception e) => (completion ??= new()).TrySetException(e);

        /// <summary>
        /// <para>
        /// Requests cancellation from outside the graph; nodes must finish their cleanup before stopping.
        /// </para>
        /// <para>
        /// 外部からの停止(ハードキャンセル)。ノードは try/finally で後始末してから止まる
        /// </para>
        /// </summary>
        public void Stop()
        {
            if (isRunning) cancellation.Cancel();
        }

        // A completed Call can still have live Spawn descendants. Keep only the cancellation
        // chain alive until the last user finishes, independently of graph completion.
        readonly GraphExecution? cancellationParent;
        int cancellationUsers = 1;

        internal void RetainCancellation() => Interlocked.Increment(ref cancellationUsers);

        internal void ReleaseCancellation()
        {
            for (GraphExecution? current = this; current != null; current = current.cancellationParent)
            {
                if (Interlocked.Decrement(ref current.cancellationUsers) != 0) break;
                current.cancellation.Dispose();
            }
        }

        readonly CancellationTokenSource cancellation;
        HashSet<GraphOperation>? operations;

        internal CancellationToken token => cancellation.Token;
        internal bool closing { get; private set; }

        internal void Track(GraphOperation operation) => (operations ??= new()).Add(operation);
        internal void Untrack(GraphOperation operation) => operations!.Remove(operation);

        internal async UniTask DrainOperations()
        {
            closing = true;
            if (operations == null || operations.Count == 0) return;
            // Stop で同期完了すると登録が解除されるので、列挙前にコピーする。
            var pending = new List<GraphOperation>(operations);
            foreach (var operation in pending) operation.Stop();
            foreach (var operation in pending) await operation.task;
        }
    }

    /// <summary>
    /// <para>
    /// Handle for an asynchronous operation started by a Flow Set, independent of GraphObject. task
    /// supports multiple awaiters and reports exceptions through GraphResult. The starting graph cancels
    /// and awaits outstanding operations when it exits; the handle retains its state and result.
    /// </para>
    /// <para>
    /// 用途セットが開始した非同期処理1回のハンドル。GraphObject とは独立した値。 task は複数の待機者に対応し、例外は GraphResult に保持する。
    /// 開始元グラフの終了時には停止・後始末を待つ。完了後も状態と結果は保持する。
    /// </para>
    /// </summary>
    public class GraphOperation
    {
        readonly UniTaskCompletionSource<GraphResult> completion = new();
        readonly CancellationTokenSource cancellation;
        internal GraphOperation(CancellationToken cancel)
            => cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancel);

        public GraphStatus status { get; private set; } = GraphStatus.Running;
        public Exception? exception { get; private set; }
        public bool isRunning => status == GraphStatus.Running;
        public UniTask<GraphResult> task => completion.Task;

        /// <summary>
        /// <para>
        /// Requests cancellation on the main thread. Await task or Join to wait for cleanup.
        /// </para>
        /// <para>
        /// メインスレッドから停止要求。後始末の完了は task または Join で待つ。
        /// </para>
        /// </summary>
        public void Stop()
        {
            if (!isRunning) return;
            try { cancellation.Cancel(); }
            catch (Exception e) { GraphHost.LogException(e); }
        }

        internal async UniTask Run(Func<CancellationToken, UniTask> action, GraphExecution owner, GraphRaceScope? scope)
        {
            owner.Track(this);
            scope?.Enter();
            try
            {
                cancellation.Token.ThrowIfCancellationRequested();
                await action(cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                status = GraphStatus.Completed;
            }
            catch (OperationCanceledException) { status = GraphStatus.Cancelled; }
            catch (Exception e)
            {
                status = GraphStatus.Faulted;
                exception = e;
                GraphHost.LogException(e);
            }
            finally
            {
                cancellation.Dispose();
                owner.Untrack(this);
                scope?.Exit();
                completion.TrySetResult(new GraphResult(status, exception));
            }
        }
    }

    /// <summary>
    /// <para>
    /// An operation handle with a result valid when its status is Completed.
    /// </para>
    /// <para>
    /// 結果付きの実行ハンドル。result は Completed のときに有効。
    /// </para>
    /// </summary>
    public sealed class GraphOperation<T> : GraphOperation
    {
        internal GraphOperation(CancellationToken cancel) : base(cancel) { }
        public T result { get; internal set; } = default!;
    }
}
