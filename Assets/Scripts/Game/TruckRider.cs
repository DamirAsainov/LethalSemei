using System.Collections.Generic;
using System.Linq;
using Mirror;
using UnityEngine;

namespace MangilikDays.Core
{
    /// <summary>
    /// Игрок в поездке: сидит на диване и трясётся → по прибытии высаживается,
    /// либо зажимает F, вылетает регдоллом и получает управление там, где остановился.
    /// Висит на сетевом игроке. В сценах без Камаза ничего не делает.
    /// </summary>
    public class TruckRider : NetworkBehaviour
    {
        public enum Ride { None, Seated, Jumping, Free }

        private const float HoldSeconds = 0.8f;
        private const float MaxLaunchSpeed = 25f;

        [SyncVar] private Ride ride;
        [SyncVar] private int seat;
        [SyncVar] private Vector3 launchVelocity;
        [SyncVar] private Vector3 exitPosition;
        [SyncVar] private Vector2 look; // x — вбок, y — вниз, градусы от взгляда прямо с дивана

        private Ride applied = Ride.None;
        private NetworkFirstPersonController controller;
        private Animator animator;
        private Rigidbody body;
        private Collider[] solid;       // коллайдеры, включённые у обычного игрока
        private Rigidbody[] bones;
        private Rigidbody hips;
        private Behaviour[] interactions; // тоже слушают F

        private float hold, lookYaw, lookPitch, jumpTime;
        private float lookSentAt;
        private Vector2 shownLook;
        private bool landedSent;
        private Vector3 cameraPosition;

        private NetworkTruck Truck => NetworkTruck.Instance;

        private void Awake()
        {
            controller = GetComponent<NetworkFirstPersonController>();
            animator = GetComponentInChildren<Animator>();
            body = GetComponent<Rigidbody>();
            solid = GetComponentsInChildren<Collider>(true).Where(c => c.enabled).ToArray();
            bones = GetComponentsInChildren<Rigidbody>(true).Where(r => r != body).ToArray();
            interactions = GetComponentsInChildren<PlayerInteraction>(true);

            Transform pelvis = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            hips = pelvis != null && pelvis.TryGetComponent(out Rigidbody found) ? found : bones.FirstOrDefault();
        }

        public override void OnStartServer()
        {
            if (Truck == null) return;

            seat = FreeSeat();
            if (Truck.Arrived) Exit(Truck.ExitPoint(seat));
            else ride = Ride.Seated;
            Apply(); // сразу, чтобы физика не успела толкнуть грузовик
        }

        public override void OnStartClient() => Apply();

        [Server]
        private int FreeSeat()
        {
            var taken = new HashSet<int>(NetworkServer.spawned.Values
                .Select(i => i.GetComponent<TruckRider>())
                .Where(r => r != null && r != this)
                .Select(r => r.seat));
            int free = 0;
            while (taken.Contains(free)) free++;
            return free; // shortcut: мест 3, четвёртый сядет поверх первого; добавить второй диван, если играют вчетвером
        }

        [Server]
        private void Exit(Vector3 position)
        {
            exitPosition = position;
            ride = Ride.Free;
        }

        [Command(channel = Channels.Unreliable)]
        private void CmdLook(Vector2 value)
        {
            if (float.IsFinite(value.x) && float.IsFinite(value.y)) look = ClampLook(value);
        }

        private static Vector2 ClampLook(Vector2 v) =>
            new Vector2(Mathf.Clamp(v.x, -110f, 110f), Mathf.Clamp(v.y, -60f, 60f));

        [Command]
        private void CmdJump(Vector3 velocity)
        {
            if (ride != Ride.Seated || Truck == null || Truck.Arrived) return;

            launchVelocity = SafeVelocity(velocity);
            ride = Ride.Jumping;
        }

        [Command]
        private void CmdLanded(Vector3 position)
        {
            if (ride != Ride.Jumping) return;

            // Мусор или телепорт через полкарты от клиента не принимаем
            if (!(Vector3.Distance(position, transform.position) < 200f)) position = transform.position;
            Exit(position);
        }

