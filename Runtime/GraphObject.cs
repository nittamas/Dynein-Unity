#nullable enable

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// An object with named member access. GraphObject implements this interface, and a host C# object can
    /// implement it to expose members without reflection.
    /// </para>
    /// <para>
    /// 名前でメンバへアクセスできるオブジェクト。GetMember / SetMember ノードの第一級対象。 サブグラフインスタンス(GraphObject)が実装するほか、ホスト側の C# クラスが
    /// 実装すればリフレクションを通さずにメンバを公開できる。
    /// </para>
    /// </summary>
    public interface IGraphObject
    {
        bool TryGetMember(string name, out object? value);
        bool TrySetMember(string name, object? value);
    }

    /// <summary>
    /// <para>
    /// C# object callable by Call, CallWith or Spawn. Members are exposed through public fields/properties
    /// or IGraphObject. The caller's context is passed to the implementation, which must manage its own
    /// reentry. Use RegisterInvoker for types that cannot be modified.
    /// </para>
    /// <para>
    /// Call / CallWith / Spawn ノードで「呼べる」C# オブジェクト (サブグラフの「型 = メンバ + 実行フロー1つ」を C# クラスで実装する形)。 メンバは public
    /// フィールド / プロパティ(または IGraphObject 実装)がそのまま使われる。 context には呼び出し元のコンテキストが渡される。再入の管理は実装側の責任。
    /// 改変できない型を呼びたい場合は GraphTypeSystem.RegisterInvoker を使う。
    /// </para>
    /// </summary>
    public interface IGraphCallable
    {
        UniTask ExecuteAsync(GraphContext context, CancellationToken cancel);
    }

    /// <summary>
    /// <para>
    /// Subgraph instance pairing a graph definition with persistent member variables and an execution
    /// context. Defaults are applied on construction; owner, bindings and graphTypes are inherited on each
    /// call. Concurrent execution of the same instance is not allowed and is skipped with a warning.
    /// </para>
    /// <para>
    /// サブグラフのインスタンス。「グラフ定義 = 型(メンバ宣言 + 実行フロー1つ)」に対する実体で、 メンバ = GraphContext の変数そのもの(インスタンス = 実行コンテキスト)。 -
    /// 生成時に定義の変数デフォルト値がメンバへ書かれる(Call 前でも GetMember できる) - owner / bindings / graphTypes は Call
    /// のたびに呼び出し元から引き継がれる - 同一インスタンスの同時実行(再入)は不可(Call が警告してスキップする)
    /// </para>
    /// </summary>
    public sealed class GraphObject : GraphContext, IGraphObject
    {
        public GraphDefinition definition { get; }

        /// <summary>Whether the instance's flow is running.</summary>
        public bool running { get; internal set; }

        /// <summary>
        /// <para>
        /// Requests cancellation of the current flow, including its exit assignments. Waiters continue after
        /// cancellation; members are retained and the next call starts at the beginning. No effect when not
        /// running.
        /// </para>
        /// <para>
        /// 実行中のフローを停止する(ブランチキャンセル)。実行中でなければ何もしない。 停止されたフローは Cancelled で終了し、Call / Join で待っている側は続行する。
        /// 終了時の代入式を評価してから停止する。メンバは保持され、再 Call は最初から(途中再開はない)。 ハンドルは GraphContext.execution(GraphRunner
        /// が実行開始時に設定)を見る
        /// </para>
        /// </summary>
        public void CancelFlow() => execution?.Stop();

        public GraphObject(GraphDefinition definition) : this(definition, null) { }

        /// <summary>
        /// <para>
        /// Creates an instance, initializes default members and nested subgraphs, and inherits the caller's
        /// execution environment. Entry and exit assignment expressions are evaluated during execution, not
        /// construction.
        /// </para>
        /// <para>
        /// 生成時にメンバへ既定値を書き、サブグラフメンバも自動生成する。 開始・終了時の代入式はフローの実行時に評価する。 caller は実行環境(owner / bindings / graphTypes
        /// / strictVariables)の引き継ぎ元。 グラフ内の New・型呼び・インスタンス変数は呼び出し元のコンテキストを渡す
        /// </para>
        /// </summary>
        public GraphObject(GraphDefinition definition, GraphContext? caller) : this(definition, caller, null) { }

        internal GraphObject(GraphDefinition definition, GraphContext? caller, HashSet<object>? path)
        {
            this.definition = definition;
            if (caller != null) InheritEnvironment(caller);
            BindVariables(definition);
            GraphRunner.ApplyDefaults(definition, this, path);
        }

        internal void InheritEnvironment(GraphContext caller)
        {
            owner = caller.owner;
            bindings = caller.bindings;
            graphTypes = caller.graphTypes;
            strictVariables = caller.strictVariables;
        }

        public bool TryGetMember(string name, out object? value) => TryGetRawVariable(name, out value);

        /// <summary>Stores a member using the same assignment rules and registered notifications as graph variables.</summary>
        public bool TrySetMember(string name, object? value)
        {
            SetVariable(name, value);
            return true;
        }

        public override string ToString() => $"GraphObject({definition.name})";
    }

    /// <summary>
    /// <para>
    /// Resolves graph type names to GraphDefinition objects, supplied by the host or imports.
    /// </para>
    /// <para>
    /// グラフ型名 → GraphDefinition の解決。New / Call / GraphType ノードが context.graphTypes
    /// 経由で使う。ホスト(コンポーネント・用途セット)が提供する。
    /// </para>
    /// </summary>
    public interface IGraphTypeResolver
    {
        bool TryResolve(string name, [NotNullWhen(true)] out GraphDefinition? definition);
    }

    /// <summary>
    /// <para>
    /// Default graph type resolver backed by a name table. Asset registrations compile lazily; failed
    /// compilation is logged as a resolution failure. Compiled definitions are cached until the table is
    /// recreated.
    /// </para>
    /// <para>
    /// IGraphTypeResolver の標準実装(名前 → 定義の表)。 アセット登録は遅延コンパイル(初回解決時にコンパイルし、失敗はエラーログ+解決失敗)。
    /// コンパイル結果はこの表が保持するため、エディタでのサブグラフ編集は表を作り直すまで反映されない (通常は再生開始で作り直される)。
    /// </para>
    /// </summary>
    public sealed class GraphTypeTable : IGraphTypeResolver
    {
        public void Add(string name, GraphDefinition definition) => entries[name] = new Entry { definition = definition };

        public void Add(GraphDefinition definition) => Add(definition.name, definition);

        /// <summary>Registers an asset under its name and defers compilation until first resolution.</summary>
        public void Add(GraphRuntimeAsset asset, NodeRegistry registry) => entries[asset.name] = new Entry { asset = asset, registry = registry };

        public bool TryResolve(string name, [NotNullWhen(true)] out GraphDefinition? definition)
        {
            if (entries.TryGetValue(name, out var entry))
            {
                if (entry.definition == null)
                {
                    try
                    {
                        entry.definition = GraphDefinitionCache.Get(entry.asset!, entry.registry!);
                    }
                    catch (GraphFormatException e)
                    {
                        GraphHost.LogError($"Dynein: Failed to compile graph type \"{name}\": {e.Message}");
                        entries.Remove(name); // エラーログの連打を避ける(次回から未登録扱い)
                        definition = null;
                        return false;
                    }
                }
                definition = entry.definition;
                return true;
            }
            definition = null;
            return false;
        }

        class Entry
        {
            public GraphDefinition? definition;
            public GraphRuntimeAsset? asset;
            public NodeRegistry? registry;
        }

        readonly Dictionary<string, Entry> entries = new();
    }
}
