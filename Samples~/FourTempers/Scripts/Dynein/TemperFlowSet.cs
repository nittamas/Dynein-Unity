using Dynein;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// The Flow Set of this game: which types and which nodes its graphs may use. A Flow Set tailors Dynein
    /// to a purpose. This one adds the vocabulary of this game (ChasePlayer, WindUp, Strike...) to the
    /// standard nodes (Race, If, Wait, CallWith...), so that a graph reads like a description of the enemy.
    /// </para>
    /// <para>
    /// A Flow Set of your own takes four steps:
    /// 1. This class: choose the types and collect the nodes.
    /// 2. Runtime nodes (Dynein/*Nodes.cs): what a node does.
    /// 3. Editor nodes and the graph asset (Editor/*.cs): which ports a node shows, and the file extension.
    /// 4. A component derived from GraphComponentBase (Enemy.cs, Game.cs): runs the graphs.
    /// </para>
    /// <para>
    /// このゲームの用途セット。グラフで使える型とノードを決める。用途セットは、Dynein を用途に合わせて仕立てる仕組み。
    /// ここでは標準ノード(Race、If、Wait、CallWith など)に、このゲームの言葉(ChasePlayer、WindUp、Strike など)を加え、
    /// グラフを「敵の説明書」のように読めるようにしている。
    /// </para>
    /// <para>
    /// 自分の用途セットは、次の 4 つで作れる。
    /// 1. このクラス: 使う型を決め、ノードを集める。
    /// 2. ランタイムノード(Dynein/*Nodes.cs): ノードの動作。
    /// 3. エディタノードとグラフアセット(Editor/*.cs): ノードのポートと、ファイルの拡張子。
    /// 4. GraphComponentBase を派生したコンポーネント(Enemy.cs、Game.cs): グラフを実行する。
    /// </para>
    /// </summary>
    public static class TemperFlowSet
    {
        /// <summary>Types of ports and variables. Shared with the editor side, so that both agree.</summary>
        public static GraphTypeSystem types { get; } = GraphTypeSystem.CreateStandard();

        /// <summary>Finds the class of a node by the name written in the .flow file.</summary>
        public static NodeRegistry registry { get; } = CreateRegistry();

        static NodeRegistry CreateRegistry()
        {
            var registry = NodeRegistry.CreateWithStandardNodes(types);
            // Collects every class marked with [GraphNodeType] in this assembly.
            // このアセンブリで [GraphNodeType] を付けたクラスをすべて登録する。
            registry.RegisterAssembly(typeof(TemperFlowSet).Assembly);
            return registry;
        }
    }
}