        private static Vector3 SafeVelocity(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z)
                ? Vector3.ClampMagnitude(v, MaxLaunchSpeed)
                : Vector3.zero;

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void SelfCheck()
        {
            Debug.Assert(SafeVelocity(new Vector3(float.NaN, 0f, 0f)) == Vector3.zero, "TruckRider: NaN");
            Debug.Assert(SafeVelocity(Vector3.up * 1000f).magnitude <= MaxLaunchSpeed + 0.01f, "TruckRider: clamp");
        }
#endif

        private void Update()
        {
            if (isServer && ride == Ride.Seated && Truck != null && Truck.Arrived)
                Exit(Truck.ExitPoint(seat));

            Apply();
            if (!isLocalPlayer) return;

            if (ride == Ride.Seated)
            {
                Vector2 aim = ClampLook(new Vector2(lookYaw + Input.GetAxis("Mouse X") * 2f, lookPitch - Input.GetAxis("Mouse Y") * 2f));
                lookYaw = aim.x;
                lookPitch = aim.y;
                if (Time.time - lookSentAt > 0.1f)
                {
                    lookSentAt = Time.time;
                    CmdLook(aim); // чтобы остальные видели, куда повёрнута голова
                }

                hold = Input.GetKey(KeyCode.F) ? hold + Time.deltaTime : 0f;
                if (hold >= HoldSeconds && Truck != null)
                {
                    hold = 0f;
                    CmdJump(Truck.Velocity + Truck.SeatFacing * 3f + Vector3.up * 2.5f);
                }
            }
            else if (ride == Ride.Jumping && !landedSent)
            {
                jumpTime += Time.deltaTime;
                bool stopped = hips == null || (jumpTime > 1f && hips.linearVelocity.magnitude < 0.6f);
                if (!stopped && jumpTime < 7f) return;

                landedSent = true;
                CmdLanded(GroundUnder(hips != null ? hips.position : transform.position));
            }
        }

        private Vector3 GroundUnder(Vector3 point)
        {
            SetSolid(false); // чтобы луч не попал в самого себя
            if (Physics.Raycast(point + Vector3.up, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore))
                point = hit.point;
            return point + Vector3.up * (0.05f - NetworkTruck.FeetAboveRoot);
        }

        /// <summary>Переключает тело при смене состояния. Вызывается на каждой машине.</summary>
        private void Apply()
        {
            if (applied == ride) return;
            Ride previous = applied;
            applied = ride;

            bool free = ride == Ride.Free || ride == Ride.None;
            controller.canMove = free;
            foreach (Behaviour b in interactions) b.enabled = free;

            if (ride == Ride.Seated)
            {
                SetSolid(false);
                body.isKinematic = true;
                if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                cameraPosition = controller.playerCamera.transform.localPosition;
            }
            else if (ride == Ride.Jumping) Launch();
            else Stand(previous);
        }

        private void Launch()
        {
            jumpTime = 0f;
            landedSent = false;
            if (Truck != null) transform.position = Truck.JumpPoint(seat);
            transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            body.isKinematic = true;
            if (animator != null) animator.enabled = false;

            SetSolid(true);
            var controllerCollider = GetComponent<CharacterController>();
            controllerCollider.enabled = false; // летят только кости
            Physics.SyncTransforms();

            foreach (Rigidbody bone in bones)
            {
                bone.isKinematic = false;
                bone.useGravity = true;
                bone.linearVelocity = launchVelocity;
            }
        }

