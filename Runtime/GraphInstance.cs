#nullable enable

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Per-execution graph state, containing node instances and a context separate from the shared
    /// immutable definition.
    /// </para>
    /// <para>
    /// グラフ実行1回分の状態。定義(共有・イミュータブル)に対して、 ノードインスタンス群とコンテキストを1実行分だけ持つ。
    /// </para>
    /// </summary>
    public sealed class GraphInstance
    {
        public GraphDefinition definition { get; }
        public GraphContext context { get; }

        internal GraphInstance(GraphDefinition definition, GraphContext context)
        {
            this.definition = definition;
            this.context = context;
            nodes = definition.CreateNodes(this);
        }

        /// <summary>
        /// ノード出力の pull 評価。データノードなら評価してから出力を読む
        /// (毎回再評価・キャッシュなし)。フローノードなら実行時に書かれた最後の値を読む。
        /// データノード同士の循環参照はコンパイル時に拒否済み。
        /// </summary>
        internal object? EvaluateOutput(int nodeIndex, int port)
        {
            var node = nodes[nodeIndex];
            if (node is GraphDataNode dataNode) dataNode.Evaluate(context);
            return node.GetOutputValue(port);
        }

        internal readonly GraphNodeCore[] nodes;
    }
}
