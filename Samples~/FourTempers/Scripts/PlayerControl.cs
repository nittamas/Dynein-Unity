using Cysharp.Threading.Tasks;
using UnityEngine;
#if HAS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace FourTempers
{
    /// <summary>Lets a person control a Fighter. No Dynein here: the player is not a graph.</summary>
    [RequireComponent(typeof(Fighter))]
    public sealed class PlayerControl : MonoBehaviour
    {
        const float speed = 6f;

        public int swingsLeft { get; private set; }

        Fighter fighter;
        bool busy;

        void Awake() => fighter = GetComponent<Fighter>();

        /// <summary>A pan is slammed on the floor, which it survives only three times.</summary>
        public void TakePan()
        {
            swingsLeft = 3;
            fighter.Hold(Weapon.Get(WeaponKind.FryingPan));
            Toy.Pop("PAN!", transform.position, Color.white);
            Toy.Tune("cegC", 0.07f);
        }

        void Update()
        {
            if (fighter.isDefeated)
            {
                if (!busy) FallDown().Forget();
                return;
            }
            var (move, action) = ReadInput();
            var direction = Vector3.ClampMagnitude(new Vector3(move.x, 0, move.y), 1f);
            fighter.Walk(direction, busy ? speed * 0.2f : speed);
            if (action && !busy && fighter.isArmed) Slam().Forget();
        }

        async UniTaskVoid Slam()
        {
            var cancel = destroyCancellationToken;
            busy = true;
            swingsLeft--;
            await fighter.WindUp(0.12f, null, cancel);
            fighter.DentWeapon();
            await fighter.Strike(cancel);
            if (swingsLeft == 0) fighter.BreakWeapon();
            await UniTask.WaitForSeconds(0.16f, cancellationToken: cancel);
            busy = false;
        }

        async UniTaskVoid FallDown()
        {
            busy = true;
            fighter.Stop();
            await fighter.KnockOut(destroyCancellationToken);
        }

        static (Vector2 move, bool action) ReadInput()
        {
#if HAS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var move = Vector2.zero;
            bool action = false;
            if (Keyboard.current is { } keys)
            {
                float Axis(bool negative, bool positive) => (positive ? 1f : 0f) - (negative ? 1f : 0f);
                move.x = Axis(keys.aKey.isPressed || keys.leftArrowKey.isPressed, keys.dKey.isPressed || keys.rightArrowKey.isPressed);
                move.y = Axis(keys.sKey.isPressed || keys.downArrowKey.isPressed, keys.wKey.isPressed || keys.upArrowKey.isPressed);
                action = keys.spaceKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame;
            }
            if (Gamepad.current is { } pad)
            {
                move += pad.leftStick.ReadValue();
                action |= pad.buttonSouth.wasPressedThisFrame;
            }
            return (move, action);
#else
            return (new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return));
#endif
        }
    }

    /// <summary>A frying pan that falls from the sky and floats until it is picked up.</summary>
    public sealed class Pan : MonoBehaviour
    {
        const float floating = 1.1f;

        PlayerControl player;
        Transform model;
        float height = 14f, fallSpeed;

        public static Pan Drop(Vector3 position, PlayerControl player)
        {
            var pan = new GameObject("Frying Pan").AddComponent<Pan>();
            pan.player = player;
            pan.transform.position = position + Vector3.up * pan.height;
            pan.model = new GameObject("Model").transform;
            pan.model.SetParent(pan.transform, false);
            pan.model.localPosition = Vector3.back * 1.2f;
            Weapon.Get(WeaponKind.FryingPan).Build(pan.model);
            pan.transform.localScale = Vector3.one * 1.25f;
            return pan;
        }

        void Update()
        {
            fallSpeed += 40f * Time.deltaTime;
            height -= fallSpeed * Time.deltaTime;
            if (height < floating)
            {
                height = floating;
                if (fallSpeed > 3f) Toy.Beep(900, 700, 0.1f);
                fallSpeed *= fallSpeed > 3f ? -0.45f : 0f;
            }
            var position = transform.position;
            position.y = height + Mathf.Sin(Time.time * 3f) * 0.15f;
            transform.position = position;
            // Shows its inside to the camera, handle down, and rocks gently.
            var camera = Camera.main.transform;
            transform.rotation = Quaternion.LookRotation(camera.up + camera.right * 0.7f, -camera.forward)
                * Quaternion.Euler(Mathf.Sin(Time.time * 2.1f) * 10f, Mathf.Sin(Time.time * 1.6f) * 8f, 0);

            var way = player != null ? player.transform.position - position : Vector3.positiveInfinity;
            way.y = 0;
            if (height > 2f || way.magnitude > 1.2f) return;
            player.TakePan();
            Destroy(gameObject);
        }
    }
}