        private void Stand(Ride previous)
        {
            foreach (Rigidbody bone in bones)
            {
                if (!bone.isKinematic) bone.linearVelocity = Vector3.zero;
                bone.isKinematic = true;
                bone.useGravity = false;
            }

            SetSolid(false);
            transform.SetPositionAndRotation(exitPosition, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
            if (animator != null)
            {
                animator.enabled = true;
                animator.Rebind();
            }
            if (previous != Ride.None)
            {
                controller.playerCamera.transform.localPosition = cameraPosition;
                controller.playerCamera.transform.localRotation = Quaternion.identity;
            }
            body.isKinematic = false;
            SetSolid(true);
            Physics.SyncTransforms();
        }

        private void SetSolid(bool on)
        {
            foreach (Collider c in solid)
                if (c != null) c.enabled = on;
        }

        private void LateUpdate()
        {
            if (ride == Ride.Seated) Sit();
            else if (ride == Ride.Jumping && isLocalPlayer && hips != null) FollowRagdoll();
        }

        private void Sit()
        {
            if (Truck == null) return;

            // Тряска тем сильнее, чем быстрее едем
            float strength = Mathf.Clamp01(Truck.Velocity.magnitude / 8f);
            float t = Time.time * 7f;
            float x = Mathf.PerlinNoise(t, seat * 10f) - 0.5f;
            float y = Mathf.PerlinNoise(t * 1.4f, seat * 10f + 3f) - 0.5f;

            Vector3 pelvisTarget = Truck.SeatPosition(seat) + new Vector3(0f, y * 0.16f * strength, 0f) + Truck.transform.forward * (x * 0.1f * strength);
            Quaternion facing = Quaternion.LookRotation(Truck.SeatFacing, Truck.transform.up);
            transform.SetPositionAndRotation(pelvisTarget, facing * Quaternion.Euler(y * 10f * strength, 0f, x * 18f * strength));

            if (animator != null && animator.enabled && animator.isHuman)
            {
                Bend(HumanBodyBones.LeftUpperLeg, -90f);
                Bend(HumanBodyBones.RightUpperLeg, -90f);
                Bend(HumanBodyBones.LeftLowerLeg, 90f);
                Bend(HumanBodyBones.RightLowerLeg, 90f);
            }

            // Сдвигаем всего персонажа так, чтобы таз модели лёг на сиденье: от смещений в префабе не зависит
            Transform pelvis = Bone(HumanBodyBones.Hips);
            transform.position += pelvis != null
                ? pelvisTarget - pelvis.position
                : Vector3.down * (NetworkTruck.FeetAboveRoot + 0.5f);

            // Голова следует за взглядом: двигаем цель, на которую её наводит риг
            shownLook = isLocalPlayer
                ? new Vector2(lookYaw, lookPitch)
                : Vector2.Lerp(shownLook, look, Time.deltaTime * 10f);
            Transform headBone = Bone(HumanBodyBones.Head);
            if (headBone != null && controller.HeadTarget != null)
                controller.HeadTarget.position = headBone.position
                    + Quaternion.LookRotation(Truck.SeatFacing, Truck.transform.up) * Quaternion.Euler(shownLook.y, shownLook.x, 0f) * Vector3.forward * 4f;

            if (!isLocalPlayer) return;

            // Глаза — у головы сидящей модели
            Transform cam = controller.playerCamera.transform;
            Transform head = Bone(HumanBodyBones.Head);
            if (head != null) cam.position = head.position + Vector3.up * 0.08f + Truck.SeatFacing * 0.12f;
            cam.localRotation = Quaternion.Euler(lookPitch, lookYaw, 0f);
        }

        private Transform Bone(HumanBodyBones bone) =>
            animator != null && animator.isHuman ? animator.GetBoneTransform(bone) : null;

        // Анимации «сидя» нет — сгибаем ноги поверх текущей позы
        private void Bend(HumanBodyBones bone, float angle)
        {
            Transform t = animator.GetBoneTransform(bone);
            if (t != null) t.Rotate(transform.right, angle, Space.World);
        }

        private void FollowRagdoll()
        {
            Vector3 back = Vector3.ProjectOnPlane(launchVelocity, Vector3.up).normalized;
            Transform cam = controller.playerCamera.transform;
            cam.position = hips.position - back * 3f + Vector3.up * 1.5f;
            cam.LookAt(hips.position);
        }

        private void OnGUI()
        {
            if (!isLocalPlayer || ride != Ride.Seated) return;

            string text = hold > 0f
                ? $"Прыжок… {Mathf.RoundToInt(hold / HoldSeconds * 100f)}%"
                : "Зажми F, чтобы выпрыгнуть";
            GUI.Label(new Rect(Screen.width / 2f - 100f, Screen.height - 80f, 260f, 30f), text);
        }
    }
}
