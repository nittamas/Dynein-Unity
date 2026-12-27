#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    // ============================================================
    // オブジェクトモデルノード
    // サブグラフを「型(メンバ宣言 + 実行フロー1つ)」として扱う。
    // 型 = GraphDefinition / インスタンス = GraphObject(メンバ = コンテキスト変数)。
    // 型名の解決は context.graphTypes(ホストが設定する IGraphTypeResolver)。
    // C# オブジェクトも IGraphCallable 実装か GraphTypeSystem.RegisterInvoker で
    // 呼び出し対象(Call / CallWith / Spawn)になる。
    // 実行時の不備(未解決・null・メンバなし)はすべて「警告して続行」
    // (警告はノードインスタンスごとに1回。静的な検証はエクスポート時に行う)。
    // ============================================================

    // Counts Call/Spawn descendants even after their immediate parent has completed.
    // Nested Race scopes contribute to their outer scope as well.
    sealed class GraphRaceScope
    {
        readonly GraphRaceScope? parent;
        int active;
        public GraphRaceScope(GraphRaceScope? parent) => this.parent = parent;
        public void Enter() { Interlocked.Increment(ref active); parent?.Enter(); }
        public void Exit() { Interlocked.Decrement(ref active); parent?.Exit(); }
        public bool IsActive => Volatile.Read(ref active) != 0;
    }

    /// <summary>
    /// <para>Runs children concurrently, selects the first observed termination, and cancels and drains the remaining work.</para>
    /// <para>子処理を並行実行し、最初に観測された終了を選ぶ。残りの処理をキャンセルし、後始末を待ってから進む。</para>
    /// </summary>
    [GraphNodeType("Race")]
    public sealed class RaceNode : GraphNode
    {
        public int count = 2;

        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            SetOutput(0, null);
            cancel.ThrowIfCancellationRequested();
            if (count < 2 || count > 16)
            {
                WarnOnce("Dynein: Race: count must be 2..16");
                return -1;
            }
            var children = new CallSupport.Resolved[count];
            var operations = new GraphOperation?[count];
            // Validate before starting graphs. Graph instances must be idle;
            // operation handles already identify one particular execution.
            for (int i = 0; i < count; i++)
            {
                var raw = GetInputRaw(CallSupport.targetNames[i]);
                if (raw is GraphOperation operation)
                {
                    for (int j = 0; j < i; j++)
                        if (ReferenceEquals(operations[j], operation))
                        {
                            WarnOnce("Dynein: Race: duplicate operation");
                            return -1;
                        }
                    operations[i] = operation;
                    continue;
                }
                if (!CallSupport.TryResolve(definition, context, raw, out children[i]) ||
                    children[i].instance is not { running: false })
                {
                    WarnOnce($"Dynein: Race: target{i} must resolve to an idle graph instance");
                    return -1;
                }
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(children[j].instance, children[i].instance))
                    {
                        WarnOnce("Dynein: Race: duplicate instance");
                        return -1;
                    }
            }

            var scope = new GraphRaceScope(context.raceScope);
            var caller = new GraphContext
            {
                owner = context.owner, bindings = context.bindings, graphTypes = context.graphTypes,
                strictVariables = context.strictVariables, types = context.types, raceScope = scope,
                execution = context.execution // 子の GraphExecution.parent になる
            };
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var tasks = new UniTask[count];
            int started = 0;
            int winner = -1;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (operations[i] is GraphOperation operation)
                    {
                        tasks[i] = WaitOperation(operation);
                        started++;
                        continue;
                    }
                    // A preceding child could have started another target through a shared member.
                    if (children[i].instance!.running)
                    {
                        WarnOnce($"Dynein: Race: target{i} became busy during startup");
                        return -1;
                    }
                    tasks[i] = CallSupport.Execute(children[i], caller, lifetime.Token);
                    started++;
                }
                while (winner < 0)
                {
                    // One deterministic observation per frame; ties at this boundary use input order.
                    await GraphHost.scheduler.EndOfFrame(cancel);
                    for (int i = 0; i < started; i++)
                        if (tasks[i].Status != UniTaskStatus.Pending) { winner = i; break; }
                }
            }
            finally
            {
                // Includes descendants spawned by the winner, whose own graph may already have ended.
                try
                {
                    lifetime.Cancel();
                }
                finally
                {
                    // Already-started handles belong to their original graph, but Race
                    // owns cancellation of its participants until all cleanup has finished.
                    for (int i = 0; i < started; i++) operations[i]?.Stop();
                    // Await participants directly so cleanup can resume without an extra Update.
                    for (int i = 0; i < started; i++)
                    {
                        // Consume even completed tasks so UniTask can return their runners to the pool.
                        try { await tasks[i]; }
                        catch (OperationCanceledException) { }
                    }
                    // Spawned descendants can outlive their parents, even when our caller is cancelled.
                    while (scope.IsActive) await GraphHost.scheduler.Yield(CancellationToken.None);
                }
            }
            cancel.ThrowIfCancellationRequested();
            SetOutput(0, (object?)operations[winner] ?? children[winner].instance);
            return winner;
        }

        static async UniTask WaitOperation(GraphOperation operation) => await operation.task;
    }

    static class GraphTypeResolution
    {
        /// <summary>
        /// グラフ型を解決する。受け付ける値:
        /// - GraphDefinition: そのまま
        /// - GraphObject: そのインスタンスの型(definition)
        /// - GraphRuntimeAsset: 呼び出し元と同じレジストリでコンパイル(失敗は解決失敗。詳細はそのアセットの実行時に出る)
        /// - string: 型名。呼び出し元定義の imports → context.graphTypes(ホスト提供)の順で解決
        /// </summary>
        public static bool TryResolve(GraphDefinition caller, GraphContext context, object? raw, [NotNullWhen(true)] out GraphDefinition? result)
        {
            switch (raw)
            {
                case GraphDefinition d:
                    result = d;
                    return true;
                case GraphObject graphObject:
                    result = graphObject.definition;
                    return true;
                case GraphRuntimeAsset asset:
                    try
                    {
                        result = GraphDefinitionCache.Get(asset, caller.registry);
                        return true;
                    }
                    catch (GraphFormatException)
                    {
                        result = null;
                        return false;
                    }
                case string name:
                    if (caller.imports != null && caller.imports.TryResolve(name, out result)) return true;
                    if (context.graphTypes != null && context.graphTypes.TryResolve(name, out result)) return true;
                    break;
            }
            result = null;
            return false;
        }
    }

    /// <summary>Call / CallWith / Spawn の共通処理(対象解決と実行)</summary>
    static class CallSupport
    {
        internal static readonly string[] targetNames =
        {
            "target0", "target1", "target2", "target3", "target4", "target5", "target6", "target7",
            "target8", "target9", "target10", "target11", "target12", "target13", "target14", "target15"
        };

        public struct Resolved
        {
            /// <summary>サブグラフインスタンス(グラフ呼びのとき)</summary>
            public GraphObject? instance;

            /// <summary>C# 呼び出し(IGraphCallable / RegisterInvoker のとき)</summary>
            public Func<object, GraphContext, CancellationToken, UniTask>? callable;

            /// <summary>instance 出力・引数注入の対象(インスタンスまたは C# オブジェクト)</summary>
            public object? target;
        }

        /// <summary>
        /// 呼び出し対象を解決する。優先順:
        /// GraphObject → IGraphCallable → RegisterInvoker 登録型 → グラフ型(GraphDefinition / 型名文字列)
        /// </summary>
        public static bool TryResolve(GraphDefinition caller, GraphContext context, object? raw, out Resolved resolved)
        {
            resolved = default;
            switch (raw)
            {
                case GraphObject graphObject:
                    resolved.instance = graphObject;
                    resolved.target = graphObject;
                    return true;
                case IGraphCallable:
                    resolved.callable = static (target, ctx, ct) => ((IGraphCallable)target).ExecuteAsync(ctx, ct);
                    resolved.target = raw;
                    return true;
            }
            if (raw != null && raw is not string && context.types.TryGetInvoker(raw.GetType(), out var invoker))
            {
                resolved.callable = invoker;
                resolved.target = raw;
                return true;
            }
            if (GraphTypeResolution.TryResolve(caller, context, raw, out var resolvedType))
            {
                resolved.instance = new GraphObject(resolvedType, context);
                resolved.target = resolved.instance;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 解決済み対象を実行する(再入チェックは呼び出し側で済ませておくこと)。
        /// - インスタンス: 実行環境(owner / bindings / graphTypes / strictVariables)を呼び出し元から引き継いで実行。
        ///   Faulted は GraphRunner がログして戻るので、そのまま続行になる
        /// - C# 呼び出し: 呼び出し元コンテキストをそのまま渡す。例外はログして続行(グラフ呼びの Faulted と同じ規約)
        /// </summary>
        public static async UniTask Execute(Resolved resolved, GraphContext context, CancellationToken cancel)
        {
            var scope = context.raceScope;
            scope?.Enter();
            try { await ExecuteCore(resolved, context, cancel); }
            finally { scope?.Exit(); }
        }

        static async UniTask ExecuteCore(Resolved resolved, GraphContext context, CancellationToken cancel)
        {
            if (resolved.instance != null)
            {
                var instance = resolved.instance;
                instance.InheritEnvironment(context);
                instance.raceScope = context.raceScope;

                instance.running = true;
                // parent には呼び出し元コンテキストの実行を渡す(GraphTrace で親子関係をたどるため)。
                // instance.execution は GraphRunner が設定する
                var execution = GraphRunner.Run(instance.definition, instance, cancel, parent: context.execution);
                try
                {
                    // task は例外を投げない(終了理由は GraphResult に畳まれる)。
                    // 呼び先だけの Cancelled(ブランチキャンセル)ではここを抜けて呼び出し元は続行し、
                    // ホストキャンセルは呼び出し側ノードの cancel(ホスト系統のトークン)で伝播する
                    await execution.task;
                }
                finally
                {
                    instance.execution = null;
                    instance.running = false;
                }
            }
            else if (resolved.callable != null)
            {
                try
                {
                    await resolved.callable(resolved.target!, context, cancel);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    GraphHost.LogError($"Dynein: C# call ({resolved.target?.GetType().Name}) stopped due to an exception");
                    GraphHost.LogException(e);
                }
            }
        }
    }

    /// <summary>メンバ書き込みの共通処理(SetMember / CallWith の引数注入)。警告文は呼び出し側が結果に応じて出す</summary>
    static class MemberWrite
    {
        public enum Result
        {
            Ok,
            /// <summary>書き込んだが、strict モードで未宣言メンバだった</summary>
            OkUndeclared,
            NullTarget,
            StructTarget,
            NotFound,
        }

        public static Result Write(GraphContext context, object? target, string member, object? value)
        {
            switch (target)
            {
                case null:
                    return Result.NullTarget;
                case IGraphObject graphObject:
                    bool undeclared = context.strictVariables
                        && graphObject is GraphContext memberContext && !memberContext.HasVariable(member);
                    graphObject.TrySetMember(member, value);
                    return undeclared ? Result.OkUndeclared : Result.Ok;
                default:
                    if (target.GetType().IsValueType) return Result.StructTarget;
                    return GraphMemberAccess.TrySetConverted(context.types, target, member, value) ? Result.Ok : Result.NotFound;
            }
        }
    }

    /// <summary>
    /// <para>
    /// Resolves a graph definition from the asset input (asset or instance), or the name parameter if
    /// unconnected.
    /// </para>
    /// <para>
    /// グラフ型(GraphDefinition)を取得するデータノード。 asset 入力(GraphRuntimeAsset / インスタンスも可)が優先、未接続なら name
    /// パラメータ(型名)を解決する。
    /// </para>
    /// </summary>
    [GraphNodeType("GraphType")]
    public sealed class GraphTypeNode : GraphDataNode
    {
        public string name = "";

        public override void Evaluate(GraphContext context)
        {
            var raw = GetInputRaw("asset") ?? (name.Length > 0 ? name : null);
            if (GraphTypeResolution.TryResolve(definition, context, raw, out var resolved))
            {
                SetOutput(0, resolved);
            }
            else
            {
                WarnOnce($"Dynein: GraphType: Cannot resolve graph type ({raw ?? "not specified"})");
                SetOutput(0, null);
            }
        }
    }

    /// <summary>
    /// <para>
    /// Creates a subgraph instance without running it. Resolves the type input first, then the type name;
    /// creation is a flow operation so repeated data reads do not create separate instances.
    /// </para>
    /// <para>
    /// サブグラフインスタンスを生成する(実行はしない)。 type 入力(GraphDefinition)が優先、未接続なら type パラメータ(型名)を context.graphTypes
    /// で解決する。 生成の瞬間にインスタンスの同一性が決まるためフローノード(データノードだと pull のたびに別インスタンスになる)。
    /// </para>
    /// </summary>
    [GraphNodeType("New")]
    public sealed class NewNode : GraphNode
    {
        public string type = "";

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var raw = GetInputRaw("type") ?? (type.Length > 0 ? type : null);
            if (GraphTypeResolution.TryResolve(definition, context, raw, out var resolved))
            {
                SetOutput(0, new GraphObject(resolved, context));
            }
            else
            {
                WarnOnce($"Dynein: New: Cannot resolve graph type ({raw ?? "not specified"})");
                SetOutput(0, null);
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Calls a graph instance, temporary instance from a definition/name, or C# callable. Reentry of an
    /// active graph instance is skipped. Writes the target to output port 0 for reading result members.
    /// Faults in the callee are logged and the caller continues; cancellation propagates.
    /// </para>
    /// <para>
    /// サブグラフ / C# オブジェクトを実行する。target 入力は4形態: - GraphObject(インスタンス呼び): そのインスタンスのフローを実行。メンバは呼び出しをまたいで持続する。  
    /// 実行中インスタンスへの再入は警告してスキップ - GraphDefinition / 型名文字列(型呼び): 一時インスタンスを生成して実行(関数呼び出し相当。並行しても衝突しない) -
    /// IGraphCallable 実装 / RegisterInvoker 登録型の C# オブジェクト: その実装を await する 実行した対象を出力ポート0へ書く(戻り値は Call の後に
    /// GetMember で読む)。 呼び先が Faulted でも呼び出し元は続行する(エラーはログ済み)。キャンセルは伝播する。
    /// </para>
    /// </summary>
    [GraphNodeType("Call")]
    public sealed class CallNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var raw = GetInputRaw("target");
            if (!CallSupport.TryResolve(definition, context, raw, out var resolved))
            {
                WarnOnce($"Dynein: Call: Cannot resolve target ({raw ?? "null"})");
                SetOutput(0, null);
                return 0;
            }
            SetOutput(0, resolved.target);

            if (resolved.instance != null && resolved.instance.running)
            {
                WarnOnce($"Dynein: Call: \"{resolved.instance.definition.name}\" is already running; skipped reentry");
                return 0;
            }

            await CallSupport.Execute(resolved, context, cancel);
            cancel.ThrowIfCancellationRequested();
            return 0;
        }
    }

    /// <summary>
    /// <para>
    /// Writes arguments to the target's members before calling it. args and the variadic values input
    /// correspond by position.
    /// </para>
    /// <para>
    /// 引数付き Call(SetMember の連結 + Call の糖衣)。 args パラメータ(メンバ名の配列)と可変個入力 values が位置で対応し、 実行前に対象のメンバへ書き込んでから
    /// Call と同じ実行をする。
    /// </para>
    /// </summary>
    [GraphNodeType("CallWith")]
    public sealed class CallWithNode : GraphNode
    {
        public string[] args = Array.Empty<string>();

        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var raw = GetInputRaw("target");
            if (!CallSupport.TryResolve(definition, context, raw, out var resolved))
            {
                WarnOnce($"Dynein: CallWith: Cannot resolve target ({raw ?? "null"})");
                SetOutput(0, null);
                return 0;
            }
            SetOutput(0, resolved.target);

            if (resolved.instance != null && resolved.instance.running)
            {
                WarnOnce($"Dynein: CallWith: \"{resolved.instance.definition.name}\" is already running; skipped reentry");
                return 0;
            }

            var values = GetInputs("values");
            int valueCount = values.Count;
            if (valueCount != args.Length)
                WarnOnce($"Dynein: CallWith: There are {args.Length} argument names but {valueCount} values");
            int count = Math.Min(valueCount, args.Length);
            for (int i = 0; i < count; i++)
            {
                var value = values.Get<object?>(i, null);
                switch (MemberWrite.Write(context, resolved.target, args[i], value))
                {
                    case MemberWrite.Result.OkUndeclared:
                        WarnOnce($"Dynein: CallWith: Created undeclared member \"{args[i]}\" (strict)");
                        break;
                    case MemberWrite.Result.StructTarget:
                        WarnOnce($"Dynein: CallWith: Cannot inject arguments into a struct");
                        break;
                    case MemberWrite.Result.NotFound:
                        WarnOnce($"Dynein: CallWith: Cannot write argument \"{args[i]}\" (missing member or incompatible type)");
                        break;
                }
            }

            await CallSupport.Execute(resolved, context, cancel);
            cancel.ThrowIfCancellationRequested();
            return 0;
        }
    }

    /// <summary>
    /// <para>
    /// Starts a target without waiting. The spawned flow can outlive the caller and stops on host
    /// cancellation or Cancel. Use IsRunning or Join to observe completion; reentry is skipped with a
    /// warning.
    /// </para>
    /// <para>
    /// 対象を起動して、完了を待たずに次へ進む(アクター起動)。対象の形態は Call と同じ。 起動したフローは呼び出し元グラフが終わっても動き続け、ホストのキャンセルまたは Cancel ノードで止まる。
    /// 完了の確認・合流は IsRunning / Join を使う。再入(実行中インスタンスの起動)は警告してスキップ。
    /// </para>
    /// </summary>
    [GraphNodeType("Spawn")]
    public sealed class SpawnNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var raw = GetInputRaw("target");
            if (!CallSupport.TryResolve(definition, context, raw, out var resolved))
            {
                WarnOnce($"Dynein: Spawn: Cannot resolve target ({raw ?? "null"})");
                SetOutput(0, null);
                return UniTask.FromResult(0);
            }
            SetOutput(0, resolved.target);

            if (resolved.instance != null && resolved.instance.running)
            {
                WarnOnce($"Dynein: Spawn: \"{resolved.instance.definition.name}\" is already running; skipped reentry");
                return UniTask.FromResult(0);
            }

            Detached(resolved, context, cancel).Forget();
            return UniTask.FromResult(0);
        }

        static async UniTaskVoid Detached(CallSupport.Resolved resolved, GraphContext context, CancellationToken cancel)
        {
            // Graph children retain the link themselves. A detached C# call has no GraphExecution.
            var owner = resolved.instance == null ? context.execution : null;
            owner?.RetainCancellation();
            try
            {
                await CallSupport.Execute(resolved, context, cancel);
            }
            catch (OperationCanceledException)
            {
                // ホストのキャンセルによる停止は正常系
            }
            finally { owner?.ReleaseCancellation(); }
        }
    }

    /// <summary>
    /// <para>
    /// Tests whether a subgraph or execution handle is running; null and unsupported values return false.
    /// </para>
    /// <para>
    /// サブグラフまたは実行ハンドルが実行中か。それ以外・null は false。
    /// </para>
    /// </summary>
    [GraphNodeType("IsRunning")]
    public sealed class IsRunningNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var target = GetInputRaw("target");
            SetOutput(0, target is GraphOperation operation ? operation.isRunning
                : target is GraphObject graphObject && graphObject.running);
        }
    }

    /// <summary>
    /// <para>
    /// Waits for all of one to eight subgraphs or execution handles, treating failure and cancellation as
    /// completion. Cancelling the waiter does not stop its targets.
    /// </para>
    /// <para>
    /// 1〜8個のサブグラフまたは実行ハンドルがすべて終了するまで待つ。グラフは running を、ハンドルは特定の1回の実行を観測する。
    /// 失敗・キャンセルも終了として扱う。待機側のキャンセルでは対象を停止しない。
    /// </para>
    /// </summary>
    [GraphNodeType("Join")]
    public sealed class JoinNode : GraphNode
    {
        public int count = 1;

        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (count < 1 || count > 8)
            {
                WarnOnce("Dynein: Join: count must be 1..8");
                return endPort;
            }
            // Snapshot every input before waiting (data nodes are pull-evaluated).
            var targets = new object?[count];
            for (int i = 0; i < count; i++)
            {
                targets[i] = GetInputRaw(i == 0 ? "target" : CallSupport.targetNames[i]);
                if (targets[i] is not GraphObject && targets[i] is not GraphOperation)
                    WarnOnce($"Dynein: Join: target {i + 1} must be a graph instance or operation");
            }
            while (true)
            {
                bool running = false;
                foreach (var target in targets)
                    running |= target is GraphOperation operation ? operation.isRunning
                        : target is GraphObject graphObject && graphObject.running;
                if (!running) break;
                await GraphHost.scheduler.Yield(cancel);
            }
            cancel.ThrowIfCancellationRequested();
            return 0;
        }
    }

    /// <summary>
    /// <para>
    /// Requests cancellation of a subgraph or operation handle. Cancellation propagates to its child flows,
    /// while member values remain. Waiters continue when the target finishes; use Join to await cleanup. No
    /// effect if the target is not running.
    /// </para>
    /// <para>
    /// サブグラフインスタンスの実行中フローを停止する(ブランチキャンセル)。 停止されたフローは Cancelled で終了し、Call / Join で待っている側は続行する。 停止は対象が Call /
    /// Spawn していた子フローにも伝播する。 メンバは消えない(再 Call は最初から。途中再開はない)。 停止要求のみで完了は待たない(通常は同フレーム内に止まるが、確実な合流は
    /// Join)。実行中でなければ素通り。 GraphOperation を渡した場合は、その1回の処理に停止を要求する。
    /// </para>
    /// </summary>
    [GraphNodeType("Cancel")]
    public sealed class CancelNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var target = GetInputRaw("target");
            if (target is GraphOperation operation)
            {
                operation.Stop();
            }
            else if (target is GraphObject graphObject)
            {
                graphObject.CancelFlow();
            }
            else
            {
                WarnOnce("Dynein: Cancel: target must be a graph instance or operation");
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Reads an object's named member. IGraphObject uses its member access API; other C# objects use public
    /// fields or properties, including structs.
    /// </para>
    /// <para>
    /// オブジェクトのメンバを名前で読むデータノード。 IGraphObject(サブグラフインスタンス等)はメンバ辞書、それ以外の C# オブジェクトは public フィールド /
    /// プロパティをリフレクションで読む(struct も可)。
    /// </para>
    /// </summary>
    [GraphNodeType("GetMember")]
    public sealed class GetMemberNode : GraphDataNode
    {
        public string member = "";

        public override void Evaluate(GraphContext context)
        {
            var target = GetInputRaw("object");
            object? value = null;
            switch (target)
            {
                case null:
                    WarnOnce($"Dynein: GetMember({member}): object input is null");
                    break;
                case IGraphObject graphObject:
                    if (!graphObject.TryGetMember(member, out value))
                        WarnOnce($"Dynein: GetMember: {target} has no member \"{member}\"");
                    break;
                default:
                    if (!GraphMemberAccess.TryGet(target, member, out value))
                        WarnOnce($"Dynein: GetMember: {target.GetType().Name} has no readable member \"{member}\"");
                    break;
            }
            SetOutput(0, value);
        }
    }

    /// <summary>
    /// <para>
    /// Constructs a value type using registered type and data member names. Writes only defined inputs,
    /// starting with zero values or a copy of base; the original value is not modified.
    /// </para>
    /// <para>
    /// 値型(struct)の値を作るデータノード。type は型システムの型名。 入力はデータメンバ名(<see
    /// cref="GraphMemberAccess.DataMembers"/>)ごと。定義のある入力だけ書き、ないメンバはゼロ (base
    /// 入力があればその値のコピーから始める。値型は不変として扱い、元の値は書き換えない)。
    /// </para>
    /// </summary>
    [GraphNodeType("Make")]
    public sealed class MakeNode : GraphDataNode
    {
        public string type = "";

        public override void Evaluate(GraphContext context)
        {
            if (!context.types.TryGetType(type, out var valueType) || !valueType.IsValueType)
            {
                WarnOnce($"Dynein: Make: \"{type}\" is not a registered value type");
                SetOutput(0, null);
                return;
            }
            object value;
            var baseValue = GetInputRaw("base");
            if (valueType.IsInstanceOfType(baseValue))
            {
                // boxed 値型のコピー(同じ箱を共有する変数の値を書き換えない)
                value = RuntimeHelpers.GetObjectValue(baseValue!);
            }
            else
            {
                if (HasInput("base"))
                    WarnOnce($"Dynein: Make({type}): base is not {valueType.Name} ({baseValue?.GetType().Name ?? "null"}). Starting from zero");
                value = Activator.CreateInstance(valueType);
            }
            foreach (var (name, _) in GraphMemberAccess.DataMembers(valueType))
            {
                if (!HasInput(name)) continue;
                if (!GraphMemberAccess.TrySetConverted(context.types, value, name, GetInputRaw(name)))
                    WarnOnce($"Dynein: Make({type}): Cannot write member \"{name}\" (incompatible type)");
            }
            SetOutput(0, value);
        }
    }

    /// <summary>
    /// <para>
    /// Writes an object's named member. IGraphObject uses graph assignment semantics; C# members use
    /// registered conversions when needed. Writing to a struct target is not supported.
    /// </para>
    /// <para>
    /// オブジェクトのメンバへ名前で書き込む。IGraphObject はメンバ辞書へそのままの型で格納。 C# オブジェクトは public フィールド / プロパティへ書く(型が違えば
    /// GraphTypeSystem の登録変換を試す)。 struct(値型)対象への書き込みは不可(boxed コピーへの書き込みは境界で消えるため。Get のみ対応)。
    /// </para>
    /// </summary>
    [GraphNodeType("SetMember")]
    public sealed class SetMemberNode : GraphNode
    {
        public string member = "";

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var target = GetInputRaw("object");
            switch (MemberWrite.Write(context, target, member, GetInputRaw("value")))
            {
                case MemberWrite.Result.NullTarget:
                    WarnOnce($"Dynein: SetMember({member}): object input is null");
                    break;
                case MemberWrite.Result.OkUndeclared:
                    WarnOnce($"Dynein: SetMember: Created undeclared member \"{member}\" (strict)");
                    break;
                case MemberWrite.Result.StructTarget:
                    WarnOnce($"Dynein: SetMember: Cannot write to struct ({target!.GetType().Name}); only Get is supported");
                    break;
                case MemberWrite.Result.NotFound:
                    WarnOnce($"Dynein: SetMember: {target!.GetType().Name} has no writable member \"{member}\", or its type is incompatible");
                    break;
            }
            return UniTask.FromResult(0);
        }
    }
}
