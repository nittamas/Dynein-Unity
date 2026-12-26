using System.Collections.Generic;
using UnityEngine;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// The arena, drawn as text: four rooms, joined by corridors that only one fighter fits through. There is
    /// always more than one way to go, so nobody is safe from being outflanked. The way to go is measured in
    /// steps along the corridors, not through walls.
    /// </para>
    /// <para>
    /// 文字で描いた闘技場。4 つの部屋を、1 人分の幅の通路がつないでいる。どこにいても道が 2 つ以上あるので、
    /// 回り込まれる危険がある。道のりは壁を抜けず、通路に沿った歩数で測る。
    /// </para>
    /// </summary>
    public static class Arena
    {
        const float cellSize = 1.6f;

        // P: player, 1-4: enemies, #: wall
        static readonly string[] map =
        {
            "###################",
            "#....#.......#....#",
            "#.1....##.##....2.#",
            "#....#.......#....#",
            "##.###.#####.###.##",
            "#........4........#",
            "##.###.#####.###.##",
            "#....#.......#....#",
            "#.P....##.##....3.#",
            "#....#.......#....#",
            "###################",
        };

        static readonly Vector2Int[] directions = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
        static readonly Dictionary<Vector2Int, int[,]> distances = new();

        public static Vector3 playerStart => Find('P');
        public static Vector3[] enemyStarts => new[] { Find('2'), Find('1'), Find('3'), Find('4') };

        static int width => map[0].Length;
        static int height => map.Length;

        public static void Build()
        {
            var root = new GameObject("Arena").transform;
            Block("Floor", root, Vector3.down * 0.5f, new(width * cellSize, 1f, height * cellSize), new Color(0.33f, 0.5f, 0.45f));

            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var cell = new Vector2Int(x, y);
                if (!IsWall(cell))
                {
                    // Checkered tiles
                    if ((x + y) % 2 == 0) Toy.Part(PrimitiveType.Cube, root, Center(cell), new(cellSize, 0.02f, cellSize), new Color(0.38f, 0.56f, 0.5f));
                    continue;
                }
                // Heights and colors vary a little from wall to wall.
                float tall = 0.7f + (x * 7 + y * 13) % 5 * 0.05f;
                var color = Color.Lerp(new(0.38f, 0.3f, 0.6f), new(0.48f, 0.4f, 0.7f), (x * 5 + y * 3) % 4 / 3f);
                Block("Wall", root, Center(cell) + Vector3.up * tall / 2f, new(cellSize, tall, cellSize), color);
            }
        }

        /// <summary>A cube with a collider.</summary>
        static void Block(string name, Transform parent, Vector3 center, Vector3 scale, Color color)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetParent(parent);
            block.transform.position = center;
            block.transform.localScale = scale;
            Toy.Paint(block, color);
        }

        // ------------------------------------------------------------
        // Questions about places
        // ------------------------------------------------------------

        public static bool IsWall(Vector3 position) => IsWall(CellAt(position));

        /// <summary>Whether a straight line of the given width stays free of walls.</summary>
        public static bool IsClear(Vector3 from, Vector3 to, float halfWidth = 0.4f)
        {
            var way = to - from;
            way.y = 0;
            var side = Vector3.Cross(Vector3.up, way.normalized) * halfWidth;
            int samples = Mathf.CeilToInt(way.magnitude / 0.2f);
            for (int i = 1; i < samples; i++)
            {
                var point = from + way * i / samples;
                if (IsWall(point + side) || IsWall(point - side)) return false;
            }
            return true;
        }

        /// <summary>Where to walk now in order to arrive by the shortest way.</summary>
        public static Vector3 NextStep(Vector3 from, Vector3 to)
        {
            if (IsClear(from, to)) return to;
            var steps = DistancesFrom(CellAt(to));
            var here = CellAt(from);
            var best = here;
            foreach (var direction in directions)
            {
                var next = here + direction;
                if (!IsWall(next) && steps[next.x, next.y] < steps[best.x, best.y]) best = next;
            }
            return Center(best);
        }

        /// <summary>Follows a heading, turning with the corridor, for a number of cells.</summary>
        public static Vector3 Ahead(Vector3 position, Vector3 heading, int cells)
        {
            var cell = CellAt(position);
            if (heading == Vector3.zero) return position;
            var direction = Mathf.Abs(heading.x) > Mathf.Abs(heading.z)
                ? new Vector2Int((int)Mathf.Sign(heading.x), 0) : new Vector2Int(0, -(int)Mathf.Sign(heading.z));
            for (int i = 0; i < cells; i++)
            {
                if (IsWall(cell + direction))
                {
                    var left = new Vector2Int(direction.y, -direction.x);
                    direction = !IsWall(cell + left) ? left : -left;
                    if (IsWall(cell + direction)) break;
                }
                cell += direction;
            }
            return Center(cell);
        }

        /// <summary>The place farthest from the threat among those that can be reached before the threat.</summary>
        public static Vector3 SafestPlace(Vector3 position, Vector3 threat)
        {
            var mine = DistancesFrom(CellAt(position));
            var theirs = DistancesFrom(CellAt(threat));
            var best = CellAt(position);
            foreach (var cell in Floor())
            {
                if (mine[cell.x, cell.y] >= theirs[cell.x, cell.y]) continue;
                int gain = theirs[cell.x, cell.y] - theirs[best.x, best.y];
                if (gain > 0 || (gain == 0 && mine[cell.x, cell.y] < mine[best.x, best.y])) best = cell;
            }
            return Center(best);
        }

        public static Vector3 RandomPlace() => PlaceAwayFrom(Vector3.positiveInfinity);

        public static Vector3 PlaceAwayFrom(Vector3 position)
        {
            var candidates = new List<Vector2Int>();
            foreach (var cell in Floor())
                if (Vector3.Distance(Center(cell), position) > cellSize * 5) candidates.Add(cell);
            return Center(candidates[Random.Range(0, candidates.Count)]);
        }

        // ------------------------------------------------------------
        // Cells
        // ------------------------------------------------------------

        static bool IsWall(Vector2Int cell)
            => cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height || map[cell.y][cell.x] == '#';

        static Vector3 Center(Vector2Int cell)
            => new((cell.x - (width - 1) / 2f) * cellSize, 0, ((height - 1) / 2f - cell.y) * cellSize);

        static Vector2Int CellAt(Vector3 position)
            => new(Mathf.RoundToInt(position.x / cellSize + (width - 1) / 2f), Mathf.RoundToInt((height - 1) / 2f - position.z / cellSize));

        static IEnumerable<Vector2Int> Floor()
        {
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (map[y][x] != '#') yield return new Vector2Int(x, y);
        }

        static Vector3 Find(char mark)
        {
            foreach (var cell in Floor()) if (map[cell.y][cell.x] == mark) return Center(cell);
            return Vector3.zero;
        }

        /// <summary>Steps to every cell. The arena never changes, so each answer is computed only once.</summary>
        static int[,] DistancesFrom(Vector2Int start)
        {
            if (distances.TryGetValue(start, out var steps)) return steps;
            steps = new int[width, height];
            for (int x = 0; x < width; x++) for (int y = 0; y < height; y++) steps[x, y] = 999;
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            steps[start.x, start.y] = 0;
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var direction in directions)
                {
                    var next = cell + direction;
                    if (IsWall(next) || steps[next.x, next.y] != 999) continue;
                    steps[next.x, next.y] = steps[cell.x, cell.y] + 1;
                    queue.Enqueue(next);
                }
            }
            return distances[start] = steps;
        }
    }
}
