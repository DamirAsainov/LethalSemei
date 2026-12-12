using System.Collections.Generic;
using ItemSystem;
using Mirror;
using UnityEngine;
using UnityEngine.Animations.Rigging;

/// <summary>
/// Инвентарь игрока. Решения принимает сервер: подбор, бросок, выбор слота идут через [Command].
/// Предмет знает, кто его держит (Item.holder), и у всех клиентов сам прикрепляется к руке владельца
/// через AttachItemVisual / ClearItemVisual. Слоты интерфейса живут только визуально.
/// </summary>
public class PlayerInventory : NetworkBehaviour
{
    [Header("General")]
    public List<InventorySlot> inventorySlots;
    [SyncVar(hook = nameof(OnCurrentItemChanged))] public int currentItem = 0;
    private int slotIndex = 0;
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private CharacterAnimController animController;
    [SerializeField] private Transform itemHolder;
    [SerializeField] private GameObject rightHand;
    [SerializeField] private TwoBoneIKConstraint rightHandRig;
    public TwoBoneIKConstraint RightHandRig => rightHandRig;
    [SerializeField] private LayerMask pickableLayer;

    [Space(10)]
    [Header("Keys")]
    [SerializeField] private KeyCode throwKey = KeyCode.G;
    [SerializeField] private KeyCode pickUpKey = KeyCode.E;

    [Header("PickUp")]
    [SerializeField] private float pickUpDistance = 1.5f;
    [Tooltip("Запас дистанции для проверки на сервере: у сервера и клиента позиции чуть расходятся")]
    [SerializeField] private float serverPickUpTolerance = 2.5f;

    [Header("Drop")]
    [SerializeField] private float dropForwardOffset = 0.8f;
    [SerializeField] private float dropHeight = 1.4f;
    [SerializeField] private float dropSpeed = 2f;

    // Только на сервере: что лежит в каждом слоте.
    private Item[] serverSlots;

    public override void OnStartServer()
    {
        serverSlots = new Item[inventorySlots.Count];
    }

    private void Update()
    {
        if (!isLocalPlayer) return;

        HandleThrowPickInput();
        HandleSelectSlotInput();
    }

    // ---------- Ввод (только локальный игрок) ----------

    private void HandleSelectSlotInput()
    {
        int desired = currentItem;

        float scroll = Input.GetAxis("Mouse ScrollWheel");
        if (scroll > 0)
            desired = (currentItem + 1) % inventorySlots.Count;
        else if (scroll < 0)
            desired = (currentItem - 1 + inventorySlots.Count) % inventorySlots.Count;

        for (int i = 0; i < inventorySlots.Count; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                desired = i;
        }

        if (desired != currentItem)
            CmdSelectSlot(desired);
    }

    private void HandleThrowPickInput()
    {
        if (Input.GetKeyDown(throwKey))
            CmdDrop(currentItem, cameraTransform.forward);

        if (Input.GetKeyDown(pickUpKey))
            TryPickUp();
    }

    private void TryPickUp()
    {
        Ray ray = new Ray(cameraTransform.position, cameraTransform.forward);

        if (Physics.Raycast(ray, out RaycastHit hit, pickUpDistance, pickableLayer))
        {
            if (hit.collider.TryGetComponent(out IPickable pickable))
            {
                Item item = pickable.GetItem();
                if (item != null && item.isIntreactable && item.netId != 0)
                    CmdPickUp(item.netIdentity);
            }
        }
    }

    // ---------- Команды (выполняются на сервере) ----------

    [Command]
    private void CmdSelectSlot(int index)
    {
        if (index < 0 || index >= inventorySlots.Count) return;
        currentItem = index;
    }

    [Command]
    private void CmdPickUp(NetworkIdentity itemIdentity)
    {
        if (itemIdentity == null) return;

        Item item = itemIdentity.GetComponent<Item>();
        if (item == null || item.IsHeld || !item.isIntreactable) return;

        // Не даём поднять предмет издалека.
        if (Vector3.Distance(transform.position, item.transform.position) > pickUpDistance + serverPickUpTolerance)
            return;

        int slot = FindFreeSlot();
        if (slot < 0) return;

        serverSlots[slot] = item;
        item.ServerAttach(netIdentity, slot);
    }

