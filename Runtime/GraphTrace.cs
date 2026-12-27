#nullable enable

using System;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Static observation hooks for execution start, node entry and execution end. Disabled by default;
    /// handlers cannot interrupt the graph by throwing, and handler exceptions are logged once.
    /// </para>
    /// <para>
    /// 実行開始・ノード遷移・実行終了の観測用フック。既定で無効。観測処理の例外によってグラフの実行は中断せず、例外は1回だけログに出す。
    /// </para>
    /// </summary>
    public static class GraphTrace
    {
        /// <summary>Whether trace events are emitted.</summary>
        public static bool enabled;

        /// <summary>Raised at execution start after default values are applied, before the first node.</summary>
        public static event Action<GraphExecution>? started;

        /// <summary>Raised when entering a node; currentNodeIndex identifies it.</summary>
        public static event Action<GraphExecution>? nodeEntered;

        /// <summary>
        /// <para>
        /// Raised on completion, cancellation or failure. Read status and exception for the result; the
        /// execution's task completes after this notification.
        /// </para>
        /// <para>
        /// 完了・キャンセル・失敗のいずれでも通知する。結果は status と exception で読む。task はこの通知の後に完了する。
        /// </para>
        /// </summary>
        public static event Action<GraphExecution>? ended;

        internal static void NotifyStarted(GraphExecution execution) => Notify(started, execution);

        internal static void NotifyNodeEntered(GraphExecution execution) => Notify(nodeEntered, execution);

        internal static void NotifyEnded(GraphExecution execution) => Notify(ended, execution);

        static void Notify(Action<GraphExecution>? handler, GraphExecution execution)
        {
            if (!enabled || handler == null) return;
            try
            {
                handler(execution);
            }
            catch (Exception e)
            {
                if (warned) return;
                warned = true;
                GraphHost.LogWarning($"Dynein: A GraphTrace handler threw an exception (this warning will not be repeated): {e.GetBaseException().Message}");
            }
        }

        static bool warned;
    }
}
