using System.Collections.Generic;
using ItemSystem;
using Mirror;
using UnityEngine;

namespace MangilikDays.Core
{
    public enum DeliveryKind
    {
        FuelTank,     // слить в бак
        TazaZher,     // сдать в квоту, денег не дают
        BlackMarket   // продать за тенге
    }

    /// <summary>
    /// Кнопка пункта приёма. Команда складывает вещи в зону и нажимает F: сервер забирает из зоны всё,
    /// что здесь имеет ценность, и уничтожает. Одна вещь - одна трата.
    /// </summary>
    [RequireComponent(typeof(NetworkIdentity))]
    public class DeliveryPoint : NetworkBehaviour, IInteractable
    {
        [SerializeField] private DeliveryKind kind;
        // Зона без коллайдера, чтобы не перехватывать лучи взаимодействия и подбора
        [SerializeField] private Vector3 zoneOffset = new Vector3(0f, 0f, 1.5f);
        [SerializeField] private Vector3 zoneSize = new Vector3(2f, 1.5f, 2f);
        [SerializeField] private float useDistance = 5f;

        public void Setup(DeliveryKind newKind) => kind = newKind;

        private Vector3 ZoneCenter => transform.position + transform.rotation * zoneOffset;

        private void OnDrawGizmos()
        {
            Gizmos.color = Color.yellow;
            Gizmos.matrix = Matrix4x4.TRS(ZoneCenter, transform.rotation, Vector3.one);
            Gizmos.DrawWireCube(Vector3.zero, zoneSize);
        }

        public string GetTextInteraction()
        {
            int total = 0;
            foreach (Item item in ItemsInZone())
                total += ValueOf(item);

            switch (kind)
            {
                case DeliveryKind.FuelTank: return $"F - слить в бак ({total} л)";
                case DeliveryKind.TazaZher: return $"F - сдать в «Таза Жер» ({total} радиации)";
                default: return $"F - продать на чёрном рынке ({total} тг)";
            }
        }

        public bool isInteractable() => true;

        public void Interact(Camera camera) => CmdDeliver();

        [Command(requiresAuthority = false)]
        private void CmdDeliver(NetworkConnectionToClient sender = null)
        {
            GameState state = GameState.Instance;
            if (state == null || sender == null || sender.identity == null) return;
            if (Vector3.Distance(sender.identity.transform.position, transform.position) > useDistance) return;

            foreach (Item item in ItemsInZone())
            {
                int value = ValueOf(item);
                // Вещь без ценности для этого пункта не пропадает
                if (value <= 0) continue;

                if (kind == DeliveryKind.FuelTank) state.ServerAddFuel(value);
                else if (kind == DeliveryKind.TazaZher) state.ServerAddQuota(value);
                else state.ServerSell(item.itemSO.itemName, item.price);

                // Выключаем сразу: Destroy сработает только в конце кадра
                item.gameObject.SetActive(false);
                NetworkServer.Destroy(item.gameObject);
            }
        }

        private int ValueOf(Item item)
        {
            if (kind == DeliveryKind.FuelTank) return item.fuel;
            if (kind == DeliveryKind.TazaZher) return item.radiation;

            GameState state = GameState.Instance;
            float demand = state != null ? state.DemandFor(item.itemSO.itemName) : 1f;
            return GameState.SaleValue(item.price, demand);
        }

        // У предмета может быть несколько коллайдеров, поэтому HashSet: иначе посчитаем дважды.
        private HashSet<Item> ItemsInZone()
        {
            var items = new HashSet<Item>();
            foreach (Collider hit in Physics.OverlapBox(ZoneCenter, zoneSize * 0.5f, transform.rotation))
            {
                Item item = hit.GetComponentInParent<Item>();
                if (item != null && item.itemSO != null && item.netId != 0 && !item.IsHeld)
                    items.Add(item);
            }

            return items;
        }
    }
}
