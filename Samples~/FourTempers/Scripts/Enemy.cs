using Cysharp.Threading.Tasks;
using Dynein;
using UnityEngine;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// Runs the EnemyTurn graph. All enemies share that graph; only the "temper" plugged into it differs.
    /// Each enemy is a prefab: open one to change its look, its weapon or its temper.
    /// </para>
    /// <para>
    /// A component that runs graphs derives from GraphComponentBase and supplies two things: registry (which
    /// nodes exist) and CreateContext (owner and variables of one run). The base class cancels running graphs
    /// when the component is disabled or destroyed. Select an enemy in the Hierarchy during play to watch its
    /// graph at work.
    /// </para>
    /// <para>
    /// EnemyTurn グラフを実行する。このグラフは敵全員が共有し、違うのは差し込む「性格」(temper)だけ。
    /// 敵は 1 体ずつプレハブになっていて、見た目、武器、性格を変えられる。
    /// </para>
    /// <para>
    /// グラフを実行するコンポーネントは GraphComponentBase を派生し、registry(使えるノード)と CreateContext
    /// (実行 1 回分の owner と変数)を用意する。無効化や破棄のときは、実行中のグラフを基底クラスがキャンセルする。
    /// 再生中に Hierarchy で敵を選ぶと、グラフが動く様子を見られる。
    /// </para>
    /// </summary>
    [RequireComponent(typeof(Fighter))]
    public sealed class Enemy : GraphComponentBase
    {
        [Tooltip("The graph that decides how this enemy behaves")]
        [SerializeField] GraphRuntimeAsset temper;
        [SerializeField] WeaponKind weapon;
        [SerializeField] int health = 2;
        [Tooltip("Shown at the start of a stage")]
        [SerializeField] string hint;

        public Fighter fighter { get; private set; }
        public Fighter player { get; private set; }
        /// <summary>The colored name and the hint.</summary>
        public string introduction
        {
            get
            {
                var color = Color.Lerp(fighter.color, Color.white, 0.3f);
                return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{name}</color>  {hint}";
            }
        }

        // The nodes and types available to the graphs of this component.
        // このコンポーネントのグラフで使えるノードと型。
        protected override NodeRegistry registry => TemperFlowSet.registry;

        public static Enemy Create(Enemy prefab, Fighter player, Vector3 position)
        {
            var fighter = Fighter.Create(prefab.GetComponent<Fighter>(), position, prefab.health);
            fighter.Hold(Weapon.Get(prefab.weapon));
            var enemy = fighter.GetComponent<Enemy>();
            enemy.fighter = fighter;
            enemy.player = player;
            return enemy;
        }

        /// <summary>
        /// <para>
        /// Repeats the graph: every run is one turn, from choosing what to do to finishing it or being
        /// interrupted. KnockOut destroys this object, which cancels the graph and ends the loop.
        /// </para>
        /// <para>
        /// グラフを繰り返し実行する。1 回の実行が 1 つの行動で、最後まで終えるか、中断されるまで続く。
        /// KnockOut がこのオブジェクトを破棄すると、グラフがキャンセルされ、繰り返しも終わる。
        /// </para>
        /// </summary>
        public async UniTaskVoid Live(GraphRuntimeAsset enemyTurn)
        {
            while (isActiveAndEnabled && RunGraph(enemyTurn) is { } turn)
            {
                // Awaiting the task tells how the graph ended: Completed, Cancelled or Faulted.
                // task を await すると、グラフの終わり方(完了、キャンセル、エラー)が分かる。
                var result = await turn.task;
                if (result.status != GraphStatus.Completed) return;
                await UniTask.WaitForSeconds(0.2f, cancellationToken: destroyCancellationToken);
            }
        }

        protected override GraphContext CreateContext()
        {
            // Called for every run. The base class sets this component as context.owner.
            // 実行のたびに呼ばれる。基底クラスが、このコンポーネントを context.owner に設定する。
            var context = base.CreateContext();
            // A graph is a type in Dynein, so a variable can hold an instance of another graph. EnemyTurn runs
            // whatever is in its variable "temper", and here we choose what that is. Variables that are not
            // set here, such as hitWatch, keep the default value from the Blackboard.
            // Dynein ではグラフも型なので、変数に別のグラフのインスタンスを入れられる。EnemyTurn は変数 temper の中身を実行する。
            // 何を入れるかを、ここで決めている。hitWatch など、ここで設定しない変数は Blackboard の既定値になる。
            var definition = GraphDefinitionCache.Get(temper, registry);
            context.SetVariable("temper", new GraphObject(definition, context));
            return context;
        }
    }
}
