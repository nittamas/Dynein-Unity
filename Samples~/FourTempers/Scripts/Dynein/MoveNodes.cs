using System.Threading;
using Cysharp.Threading.Tasks;
using Dynein;
using UnityEngine;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// Base of every node that walks somewhere, and an example of a node that takes time. A flow node is an
    /// async method: it may use as many frames as it needs, and the graph moves on when it returns. The
    /// returned number selects the execution output, in the order the editor node adds them.
    /// </para>
    /// <para>
    /// 歩くノードすべての基底で、時間のかかるノードの書き方の例でもある。フローノードは async メソッドなので、必要なだけフレームをまたいでよく、
    /// return するとグラフが次へ進む。戻り値は実行出力の番号で、エディタノードがポートを追加した順に対応する。
    /// </para>
    /// </summary>
    public abstract class MoveNode : GraphNode
    {
        protected const int Finished = 0, TimeUp = 1, KeepGoing = -1;

        /// <summary>Output port to take when "seconds" have passed.</summary>
        protected virtual int timeUpPort => TimeUp;

        protected Enemy me;
        protected Fighter player;

        public override async UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            // context.owner is the component that runs the graph.
            // context.owner は、グラフを実行しているコンポーネント。
            me = (Enemy)context.owner;
            player = me.player;
            // Reads an input port by name: the connected value, or the number typed into the node.
            // 入力ポートを名前で読む。接続された値か、ノードに直接書かれた値が返る。
            float speed = GetInput("speed", 3f);
            float seconds = GetInput("seconds", 3f);
            OnBegin();
            try
            {
                for (; seconds > 0; seconds -= Time.deltaTime)
                {
                    int port = Walk(speed);
                    if (port != KeepGoing) return port;
                    await UniTask.Yield(cancel);
                }
                return timeUpPort;
            }
            finally
            {
                // When a Race interrupts the graph, the await above throws. "finally" is the place to
                // clean up, because it runs however the node ends.
                // Race に中断されると、上の await が例外を投げる。どの終わり方でも通る finally で後始末をする。
                me.fighter.Stop();
            }
        }

        protected virtual void OnBegin() { }

        /// <summary>Called every frame. Returns an output port to finish, or KeepGoing.</summary>
        protected abstract int Walk(float speed);

        protected float distance => Vector3.Distance(me.transform.position, player.transform.position);

        protected bool CanReach(float within)
            => distance <= within && Arena.IsClear(me.transform.position, player.transform.position);
    }

    /// <summary>Runs straight at the player.</summary>
    [GraphNodeType("ChasePlayer")]
    public sealed class ChasePlayerNode : MoveNode
    {
        protected override int Walk(float speed)
        {
            if (CanReach(GetInput("within", 1.5f))) return Finished;
            me.fighter.WalkTo(player.transform.position, speed);
            return KeepGoing;
        }
    }

    /// <summary>Heads for where the player is going, not for where the player is.</summary>
    [GraphNodeType("CutOffPlayer")]
    public sealed class CutOffPlayerNode : MoveNode
    {
        protected override int Walk(float speed)
        {
            if (CanReach(GetInput("within", 1.5f))) return Finished;
            var ahead = Arena.Ahead(player.transform.position, player.heading, 5);
            // Once there, wait no longer: turn and meet the player.
            bool closeEnough = distance < 4f || Vector3.Distance(me.transform.position, ahead) < 1f;
            me.fighter.WalkTo(closeEnough ? player.transform.position : ahead, speed);
            return KeepGoing;
        }
    }

    /// <summary>Stays about "distance" away and keeps an eye on the player until the time is up.</summary>
    [GraphNodeType("KeepDistance")]
    public sealed class KeepDistanceNode : MoveNode
    {
        // Running out of time is the only way this node ends, so it has a single output.
        protected override int timeUpPort => 0;

        protected override int Walk(float speed)
        {
            float gap = distance - GetInput("distance", 6f);
            if (gap < -0.5f) me.fighter.WalkTo(Arena.SafestPlace(me.transform.position, player.transform.position), speed);
            else if (gap > 1.5f) me.fighter.WalkTo(player.transform.position, speed);
            else
            {
                me.fighter.Stop();
                me.fighter.Face(player.transform.position);
            }
            return KeepGoing;
        }
    }

    /// <summary>Flees to the safest place. Finishes on "cornered" when no place is safe any more.</summary>
    [GraphNodeType("RunAway")]
    public sealed class RunAwayNode : MoveNode
    {
        protected override int Walk(float speed)
        {
            var safest = Arena.SafestPlace(me.transform.position, player.transform.position);
            if (distance < 2.6f && Vector3.Distance(safest, player.transform.position) < 5f) return Finished;
            me.fighter.WalkTo(safest, speed);
            return KeepGoing;
        }
    }

    /// <summary>
    /// <para>
    /// Strolls to a random place until it sees the player. It sees only what is in front of it, so it can be
    /// surprised from behind.
    /// </para>
    /// <para>
    /// プレイヤーを見つけるまで、適当な場所へ散歩する。前しか見えないので、背後から近づける。
    /// </para>
    /// </summary>
    [GraphNodeType("Wander")]
    public sealed class WanderNode : MoveNode
    {
        // A node may keep its state in fields: every run of a graph has its own nodes.
        // ノードはグラフの実行ごとに作られるので、フィールドに状態を持ってよい。
        Vector3 destination;

        protected override void OnBegin() => destination = Arena.RandomPlace();

        protected override int Walk(float speed)
        {
            if (CanReach(GetInput("sight", 6f)) && IsLooking()) return Finished;
            if (Vector3.Distance(me.transform.position, destination) < 0.5f) return TimeUp;
            me.fighter.WalkTo(destination, speed);
            return KeepGoing;
        }

        // "angle" is measured from the front to either side, so 65 means a view of 130 degrees.
        bool IsLooking()
        {
            var way = player.transform.position - me.transform.position;
            return me.fighter.isAlarmed || Vector3.Angle(me.transform.forward, way) < GetInput("angle", 65f);
        }
    }
}
