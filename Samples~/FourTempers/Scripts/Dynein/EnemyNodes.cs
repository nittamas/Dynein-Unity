using System.Threading;
using Cysharp.Threading.Tasks;
using Dynein;

namespace FourTempers
{
    // The words an enemy graph is written with. Each node is thin: it reads its inputs and lets the Fighter
    // do the work. The name in [GraphNodeType] is the one the editor node refers to.
    // 敵のグラフを書くための言葉。どのノードも入力を読んで Fighter に任せるだけの薄いもの。
    // [GraphNodeType] の名前で、エディタノードと結び付く。

    // ------------------------------------------------------------
    // Fighting
    // ------------------------------------------------------------

    /// <summary>Raises the weapon while the warning on the floor fills up.</summary>
    [GraphNodeType("WindUp")]
    public sealed class WindUpNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var me = (Enemy)context.owner;
            await me.fighter.WindUp(GetInput("seconds", 0.5f), me.player, cancel);
            return 0;
        }
    }

    /// <summary>Attacks with whatever weapon the enemy holds. The output tells whether anyone was hit.</summary>
    [GraphNodeType("Strike")]
    public sealed class StrikeNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var me = (Enemy)context.owner;
            bool hit = await me.fighter.Strike(cancel);
            // Two different zeros: the first typed output ("hit"), and the first execution output ("out").
            // 2 つの 0 は別のもの。上は最初の型付き出力("hit")、下は最初の実行出力("out")の番号。
            SetOutput(0, hit);
            return 0;
        }
    }

    // ------------------------------------------------------------
    // Reactions
    // ------------------------------------------------------------

    /// <summary>Shows a word above the head and waits.</summary>
    [GraphNodeType("Say")]
    public sealed class SayNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var me = (Enemy)context.owner;
            float seconds = GetInput("seconds", 0.5f);
            Toy.Pop(GetInput("text", "!"), me.transform.position, me.fighter.color, seconds + 0.3f);
            me.fighter.Bounce(3f);
            await UniTask.WaitForSeconds(seconds, cancellationToken: cancel);
            return 0;
        }
    }

    /// <summary>Reels from a hit.</summary>
    [GraphNodeType("Stagger")]
    public sealed class StaggerNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await ((Enemy)context.owner).fighter.Dizzy(GetInput("seconds", 0.8f), true, cancel);
            return 0;
        }
    }

    /// <summary>Stands there seeing stars: the best moment to attack it.</summary>
    [GraphNodeType("Dizzy")]
    public sealed class DizzyNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            await ((Enemy)context.owner).fighter.Dizzy(GetInput("seconds", 1.5f), false, cancel);
            return 0;
        }
    }

    /// <summary>Leaves the stage in style.</summary>
    [GraphNodeType("KnockOut")]
    public sealed class KnockOutNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var me = (Enemy)context.owner;
            await me.fighter.KnockOut(cancel);
            UnityEngine.Object.Destroy(me.gameObject);
            return 0;
        }
    }

    // ------------------------------------------------------------
    // Watching: these nodes do nothing but wait. Put one in a small graph (HitWatch, PanWatch) and pass
    // that graph to Race: when the wait is over, Race cancels the other graphs. This is how an enemy is
    // interrupted, without a single check for it in the tempers.
    // 見張り: 待つだけのノード。小さなグラフ(HitWatch、PanWatch)に入れて Race に渡すと、待ちが終わった時点で
    // Race がほかのグラフをキャンセルする。性格のグラフに中断の判定を書かなくても、敵の行動を中断できる。
    // ------------------------------------------------------------

    /// <summary>Waits until this enemy is hit.</summary>
    [GraphNodeType("WaitForHit")]
    public sealed class WaitForHitNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var fighter = ((Enemy)context.owner).fighter;
            // The flag stays up until it is read here, so a hit between two Races is not lost.
            while (!fighter.wasHit) await UniTask.Yield(cancel);
            fighter.wasHit = false;
            return 0;
        }
    }

    /// <summary>Waits until the player picks up a frying pan, or breaks it.</summary>
    [GraphNodeType("WaitForPanChange")]
    public sealed class WaitForPanChangeNode : GraphNode
    {
        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var player = ((Enemy)context.owner).player;
            bool before = player.isArmed;
            while (player.isArmed == before) await UniTask.Yield(cancel);
            return 0;
        }
    }

    // ------------------------------------------------------------
    // Conditions: data nodes have no execution ports. They are evaluated whenever a flow node reads them.
    // 条件: 実行ポートを持たないデータノード。フローノードが値を読むたびに評価される。
    // ------------------------------------------------------------

    [GraphNodeType("PlayerHasPan")]
    public sealed class PlayerHasPanNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, ((Enemy)context.owner).player.isArmed);
    }

    [GraphNodeType("OutOfHealth")]
    public sealed class OutOfHealthNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, ((Enemy)context.owner).fighter.isDefeated);
    }
}
