using System;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// Shapes, words and sounds. Everything is made from primitives and computed at run time, so the sample
    /// needs no models, textures or audio files.
    /// </para>
    /// <para>
    /// 形、文字、音。すべてプリミティブと計算で実行時に作るので、モデルやテクスチャ、音声ファイルは要らない。
    /// </para>
    /// </summary>
    public static class Toy
    {
        /// <summary>Read by Game, which freezes the time and shakes the camera.</summary>
        public static float freezeUntil, shake;

        public static void Impact(float freezeSeconds, float shakeAmount)
        {
            freezeUntil = Time.unscaledTime + freezeSeconds;
            shake = Mathf.Max(shake, shakeAmount);
        }

        /// <summary>The material of everything made at run time. Without it, primitives keep their own.</summary>
        public static Material material;

        public static void Paint(GameObject target, Color color)
        {
            if (material != null) target.GetComponent<Renderer>().sharedMaterial = material;
            target.AddComponent<Paint>().Set(color);
        }

        /// <summary>A primitive without a collider.</summary>
        public static Transform Part(PrimitiveType shape, Transform parent, Vector3 position, Vector3 scale, Color color)
        {
            var part = GameObject.CreatePrimitive(shape);
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            Paint(part, color);
            return part.transform;
        }

        /// <summary>
        /// <para>
        /// Marks an area on the floor. Returns the inner fan: scale it from 0 to 1 to fill the area, and
        /// destroy its parent to remove both.
        /// </para>
        /// <para>
        /// 床に範囲を示す。戻り値は内側の扇形で、0 から 1 へ拡大すると範囲が埋まる。消すときは親ごと破棄する。
        /// </para>
        /// </summary>
        public static Transform Fan(Transform owner, float reach, float angle)
        {
            var root = new GameObject("Warning").transform;
            root.SetParent(owner, false);
            Sheet(root, 0f, reach, angle, new Color(1f, 0.75f, 0.45f), 0.03f);
            return Sheet(root, 0f, reach, angle, new Color(1f, 0.3f, 0.2f), 0.05f);
        }

        /// <summary>A heavy blow on the floor: a ring runs outward and shows how far it reaches.</summary>
        public static void Shockwave(Vector3 position, float reach)
        {
            var ring = Sheet(null, reach * 0.72f, reach, 360f, new Color(1f, 0.95f, 0.75f), 0.07f);
            ring.position += position;
            ring.gameObject.AddComponent<Fleeting>().Grow(0.22f);
            Scatter(position, new Color(0.55f, 0.72f, 0.65f));
            shake = Mathf.Max(shake, 0.35f);
            Beep(170, 45, 0.2f);
        }

        /// <summary>A flat piece of a ring (or of a disc, when inner is 0) that faces up.</summary>
        static Transform Sheet(Transform parent, float inner, float outer, float angle, Color color, float height)
        {
            const int segments = 32;
            var vertices = new Vector3[(segments + 1) * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                var direction = Quaternion.Euler(0, angle * ((float)i / segments - 0.5f), 0) * Vector3.forward;
                (vertices[i * 2], vertices[i * 2 + 1]) = (direction * inner, direction * outer);
                if (i == segments) break;
                int[] quad = { i * 2, i * 2 + 1, i * 2 + 3, i * 2, i * 2 + 3, i * 2 + 2 };
                quad.CopyTo(triangles, i * 6);
            }
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            var sheet = Part(PrimitiveType.Quad, parent, Vector3.up * height, Vector3.one, color);
            sheet.GetComponent<MeshFilter>().mesh = mesh;
            return sheet;
        }

        /// <summary>A word that jumps out and vanishes.</summary>
        public static void Pop(string text, Vector3 position, Color color, float seconds = 0.8f)
        {
            var word = new GameObject("Word").AddComponent<TextMesh>();
            word.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            word.GetComponent<MeshRenderer>().sharedMaterial = word.font.material;
            word.text = text;
            word.color = Color.Lerp(color, Color.white, 0.35f);
            word.fontSize = 80;
            word.fontStyle = FontStyle.Bold;
            word.characterSize = 0.13f;
            word.anchor = TextAnchor.MiddleCenter;
            word.transform.SetPositionAndRotation(position + Vector3.up * 2.4f, Camera.main.transform.rotation);
            word.gameObject.AddComponent<Fleeting>().Begin(seconds, Vector3.up * 0.8f, 0f, true);
        }

        public static void Scatter(Vector3 position, Color color)
        {
            for (int i = 0; i < 12; i++)
            {
                var direction = Quaternion.Euler(0, i * 30f, 0) * Vector3.forward;
                var piece = Part(PrimitiveType.Cube, null, position + direction * 0.5f + Vector3.up * 0.4f, Vector3.one * Random.Range(0.15f, 0.4f), color);
                var velocity = direction * Random.Range(2f, 6f) + Vector3.up * Random.Range(4f, 9f);
                piece.gameObject.AddComponent<Fleeting>().Begin(0.8f, velocity, 22f, false);
            }
        }

        /// <summary>A sliding tone.</summary>
        public static void Beep(float fromHertz, float toHertz, float seconds)
            => Play(seconds, t => (Mathf.Lerp(fromHertz, toHertz, t), 1f - t));

        /// <summary>A little melody. Letters are notes, capitals an octave higher, anything else is a rest.</summary>
        public static void Tune(string notes, float noteSeconds = 0.09f)
            => Play(notes.Length * noteSeconds, t =>
            {
                char note = notes[(int)(t * notes.Length)];
                int semitone = "c.d.ef.g.a.b".IndexOf(char.ToLower(note));
                if (note == '.' || semitone < 0) return (0f, 0f);
                float hertz = 523f * Mathf.Pow(2f, semitone / 12f + (char.IsUpper(note) ? 1 : 0));
                return (hertz, 1f - 0.7f * Mathf.Repeat(t * notes.Length, 1f));
            });

        /// <summary>Computes a sound on the spot from its pitch and volume over time (0 to 1).</summary>
        static void Play(float seconds, Func<float, (float hertz, float volume)> shape)
        {
            const int rate = 22050;
            var samples = new float[(int)(rate * seconds)];
            float phase = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                var (hertz, volume) = shape((float)i / samples.Length);
                phase += hertz / rate;
                samples[i] = (Mathf.Repeat(phase, 1f) < 0.5f ? 0.12f : -0.12f) * volume;
            }
            var source = new GameObject("Beep").AddComponent<AudioSource>();
            source.clip = AudioClip.Create("Beep", samples.Length, 1, rate, false);
            source.clip.SetData(samples, 0);
            source.Play();
            Object.Destroy(source.clip, seconds + 0.2f);
            Object.Destroy(source.gameObject, seconds + 0.2f);
        }
    }

    /// <summary>Exists for a moment: flies and shrinks, or grows in place.</summary>
    sealed class Fleeting : MonoBehaviour
    {
        float seconds, age, gravity;
        bool popsIn, grows;
        Vector3 velocity, fullScale;

        public void Begin(float seconds, Vector3 velocity, float gravity, bool popsIn)
        {
            (this.seconds, this.velocity, this.gravity, this.popsIn) = (seconds, velocity, gravity, popsIn);
            fullScale = transform.localScale;
            Update();
            Destroy(gameObject, seconds);
        }

        public void Grow(float seconds)
        {
            grows = true;
            Begin(seconds, Vector3.zero, 0f, false);
        }

        void Update()
        {
            age += Time.deltaTime;
            float t = age / seconds;
            velocity += Vector3.down * (gravity * Time.deltaTime);
            transform.position += velocity * Time.deltaTime;
            float scale = grows ? Mathf.Sqrt(t) : Mathf.Clamp01((1f - t) * 4f);
            // Overshoot, then settle.
            if (popsIn) scale *= Mathf.Min(age * 12f, 1f) + Mathf.Max(0f, 0.5f - age * 3f);
            transform.localScale = fullScale * scale;
        }
    }
}
