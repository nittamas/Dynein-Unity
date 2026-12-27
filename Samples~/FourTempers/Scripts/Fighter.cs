using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FourTempers
{
    /// <summary>
    /// <para>
    /// The body shared by the player and the enemies: walking, fighting, and exaggerated animation. It decides
    /// nothing by itself. Actions that take time are async methods, so a Dynein node can simply await them,
    /// and canceling them always leaves the body in a tidy state.
    /// </para>
    /// <para>
    /// プレイヤーと敵に共通の体。歩く、戦う、大げさに動く。何をするかは自分では決めない。時間のかかる動作は async メソッドなので、
    /// Dynein のノードからは await するだけでよい。途中でキャンセルしても、体は必ずきちんとした状態に戻る。
    /// </para>
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class Fighter : MonoBehaviour
    {
        static readonly List<Fighter> all = new();
        static readonly string[] hitWords = { "BONK!", "WHAP!", "CLONK!", "BOING!" };

        // Set in the prefab. The animation moves and scales the body, the weapon goes into the hand.
        [SerializeField] Transform body, hand;
        [SerializeField, Tooltip("Scale of the body")] float size = 1f;
        /// <summary>Color of its name, words and smoke. The parts have colors of their own.</summary>
        [field: SerializeField] public Color color { get; private set; } = Color.white;

        public int health { get; private set; }
        public Weapon weapon { get; private set; }
        /// <summary>Raised by a hit; whoever reacts to the hit lowers it.</summary>
        public bool wasHit { get; set; }
        public bool isDefeated => health <= 0;
        public bool isArmed => weapon != null;
        /// <summary>Direction of travel, or zero while standing.</summary>
        public Vector3 heading => walk.normalized;
        /// <summary>A blow leaves a fighter wide awake for a while.</summary>
        public bool isAlarmed => Time.time < safeUntil + 1.5f;

        CharacterController controller;
        Fighter launcher;
        Vector3 walk, push, handPose, currentHand;
        float safeUntil;
        float squash = 1f, squashSpeed, step, tilt, handSpeed = 12f;

        /// <summary>Brings a fighter from a prefab into the arena.</summary>
        public static Fighter Create(Fighter prefab, Vector3 position, int health)
        {
            var fighter = Instantiate(prefab, position, Quaternion.Euler(0, 180, 0));
            fighter.name = prefab.name;
            fighter.health = health;
            fighter.Hold(null); // The prefab may have been made while a weapon was in the hand.
            return fighter;
        }

        void Awake() => controller = GetComponent<CharacterController>();
        void OnEnable() => all.Add(this);
        void OnDisable() => all.Remove(this);

        // ------------------------------------------------------------
        // Movement
        // ------------------------------------------------------------

        public void Walk(Vector3 direction, float speed)
        {
            walk = direction * speed;
            if (direction != Vector3.zero) Face(transform.position + direction);
        }

        /// <summary>Takes the shortest way through the arena.</summary>
        public void WalkTo(Vector3 destination, float speed)
        {
            var way = Arena.NextStep(transform.position, destination) - transform.position;
            way.y = 0;
            Walk(way.magnitude < 0.1f ? Vector3.zero : way.normalized, speed);
        }

        public void Stop() => walk = Vector3.zero;

        public void Face(Vector3 point)
        {
            var direction = point - transform.position;
            direction.y = 0;
            if (direction == Vector3.zero) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(direction), 1f - Mathf.Exp(-18f * Time.deltaTime));
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            bool flying = push.magnitude > 9f;
            if (hit.collider.TryGetComponent(out Fighter other))
            {
                // A flying body bowls over everyone but the one who sent it flying. A walking body only
                // shoves whoever stands in the way, so that nobody can block a corridor for good.
                if (flying && other != launcher) other.TakeHit(transform.position, push.magnitude, launcher);
                else if (walk != Vector3.zero && other.push.magnitude < 3f) other.push = walk.normalized * 3f;
            }
            else if (flying && Mathf.Abs(hit.normal.y) < 0.5f)
            {
                push = Vector3.Reflect(push, hit.normal) * 0.75f;
                Bounce(-6f);
                Toy.Beep(260, 160, 0.06f);
            }
        }

        // ------------------------------------------------------------
        // Fighting
        // ------------------------------------------------------------

        public void Hold(Weapon newWeapon)
        {
            for (int i = hand.childCount - 1; i >= 0; i--) Destroy(hand.GetChild(i).gameObject);
            weapon = newWeapon;
            if (weapon == null) return;
            weapon.Build(hand);
            MoveHand(weapon.rest, 12f);
        }

        public void BreakWeapon()
        {
            Toy.Pop("CRACK!", transform.position, Color.white);
            Toy.Scatter(transform.position + transform.forward * weapon.ahead, new Color(0.2f, 0.2f, 0.24f));
            Toy.Beep(700, 90, 0.3f);
            Hold(null);
        }

        /// <summary>Bends the weapon a little more with every blow.</summary>
        public void DentWeapon()
        {
            for (int i = 1; i < hand.childCount; i++)
            {
                hand.GetChild(i).localRotation *= Quaternion.Euler(-14f, 0, 20f);
                hand.GetChild(i).localScale *= 0.93f;
            }
        }

        /// <summary>
        /// <para>
        /// Raises the weapon. With a target, also shows on the floor where the blow will land and follows the
        /// target at first; halfway through the direction is fixed, which is the time to dodge.
        /// </para>
        /// <para>
        /// 武器を振りかぶる。target があれば、攻撃が当たる範囲を床に示し、最初のうちは target の方を向き続ける。
        /// 半分を過ぎると向きが固定されるので、そこが避けるタイミングになる。
        /// </para>
        /// </summary>
        public async UniTask WindUp(float seconds, Fighter target, CancellationToken cancel)
        {
            var warning = target != null ? Toy.Fan(transform, weapon.reach, weapon.angle) : null;
            try
            {
                MoveHand(weapon.raised, Mathf.Max(9f, 3f / seconds));
                for (float t = 0; t < 1f; t += Time.deltaTime / seconds)
                {
                    if (target != null)
                    {
                        if (t < 0.5f) Face(target.transform.position);
                        warning.localScale = new Vector3(t, 1f, t);
                    }
                    squash = 1f - 0.25f * t + Mathf.Sin(Time.time * 60f) * 0.03f * t;
                    await UniTask.Yield(cancel);
                }
            }
            finally
            {
                if (warning != null) Destroy(warning.parent.gameObject);
                if (weapon != null) MoveHand(weapon.rest, 8f);
            }
        }

        /// <summary>Attacks everyone in reach, friend or foe. Returns whether anyone was hit.</summary>
        public async UniTask<bool> Strike(CancellationToken cancel)
        {
            try
            {
                MoveHand(weapon.swung, 40f);
                Bounce(8f);
                Toy.Beep(200, 500, 0.08f);
                if (weapon.flies) return await FlyWeapon(cancel);

                if (weapon.slams) Toy.Shockwave(attackCenter, weapon.reach);
                bool hit = false;
                foreach (var other in all.ToArray())
                    if (other != this && InReach(other)) hit |= other.TakeHit(transform.position, weapon.power, this);
                await UniTask.WaitForSeconds(0.18f, cancellationToken: cancel);
                return hit;
            }
            finally
            {
                if (weapon != null) MoveHand(weapon.rest, 8f);
            }
        }

        Vector3 attackCenter => transform.position + transform.forward * weapon.ahead;

        bool InReach(Fighter other)
        {
            var way = other.transform.position - attackCenter;
            way.y = 0;
            // Reach is measured to the edge of the other body, and anything this close is hit at any angle.
            float distance = way.magnitude - 0.4f;
            float halfAngle = weapon.angle / 2f + Mathf.Atan2(0.4f, way.magnitude) * Mathf.Rad2Deg;
            return distance <= weapon.reach && Vector3.Angle(transform.forward, way) <= halfAngle
                && Arena.IsClear(transform.position, other.transform.position, 0.05f);
        }

        async UniTask<bool> FlyWeapon(CancellationToken cancel)
        {
            var flying = new GameObject("Flying Weapon").transform;
            weapon.Build(flying);
            hand.gameObject.SetActive(false);
            try
            {
                bool hit = false, returning = false;
                var direction = transform.forward;
                var position = transform.position;
                var touched = new HashSet<Fighter> { this };
                for (float flown = 0; ; )
                {
                    float move = 12f * Time.deltaTime;
                    if (!returning)
                    {
                        flown += move;
                        returning = flown > weapon.reach || Arena.IsWall(position + direction * 0.4f);
                        if (returning) touched = new HashSet<Fighter> { this }; // It can hit again on the way back.
                        else position += direction * move;
                    }
                    else
                    {
                        position = Vector3.MoveTowards(position, transform.position, move);
                        if (Vector3.Distance(position, transform.position) < 0.4f) return hit;
                    }
                    flying.position = position + Vector3.up * 0.7f;
                    flying.Rotate(0, 1300f * Time.deltaTime, 0);
                    foreach (var other in all.ToArray())
                        if (Vector3.Distance(position, other.transform.position) < 0.75f && touched.Add(other)) hit |= other.TakeHit(position, weapon.power, this);
                    await UniTask.Yield(cancel);
                }
            }
            finally
            {
                if (flying != null) Destroy(flying.gameObject);
                if (hand != null) hand.gameObject.SetActive(true);
            }
        }

        /// <summary>Returns false while nothing can hurt it.</summary>
        public bool TakeHit(Vector3 from, float power, Fighter by)
        {
            if (Time.time < safeUntil || isDefeated) return false;
            health--;
            wasHit = true;
            var away = transform.position - from;
            away.y = 0;
            push = away.normalized * power;
            launcher = by;
            safeUntil = Time.time + 1.2f;
            squash = 0.35f;
            Toy.Pop(hitWords[Random.Range(0, hitWords.Length)], transform.position, new Color(1f, 0.85f, 0.2f));
            Toy.Impact(isDefeated ? 0.16f : 0.08f, isDefeated ? 0.6f : 0.35f);
            Toy.Beep(420, 110, 0.18f);
            return true;
        }

        // ------------------------------------------------------------
        // Reactions
        // ------------------------------------------------------------

        /// <summary>Sees stars. A tumbling body also spins around.</summary>
        public async UniTask Dizzy(float seconds, bool tumble, CancellationToken cancel)
        {
            var stars = new GameObject("Stars").transform;
            stars.SetParent(transform, false);
            stars.localPosition = Vector3.up * 1.75f;
            for (int i = 0; i < 4; i++)
                Toy.Part(PrimitiveType.Cube, stars, Quaternion.Euler(0, i * 90, 0) * Vector3.forward * 0.55f, Vector3.one * 0.2f, new Color(1f, 0.9f, 0.2f));
            try
            {
                for (float t = 0; t < seconds; t += Time.deltaTime)
                {
                    stars.Rotate(0, 400f * Time.deltaTime, 0);
                    tilt = Mathf.Sin(t * 9f) * 22f;
                    if (tumble) transform.Rotate(0, Mathf.Lerp(1500f, 0f, t / seconds * 2f) * Time.deltaTime, 0);
                    await UniTask.Yield(cancel);
                }
            }
            finally
            {
                tilt = 0;
                if (stars != null) Destroy(stars.gameObject);
            }
        }

        /// <summary>Spins up into the sky, falls flat on the floor and goes up in smoke.</summary>
        public async UniTask KnockOut(CancellationToken cancel)
        {
            Stop();
            // Fly first: the last blow bowls others over, too.
            while (push.magnitude > 4f) await UniTask.Yield(cancel);
            controller.enabled = false;
            Toy.Beep(300, 1200, 0.5f);
            for (float t = 0; t < 1f; t += Time.deltaTime / 0.9f)
            {
                body.localPosition = Vector3.up * (Mathf.Sin(t * Mathf.PI) * 4f);
                transform.Rotate(0, 1400f * Time.deltaTime, 0);
                tilt = t * 720f;
                await UniTask.Yield(cancel);
            }
            tilt = 0;
            squash = 0.15f;
            squashSpeed = 0;
            Toy.Impact(0.05f, 0.4f);
            Toy.Pop("POOF!", transform.position, color);
            Toy.Scatter(transform.position, color);
            Toy.Beep(160, 50, 0.3f);
            body.gameObject.SetActive(false);
            await UniTask.WaitForSeconds(0.4f, cancellationToken: cancel);
        }

        // ------------------------------------------------------------
        // Animation
        // ------------------------------------------------------------

        /// <summary>Stretches (positive) or squashes (negative) the body, which then springs back.</summary>
        public void Bounce(float speed) => squashSpeed += speed;

        void MoveHand(Vector3 pose, float speed)
        {
            handPose = pose;
            handSpeed = speed;
        }

        void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.03f);
            push = Vector3.MoveTowards(push, Vector3.zero, 45f * dt);
            if (controller.enabled) controller.Move((walk * (push == Vector3.zero ? 1f : 0.2f) + push + Vector3.down * 5f) * dt);

            squashSpeed += (1f - squash) * 260f * dt - squashSpeed * 13f * dt;
            squash = Mathf.Clamp(squash + squashSpeed * dt, 0.3f, 1.7f);
            // Walk in little hops, swaying from foot to foot.
            step += walk.magnitude * dt * 2.4f;
            float hop = walk == Vector3.zero ? 0f : Mathf.Abs(Mathf.Sin(step));
            float sway = walk == Vector3.zero ? 0f : Mathf.Sin(step) * 6.5f;
            if (controller.enabled) body.localPosition = Vector3.up * (hop * 0.3f);
            float stretch = walk == Vector3.zero ? squash : squash * (0.92f + 0.16f * hop);
            float wide = 1f / Mathf.Sqrt(stretch);
            body.localScale = new Vector3(wide, stretch, wide) * size;
            body.localRotation = Quaternion.Euler(walk.magnitude * 3f + tilt * 0.3f, 0, sway + tilt);

            currentHand = Vector3.Lerp(currentHand, handPose, 1f - Mathf.Exp(-handSpeed * dt));
            hand.localRotation = Quaternion.Euler(0, currentHand.y, 0) * Quaternion.Euler(currentHand.x, 0, 0);
            hand.localPosition = new Vector3(0, 0.7f, currentHand.z);

            // Blink while nothing can hurt it.
            bool blink = !isDefeated && Time.time < safeUntil && Mathf.Repeat(Time.time * 14f, 1f) < 0.35f;
            if (!isDefeated) body.gameObject.SetActive(!blink);
        }
    }
}
