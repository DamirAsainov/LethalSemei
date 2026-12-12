using Mirror;
using UnityEngine;

namespace ItemSystem
{
    /// <summary>
    /// Предмет-лут. Три ценности (топливо, радиоактивность, цена на чёрном рынке) задаёт сервер
    /// один раз при появлении предмета и рассылает всем через SyncVar.
    /// Кто держит предмет, тоже решает сервер (holder / holderSlot): клиенты только показывают это в руке.
    /// У префаба должны быть NetworkIdentity и NetworkTransformReliable
    /// (меню Mangilik/Setup Loot Prefabs делает это само).
    /// </summary>
    public class Item : NetworkBehaviour, IPickable
    {
        public ItemSO itemSO;
        public Rigidbody rb;
        public CharacterAnimController characterAnimController;
        public bool isIntreactable = true;
        public bool onTheShowcase = false;

        [Header("Loot values (set by server)")]
        [SyncVar] public int fuel;       // литры бензина
        [SyncVar] public int radiation;  // концентрация радиации
        [SyncVar] public int price;      // цена на чёрном рынке, тенге

        /// <summary>
        /// Глубина зоны в точке появления, 0..1 (0 - край, 1 - центр). -1 - не задана.
        /// Спавнер задаёт её до NetworkServer.Spawn, вещи ближе к центру радиоактивнее.
        /// </summary>
        [HideInInspector] public float spawnDepth = -1f;

        // Порядок важен: слот должен прийти раньше holder, на котором висит hook.
        [SyncVar] private int holderSlot = -1;
        [SyncVar(hook = nameof(OnHolderChanged))] private NetworkIdentity holder;

        private bool valuesRolled;
        private NetworkIdentity appliedHolder;
        private int appliedSlot = -1;
        private NetworkTransformBase netTransform;

        /// <summary>Предмет сейчас в чьём-то инвентаре.</summary>
        public bool IsHeld => holder != null;

        /// <summary>Предмет держит игрок, которым управляет этот клиент (для ввода с клавиатуры).</summary>
        protected bool IsHeldLocally => appliedHolder != null && appliedHolder.isLocalPlayer;

        // ---------- Значения лута ----------

        public override void OnStartServer()
        {
            CacheComponents();
            if (!valuesRolled)
                ServerRollValues(spawnDepth);
        }

        /// <summary>
        /// Бросает три значения один раз. depth01 в диапазоне 0..1 тянет радиоактивность к максимуму
        /// и снижает цену (грязная вещь стоит меньше); -1 - полностью случайно.
        /// </summary>
        [Server]
        public void ServerRollValues(float depth01)
        {
            valuesRolled = true;
            if (itemSO == null) return;

            float t = depth01 < 0f
                ? Random.value
                : Mathf.Clamp01(depth01 + Random.Range(-0.2f, 0.2f));

            radiation = Mathf.RoundToInt(Mathf.Lerp(itemSO.minRadiation, itemSO.maxRadiation, t));
            fuel = Random.Range(Mathf.Min(itemSO.minFuel, itemSO.maxFuel), Mathf.Max(itemSO.minFuel, itemSO.maxFuel) + 1);

            float cleanliness = 1f - t;
            float priceT = Mathf.Clamp01(Random.value * 0.6f + cleanliness * 0.4f);
            price = Mathf.RoundToInt(Mathf.Lerp(itemSO.minPrice, itemSO.maxPrice, priceT));
        }

        // ---------- Кто держит предмет ----------

        public override void OnStartClient()
        {
            CacheComponents();
            // Поздний вход в игру: предмет уже у кого-то в руках.
            ApplyHolderState(holder, holderSlot);
            if (!isServer)
                SetHeldPhysics(holder != null);
        }

        [Server]
        public void ServerAttach(NetworkIdentity newHolder, int slot)
        {
            holderSlot = slot;
            holder = newHolder;
            ApplyHolderState(newHolder, slot);
        }

        /// <summary>Выбросить предмет в мир. Сервер задаёт место и бросок.</summary>
        [Server]
        public void ServerDrop(Vector3 position, Quaternion rotation, Vector3 velocity)
        {
            holder = null;
            holderSlot = -1;
            ApplyHolderState(null, -1);

            transform.SetPositionAndRotation(position, rotation);
            if (netTransform != null)
                netTransform.ServerTeleport(position, rotation);

            if (rb != null)
            {
                rb.linearVelocity = velocity;
                rb.angularVelocity = Vector3.zero;
            }
        }

        private void OnHolderChanged(NetworkIdentity oldHolder, NetworkIdentity newHolder)
        {
            ApplyHolderState(newHolder, holderSlot);
        }

        // Идемпотентно: на хосте вызывается и из сервера, и из хука SyncVar.
        private void ApplyHolderState(NetworkIdentity newHolder, int slot)
        {
            CacheComponents();
            if (newHolder == appliedHolder && slot == appliedSlot) return;

            NetworkIdentity previous = appliedHolder;
            int previousSlot = appliedSlot;
            appliedHolder = newHolder;
            appliedSlot = slot;

            if (newHolder != null)
            {
                PlayerInventory inventory = newHolder.GetComponent<PlayerInventory>();
                if (inventory == null) return;

                OnPickItem();
                inventory.AttachItemVisual(this, slot);
            }
            else
            {
                transform.SetParent(null);
                OnDropItem();

                if (previous != null)
                {
                    PlayerInventory inventory = previous.GetComponent<PlayerInventory>();
                    if (inventory != null)
                        inventory.ClearItemVisual(previousSlot, this);
                }
            }
        }

        private void CacheComponents()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (netTransform == null) netTransform = GetComponent<NetworkTransformBase>();
        }

        // Физику считает только сервер. В руках предмет кинематичен и не шлёт позицию:
        // он едет за рукой владельца, у каждого клиента локально.
        private void SetHeldPhysics(bool held)
        {
            if (rb != null)
                rb.isKinematic = held || !isServer;
            if (netTransform != null)
                netTransform.enabled = !held;
        }

        public void SetCharacterAnimController(CharacterAnimController characterAnimController)
        {
            this.characterAnimController = characterAnimController;
        }

        public Item GetItem()
        {
            return this;
        }

        public void OnPickItem()
        {
            SetHeldPhysics(true);
            isIntreactable = false;
        }

        public virtual void SetActive(bool state)
        {
        }

        public virtual void OnDropItem()
        {
            SetHeldPhysics(false);
            characterAnimController = null;
            isIntreactable = true;
        }

        public virtual void Update() { }

        public string GetTextInteraction()
        {
            return "Press E to pick up " + itemSO.name;
        }

        public bool isInteractable()
        {
            return isIntreactable;
        }

        public void Interact(Camera camera)
        {
        }
    }
}