    [Command]
    private void CmdDrop(int slot, Vector3 forward)
    {
        ServerDropSlot(slot, forward);
    }

    [Server]
    private void ServerDropSlot(int slot, Vector3 forward)
    {
        if (slot < 0 || slot >= serverSlots.Length) return;

        Item item = serverSlots[slot];
        if (item == null) return;

        forward = forward.sqrMagnitude > 0.001f ? forward.normalized : transform.forward;
        Vector3 position = transform.position + Vector3.up * dropHeight + forward * dropForwardOffset;

        serverSlots[slot] = null;
        item.ServerDrop(position, Quaternion.LookRotation(forward), forward * dropSpeed);
    }

    /// <summary>Выбросить всё (например, при смерти игрока).</summary>
    [Server]
    public void ServerDropAll()
    {
        if (serverSlots == null) return;

        for (int i = 0; i < serverSlots.Length; i++)
            ServerDropSlot(i, transform.forward);
    }

    [Server]
    private int FindFreeSlot()
    {
        if (currentItem >= 0 && currentItem < serverSlots.Length && serverSlots[currentItem] == null)
            return currentItem;

        for (int i = 0; i < serverSlots.Length; i++)
        {
            if (serverSlots[i] == null)
                return i;
        }

        return -1;
    }

    // ---------- Показ предмета в руке (у всех клиентов, вызывает Item) ----------

    public void AttachItemVisual(Item item, int slot)
    {
        if (slot < 0 || slot >= inventorySlots.Count) return;

        item.SetCharacterAnimController(animController);

        InventorySlot inventorySlot = inventorySlots[slot];
        item.transform.SetParent(rightHand.transform);
        item.transform.localPosition = item.itemSO.itemPositionOffset;
        item.transform.localRotation = item.itemSO.itemRotationOffset;

        if (slot != currentItem)
            item.gameObject.SetActive(false);

        inventorySlot.SetSlot(item.gameObject, slot == currentItem, rightHandRig);
    }

    public void ClearItemVisual(int slot, Item item)
    {
        if (slot < 0 || slot >= inventorySlots.Count) return;

        InventorySlot inventorySlot = inventorySlots[slot];
        if (inventorySlot.item == item)
            inventorySlot.ClearSlot();

        // Брошенный предмет мог быть выключен в неактивном слоте.
        item.gameObject.SetActive(true);
    }

    private void OnCurrentItemChanged(int oldValue, int newValue)
    {
        UpdateSelectedSlot();
    }

    private void UpdateSelectedSlot()
    {
        if (currentItem < 0 || currentItem >= inventorySlots.Count) return;

        // Слот не менялся: ничего не делаем.
        if (currentItem == slotIndex) return;

        // Выключаем предыдущий слот.
        if (slotIndex >= 0 && slotIndex < inventorySlots.Count)
        {
            InventorySlot previousSlot = inventorySlots[slotIndex];
            if (previousSlot != null && previousSlot.item != null)
                previousSlot.DeactivateSlot();
        }

        slotIndex = currentItem;

        InventorySlot slot = inventorySlots[slotIndex];
        if (slot == null || slot.item == null) return;

        slot.ActivateSlot();
    }

    // ---------- Урон оружием (события анимации) ----------

    public void StartDealDamage()
    {
        DamageDealer dealer = GetMeleeDamageDealer();
        if (dealer != null)
            dealer.StartDealDamage();
    }

    public void EndDealDamage()
    {
        DamageDealer dealer = GetMeleeDamageDealer();
        if (dealer != null)
            dealer.EndDealDamage();
    }

    private DamageDealer GetMeleeDamageDealer()
    {
        if (currentItem < 0 || currentItem >= inventorySlots.Count) return null;

        InventorySlot slot = inventorySlots[currentItem];
        if (slot == null || slot.item == null || slot.item.itemSO.type != ItemType.Melee) return null;

        return slot.item.GetComponentInChildren<DamageDealer>();
    }
}

public interface IPickable : IInteractable
{
    Item GetItem();
    void OnPickItem();
}
