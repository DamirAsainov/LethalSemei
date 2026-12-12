using System.Linq;
using Mirror;
using Transports;
using UnityEngine;

namespace MangilikDays.Core
{
    /// <summary>
    /// Камаз по сети: едет по точкам только на сервере, клиенты получают позицию через NetworkTransform.
    /// Пока едет, игроки сидят на диване (см. TruckRider), по прибытии высаживаются рядом.
    /// </summary>
    public class NetworkTruck : NetworkBehaviour
    {
        public const int Seats = 3;
        /// <summary>У Character V4 модель и капсула подняты: ступни на столько выше корня объекта.</summary>
        public const float FeetAboveRoot = 0.96f;

        [Header("Места на диване")]
        [SerializeField] private float seatSpacing = 0.6f;
        [SerializeField] private float hipHeight = 0.55f; // таз сидящего над полом у дивана

        [Header("Задняя дверь (объект backdoor, ось петель внизу)")]
        [SerializeField] private float doorOpenAngle = -120f;
        [SerializeField] private float doorSeconds = 1.2f;
        private const float DoorReach = 6f;

        [SyncVar] private bool arrived;
        [SyncVar] private bool doorOpen;

        private Transform door;
        private Quaternion doorClosed;
        private float doorProgress;

        public bool DoorOpen => doorOpen;

        public static NetworkTruck Instance { get; private set; }
        public bool Arrived => arrived;
        public Vector3 Velocity { get; private set; }

        private Vector3 sofa; // в координатах грузовика: середина дивана на уровне пола
        private Vector3 lastPosition;

        private void Awake()
        {
            Instance = this;
            lastPosition = transform.position;
            SetUpDoor();

            Transform found = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Sofa");
            Renderer[] renderers = found != null ? found.GetComponentsInChildren<Renderer>() : new Renderer[0];
            if (renderers.Length == 0)
            {
                Debug.LogError("В Камазе нет объекта Sofa — игроки сядут в центре кузова");
                sofa = new Vector3(-0.9f, 1.5f, 0.9f);
                return;
            }

            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            sofa = transform.InverseTransformPoint(bounds.center);
            sofa.y = transform.InverseTransformPoint(found.position).y;
        }

        private void SetUpDoor()
        {
            door = GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "backdoor");
            Collider hitbox = door != null ? door.GetComponentInChildren<Collider>() : null;
            if (hitbox == null)
            {
                Debug.LogError("В Камазе нет объекта backdoor с коллайдером — дверь не откроется");
                return;
            }

            doorClosed = door.localRotation;
            hitbox.gameObject.AddComponent<TruckDoor>().truck = this;
        }

        [Command(requiresAuthority = false)]
        public void CmdToggleDoor(NetworkConnectionToClient sender = null)
        {
            // Дверь общая, но дёргать её с другого конца карты нельзя
            if (door == null || sender?.identity == null) return;
            if (Vector3.Distance(sender.identity.transform.position, door.position) > DoorReach) return;

            doorOpen = !doorOpen;
        }

        private void AnimateDoor()
        {
            if (door == null) return;

            doorProgress = Mathf.MoveTowards(doorProgress, doorOpen ? 1f : 0f, Time.deltaTime / Mathf.Max(doorSeconds, 0.01f));
            door.localRotation = doorClosed * Quaternion.Euler(doorOpenAngle * Mathf.SmoothStep(0f, 1f, doorProgress), 0f, 0f);
        }

        /// <summary>Куда смотрит сидящий: от стенки с диваном к середине кузова.</summary>
        private float Side => sofa.x > 0f ? -1f : 1f;
        public Vector3 SeatFacing => transform.right * Side;

        /// <summary>Где должен оказаться таз сидящего.</summary>
        public Vector3 SeatPosition(int seat) =>
            transform.TransformPoint(sofa + new Vector3(0f, hipHeight, (seat % Seats - 1) * seatSpacing));

        /// <summary>Точка сбоку от кузова на высоте сиденья — оттуда выпрыгивают.</summary>
        public Vector3 JumpPoint(int seat) =>
            transform.TransformPoint(new Vector3(Side * 2.8f, sofa.y + 0.2f - FeetAboveRoot, sofa.z + (seat % Seats - 1) * seatSpacing));

        /// <summary>Место на земле рядом с остановившимся грузовиком.</summary>
        public Vector3 ExitPoint(int seat)
        {
            Vector3 point = transform.TransformPoint(new Vector3(Side * 3.5f, 0f, sofa.z + (seat % Seats - 1) * 1.2f));
            if (Physics.Raycast(point + Vector3.up * 10f, Vector3.down, out RaycastHit hit, 50f, ~0, QueryTriggerInteraction.Ignore))
                point = hit.point;
            return point + Vector3.up * (0.05f - FeetAboveRoot);
        }

        public override void OnStartClient()
        {
            doorProgress = doorOpen ? 1f : 0f; // подключившийся позже видит дверь сразу в нужном положении

            var drive = GetComponent<WaypointDrive>();
            if (!isServer)
            {
                drive.enabled = false;
                GetComponent<Rigidbody>().isKinematic = true;
            }

            // Камера снаружи не нужна: игрок смотрит глазами персонажа с дивана
            if (drive.Cam != null) drive.Cam.SetActive(false);
        }

        private void Update()
        {
            if (Time.deltaTime > 0f)
                Velocity = Vector3.Lerp(Velocity, (transform.position - lastPosition) / Time.deltaTime, Time.deltaTime * 5f);
            lastPosition = transform.position;
            AnimateDoor();

            if (isServer && !arrived && GetComponent<WaypointDrive>().finishedDriving)
                arrived = true;
        }
    }
    /// <summary>Вешается на коллайдер задней двери, чтобы игрок мог открыть и закрыть её.</summary>
    public class TruckDoor : MonoBehaviour, IInteractable
    {
        [System.NonSerialized] public NetworkTruck truck;

        public string GetTextInteraction() => truck.DoorOpen ? "F — закрыть дверь" : "F — открыть дверь";
        public bool isInteractable() => truck != null;
        public void Interact(Camera camera) => truck.CmdToggleDoor();
    }
}
