#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

#if UNITY_EDITOR
[assembly: UnityEditor.Localization]
#endif

namespace Dynein
{
#if UNITY_EDITOR
    // 属性を読み出した際、通常の Tooltip と同じ仕組みで表示する。
    internal sealed class LocalizedGraphTooltipAttribute : TooltipAttribute
    {
        public LocalizedGraphTooltipAttribute(string text) : base(UnityEditor.L10n.Tr(text, "Dynein")) { }
    }
#endif
    public enum GraphTiming
    {
        OnEnable,
        Start,
        /// <summary>Does not run automatically; start from code with RunGraph().</summary>
        Manual,
    }

    [Serializable]
    public class GraphSlot
    {
        public GraphRuntimeAsset? graph;
        public GraphTiming timing = GraphTiming.OnEnable;
    }

    /// <summary>
    /// <para>
    /// Base component for graph execution. Override registry and CreateContext for a custom Flow Set.
    /// Starts slots at their configured timing (Start runs once according to Unity's lifecycle), cancels
    /// running graphs on disable, and restarts OnEnable slots from the beginning when re-enabled.
    /// </para>
    /// <para>
    /// グラフ実行コンポーネントの基底。用途セットごとに registry と CreateContext をオーバーライドする。指定タイミングで起動し、Start
    /// は初回のみ、無効化時は実行をキャンセルする。再有効化時の OnEnable は最初から実行する。
    /// </para>
    /// </summary>
    public abstract class GraphComponentBase : MonoBehaviour
    {
        [SerializeField] List<GraphSlot> graphs = new();

        /// <summary>Read-only view of the configured graph slots.</summary>
        public IReadOnlyList<GraphSlot> slots => graphs;

        [SerializeField]
#if UNITY_EDITOR
        [LocalizedGraphTooltip("Warn when writing to undeclared variables or members (development only)")]
#else
        [Tooltip("Warn when writing to undeclared variables or members (development only)")]
#endif
        bool strictVariables = false;

        /// <summary>Node registry for the current Flow Set.</summary>
        protected virtual NodeRegistry registry => NodeRegistry.Default;

        /// <summary>
        /// <para>
        /// Creates a context for one execution. Supply owner, bindings and initial variables; set graphTypes
        /// only when dynamic graph names require host-side resolution beyond imports.
        /// </para>
        /// <para>
        /// 実行1回分のコンテキストを作る。用途セット側で owner / bindings / 変数を仕込む。 サブグラフの型名解決は通常 .flow の imports(自動)で足りる。動的な型名
        /// (変数経由の型名文字列など)を使う場合だけ、派生側で context.graphTypes を設定する
        /// </para>
        /// </summary>
        protected virtual GraphContext CreateContext() => new()
        {
            owner = this,
            bindings = this as IGraphBindings,
            strictVariables = strictVariables,
        };

        /// <summary>Starts a graph execution; returns null if the component cannot run it or compilation fails.</summary>
        public GraphExecution? RunGraph(GraphRuntimeAsset asset)
        {
            if (cancellation == null)
            {
                Debug.LogWarning($"Dynein: {name} is disabled and cannot run a graph", this);
                return null;
            }

            GraphDefinition definition;
            try
            {
                definition = GraphDefinitionCache.Get(asset, registry);
            }
            catch (GraphFormatException e)
            {
                Debug.LogError($"Dynein: Failed to compile \"{asset.name}\": {e.Message}", this);
                return null;
            }

            var execution = GraphRunner.Run(definition, CreateContext(), cancellation.Token);
            running.RemoveAll(e => !e.isRunning);
            if (execution.isRunning) running.Add(execution);
            return execution;
        }

        public bool isAnyRunning
        {
            get
            {
                running.RemoveAll(e => !e.isRunning);
                return running.Count > 0;
            }
        }

        protected virtual void OnEnable()
        {
            cancellation = new CancellationTokenSource();
            RunSlots(GraphTiming.OnEnable);
        }

        protected virtual void Start()
        {
            RunSlots(GraphTiming.Start);
        }

        protected virtual void OnDisable()
        {
            cancellation?.Cancel();
            cancellation?.Dispose();
            cancellation = null;
            running.Clear();
        }

        void RunSlots(GraphTiming timing)
        {
            foreach (var slot in graphs)
            {
                if (slot.timing != timing || slot.graph == null) continue;
                RunGraph(slot.graph);
            }
        }

        CancellationTokenSource? cancellation;
        readonly List<GraphExecution> running = new();
    }
}
