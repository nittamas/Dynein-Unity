using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using Dynein;
using UnityEngine;
using UnityEngine.Rendering;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// Runs the PlayStage graph over and over, and provides what its nodes need. The order of events (start,
    /// clear, game over) is written in the graph, not here. It shows how values go into a graph
    /// (CreateContext) and come back out of it (PlayStages).
    /// </para>
    /// <para>
    /// PlayStage グラフを繰り返し実行し、そのノードが使う機能を提供する。開始、クリア、ゲームオーバーという流れは、ここではなくグラフに書いてある。
    /// グラフに値を渡す方法(CreateContext)と、結果を受け取る方法(PlayStages)の例でもある。
    /// </para>
    /// </summary>
    public sealed class Game : GraphComponentBase
    {
        [SerializeField] GraphRuntimeAsset playStage;
        [SerializeField] GraphRuntimeAsset enemyTurn;
        [Tooltip("Open the prefabs to change how the characters look")]
        [SerializeField] Fighter playerPrefab;
        [SerializeField] int maxHealth = 4;
        [SerializeField] Enemy[] enemyPrefabs;
        [Tooltip("Materials of all shapes, by render pipeline. A build contains them only because they are referenced here.")]
        [SerializeField] Material urpMaterial, builtInMaterial;
        [Tooltip("Enemies of each stage, as indices into Enemy Prefabs")]
        [SerializeField] string[] stages = { "0", "01", "12", "23", "0123" };

        public Fighter player { get; private set; }
        public bool isLastStage => stage == stages.Length;
        public int enemyCount => alive.Count(enemy => enemy != null);
        public bool panInPlay => pan != null || player.isArmed;

        protected override NodeRegistry registry => TemperFlowSet.registry;

        readonly List<Enemy> alive = new();
        PlayerControl control;
        Pan pan;
        int stage = 1;
        string banner = "", hints = "";
        Vector3 cameraPosition;

        protected override void Start()
        {
            base.Start();
            // Statics survive from the last play when the domain is not reloaded.
            Toy.freezeUntil = Toy.shake = 0f;
            cameraPosition = Camera.main.transform.position;
            Toy.material = GraphicsSettings.currentRenderPipeline != null ? urpMaterial : builtInMaterial;
            Arena.Build();
            PlayStages().Forget();
        }

        async UniTaskVoid PlayStages()
        {
            while (RunGraph(playStage) is { } run)
            {
                var result = await run.task;
                if (result.status != GraphStatus.Completed) return;
                // The graph leaves its answer in a variable: the stage to play next.
                // グラフは答えを変数に残す。ここでは、次に遊ぶステージの番号。
                stage = run.context.GetVariable("stage", 1);
            }
        }

        protected override GraphContext CreateContext()
        {
            var context = base.CreateContext();
            // Replaces the default value of the variable "stage" in the Blackboard.
            // Blackboard にある変数 stage の既定値を、この値で置き換える。
            context.SetVariable("stage", stage);
            return context;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Time.timeScale = 1f;
        }

        // ------------------------------------------------------------
        // Called by the nodes in Dynein/GameNodes.cs
        // ------------------------------------------------------------

        public async UniTask StartStage(int number, CancellationToken cancel)
        {
            foreach (var enemy in alive) if (enemy != null) Destroy(enemy.gameObject);
            alive.Clear();
            if (pan != null) Destroy(pan.gameObject);

            if (player != null) Destroy(player.gameObject);
            player = Fighter.Create(playerPrefab, Arena.playerStart, maxHealth);
            control = player.GetComponent<PlayerControl>();

            foreach (char index in stages[number - 1])
            {
                var enemy = Enemy.Create(enemyPrefabs[index - '0'], player, Arena.enemyStarts[alive.Count]);
                alive.Add(enemy);
                hints += enemy.introduction + "\n";
            }
            await ShowBanner($"STAGE {number}", 2.8f, cancel);
            hints = "";
            foreach (var enemy in alive) enemy.Live(enemyTurn).Forget();
        }

        public async UniTask ShowBanner(string text, float seconds, CancellationToken cancel)
        {
            banner = text;
            try { await UniTask.WaitForSeconds(seconds, cancellationToken: cancel); }
            finally { banner = ""; }
        }

        public void DropPan()
        {
            if (!panInPlay) pan = Pan.Drop(Arena.PlaceAwayFrom(player.transform.position), control);
        }

        // ------------------------------------------------------------
        // Presentation
        // ------------------------------------------------------------

        void Update()
        {
            // A blow freezes the game for a few frames and shakes the camera.
            Time.timeScale = Time.unscaledTime < Toy.freezeUntil ? 0.03f : 1f;
            Toy.shake = Mathf.MoveTowards(Toy.shake, 0f, Time.unscaledDeltaTime * 1.5f);
            Camera.main.transform.position = cameraPosition + Random.insideUnitSphere * Toy.shake;
        }

        void OnGUI()
        {
            float unit = Screen.height / 100f;
            if (player != null)
            {
                string hearts = new string('\u2665', player.health) + new string('\u2661', maxHealth - player.health);
                Label(new Rect(3 * unit, 1 * unit, 60 * unit, 7 * unit), hearts, 5.5f, new Color(1f, 0.4f, 0.4f), TextAnchor.MiddleLeft);
                string hint = player.isArmed ? $"Space: BONK!  ({control.swingsLeft} left)" : "Arrows / WASD: move    Get the frying pan!";
                Label(new Rect(0, 1 * unit, Screen.width - 3 * unit, 7 * unit), hint, 3f, Color.white, TextAnchor.MiddleRight);
            }
            if (banner != "") Label(new Rect(0, 28 * unit, Screen.width, 20 * unit), banner, 13f, new Color(1f, 0.9f, 0.4f), TextAnchor.MiddleCenter);
            if (hints != "") Label(new Rect(0, 48 * unit, Screen.width, 40 * unit), hints, 4.5f, Color.white, TextAnchor.UpperCenter);
        }

        static void Label(Rect rect, string text, float size, Color color, TextAnchor anchor)
        {
            int pixels = Mathf.RoundToInt(size * Screen.height / 100f);
            var style = new GUIStyle(GUI.skin.label) { fontSize = pixels, fontStyle = FontStyle.Bold, alignment = anchor, richText = true };
            var shadow = new Rect(rect.x + pixels * 0.06f, rect.y + pixels * 0.06f, rect.width, rect.height);
            style.normal.textColor = style.hover.textColor = new Color(0.1f, 0.1f, 0.15f);
            GUI.Label(shadow, Regex.Replace(text, "</?color[^>]*>", ""), style);
            style.normal.textColor = style.hover.textColor = color;
            GUI.Label(rect, text, style);
        }
    }
}
