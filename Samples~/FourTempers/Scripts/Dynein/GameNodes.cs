using System.Threading;
using Cysharp.Threading.Tasks;
using Dynein;

namespace FourTempers
{
    // Nodes for the progress of the game itself (Graphs/PlayStage). They run on the Game component, so here
    // context.owner is a Game. One Flow Set may serve several kinds of owners, as long as each graph runs on
    // the owner its nodes expect.
    // ゲーム全体の進行(Graphs/PlayStage)に使うノード。Game コンポーネントで実行するので、ここでの context.owner は Game。
    // 1 つの用途セットを複数の種類の owner で使ってもよい。グラフを、そのノードが想定する owner で実行すればよい。

    /// <summary>Sets up the player and the enemies of a stage, then lets them go.</summary>
    [GraphNodeType("StartStage")]
    public sealed class StartStageNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await ((Game)context.owner).StartStage(GetInput("stage", 1), cancel);
            return 0;
        }
    }

    /// <summary>Shows a large message for a while.</summary>
    [GraphNodeType("ShowBanner")]
    public sealed class ShowBannerNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await ((Game)context.owner).ShowBanner(GetInput("text", ""), GetInput("seconds", 2f), cancel);
            return 0;
        }
    }

    /// <summary>Plays a melody such as "cegC" and moves on without waiting for its end.</summary>
    [GraphNodeType("PlayTune")]
    public sealed class PlayTuneNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            Toy.Tune(GetInput("notes", "c"));
            // Nothing to wait for: the graph moves on within the same frame.
            // 待つものがなければ、グラフは同じフレームのうちに次へ進む。
            return UniTask.FromResult(0);
        }
    }

    [GraphNodeType("WaitForStageClear")]
    public sealed class WaitForStageClearNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var game = (Game)context.owner;
            while (game.enemyCount > 0) await UniTask.Yield(cancel);
            return 0;
        }
    }

    [GraphNodeType("WaitForPlayerDown")]
    public sealed class WaitForPlayerDownNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var game = (Game)context.owner;
            while (!game.player.isDefeated) await UniTask.Yield(cancel);
            return 0;
        }
    }

    /// <summary>Drops a frying pan somewhere away from the player.</summary>
    [GraphNodeType("DropPan")]
    public sealed class DropPanNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            ((Game)context.owner).DropPan();
            return UniTask.FromResult(0);
        }
    }

    [GraphNodeType("WaitForPanBreak")]
    public sealed class WaitForPanBreakNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var game = (Game)context.owner;
            while (game.panInPlay) await UniTask.Yield(cancel);
            return 0;
        }
    }

    [GraphNodeType("IsLastStage")]
    public sealed class IsLastStageNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, ((Game)context.owner).isLastStage);
    }
}
