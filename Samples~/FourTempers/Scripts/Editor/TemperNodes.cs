using System;
using Dynein.Authoring;
using Unity.GraphToolkit.Editor;

namespace FourTempers.Authoring
{
    /// <summary>
    /// <para>
    /// Base of the editor nodes that act. An editor node only describes its ports; what it does is written in
    /// the runtime node of the same name in Scripts/Dynein. The two sides must agree on three points:
    /// - runtimeType is the name given to [GraphNodeType].
    /// - The name of a typed input is the name passed to GetInput.
    /// - Execution outputs and typed outputs are each numbered from 0 in the order they are added here. The
    ///   number returned by ExecuteAsync selects an execution output, SetOutput writes a typed one.
    /// </para>
    /// <para>
    /// 動作を持つエディタノードの基底。エディタノードはポートを並べるだけで、動作は Scripts/Dynein にある同名のランタイムノードに書く。
    /// 両者で合わせるのは次の 3 点。
    /// - runtimeType は [GraphNodeType] に付けた名前。
    /// - 型付き入力の名前は、GetInput に渡す名前。
    /// - 実行出力と型付き出力の番号は、ここで追加した順に、それぞれ 0 から数える。ExecuteAsync の戻り値が実行出力を選び、
    ///   SetOutput が型付き出力に書く。
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class ActionNode : FlowNodeBase
    {
        // Every node here has the same name as its runtime node.
        public override string runtimeType => GetType().Name;

        /// <summary>Names of the execution outputs: the ways this node can end.</summary>
        protected virtual string[] exits => new[] { "out" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            foreach (string exit in exits) AddExecOutputPort(context, exit);
        }

        protected static void AddNumber(IPortDefinitionContext context, string name, float value)
            => context.AddInputPort<float>(name).WithDefaultValue(value).Build();
    }

    /// <summary>
    /// <para>
    /// Base of the nodes that answer a question. Without execution ports, a node is a data node: it is
    /// evaluated when another node reads its output.
    /// </para>
    /// <para>
    /// 質問に答えるノードの基底。実行ポートを持たないノードはデータノードになり、出力を読まれたときに評価される。
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class ConditionNode : FlowNodeBase
    {
        public override string runtimeType => GetType().Name;
        protected override void OnDefinePorts(IPortDefinitionContext context) => context.AddOutputPort<bool>("out").Build();
    }

    // ------------------------------------------------------------
    // Movement
    // ------------------------------------------------------------

    [Serializable]
    [Node("Movement")]
    public sealed class ChasePlayer : ActionNode
    {
        protected override string[] exits => new[] { "reached", "time up" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "within", 1.5f);
            AddNumber(context, "speed", 3f);
            AddNumber(context, "seconds", 3f);
        }
    }

    [Serializable]
    [Node("Movement")]
    public sealed class CutOffPlayer : ActionNode
    {
        protected override string[] exits => new[] { "reached", "time up" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "within", 1.5f);
            AddNumber(context, "speed", 3f);
            AddNumber(context, "seconds", 3f);
        }
    }

    [Serializable]
    [Node("Movement")]
    public sealed class KeepDistance : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "distance", 6f);
            AddNumber(context, "speed", 3f);
            AddNumber(context, "seconds", 3f);
        }
    }

    [Serializable]
    [Node("Movement")]
    public sealed class RunAway : ActionNode
    {
        protected override string[] exits => new[] { "cornered", "time up" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "speed", 3f);
            AddNumber(context, "seconds", 3f);
        }
    }

    [Serializable]
    [Node("Movement")]
    public sealed class Wander : ActionNode
    {
        protected override string[] exits => new[] { "saw player", "time up" };

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "sight", 6f);
            AddNumber(context, "angle", 65f);
            AddNumber(context, "speed", 3f);
            AddNumber(context, "seconds", 3f);
        }
    }

    // ------------------------------------------------------------
    // Fighting and reactions
    // ------------------------------------------------------------

    [Serializable]
    [Node("Fighting")]
    public sealed class WindUp : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "seconds", 0.5f);
        }
    }

    [Serializable]
    [Node("Fighting")]
    public sealed class Strike : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            context.AddOutputPort<bool>("hit").Build();
        }
    }

    [Serializable]
    [Node("Reaction")]
    public sealed class Say : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            context.AddInputPort<string>("text").WithDefaultValue("!").Build();
            AddNumber(context, "seconds", 0.5f);
        }
    }

    [Serializable]
    [Node("Reaction")]
    public sealed class Stagger : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "seconds", 0.8f);
        }
    }

    [Serializable]
    [Node("Reaction")]
    public sealed class Dizzy : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            AddNumber(context, "seconds", 1.5f);
        }
    }

    [Serializable] [Node("Reaction")] public sealed class KnockOut : ActionNode { }

    // ------------------------------------------------------------
    // Watching and conditions
    // ------------------------------------------------------------

    [Serializable] [Node("Watch")] public sealed class WaitForHit : ActionNode { }
    [Serializable] [Node("Watch")] public sealed class WaitForPanChange : ActionNode { }
    [Serializable] [Node("Watch")] public sealed class PlayerHasPan : ConditionNode { }
    [Serializable] [Node("Watch")] public sealed class OutOfHealth : ConditionNode { }

    // ------------------------------------------------------------
    // Progress of the game
    // ------------------------------------------------------------

    [Serializable]
    [Node("Game")]
    public sealed class StartStage : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            context.AddInputPort<int>("stage").WithDefaultValue(1).Build();
        }
    }

    [Serializable]
    [Node("Game")]
    public sealed class ShowBanner : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            context.AddInputPort<string>("text").Build();
            AddNumber(context, "seconds", 2f);
        }
    }

    [Serializable]
    [Node("Game")]
    public sealed class PlayTune : ActionNode
    {
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            base.OnDefinePorts(context);
            context.AddInputPort<string>("notes").WithDefaultValue("ceg").Build();
        }
    }

    [Serializable] [Node("Game")] public sealed class WaitForStageClear : ActionNode { }
    [Serializable] [Node("Game")] public sealed class WaitForPlayerDown : ActionNode { }
    [Serializable] [Node("Game")] public sealed class DropPan : ActionNode { }
    [Serializable] [Node("Game")] public sealed class WaitForPanBreak : ActionNode { }

    [Serializable] [Node("Game")] public sealed class IsLastStage : ConditionNode { }
}
