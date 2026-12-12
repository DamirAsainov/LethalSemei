using System;
using System.Collections.Generic;
using Mirror;
using UnityEngine;

namespace MangilikDays.Core
{
    /// <summary>Фазы одного игрового дня (см. «Основной игровой цикл» в дизайн-документе).</summary>
    public enum DayPhase
    {
        Lobby,          // команда собирается, игра не началась
        Planning,       // карта в кабине: куда ехать, сколько уйдёт топлива
        Travel,         // моментальный переезд, списывается топливо
        Sortie,         // вылазка за лутом
        Return,         // дотащить лут до грузовика
        Distribution,   // команда решает: бак, квота или чёрный рынок
        Night           // осада грузовика, если не уехали
    }

    public enum ZoneType
    {
        Light,
        Medium,
        Aggressive
    }

    /// <summary>
    /// Общее состояние игры. Единственный источник правды живёт на сервере (хосте),
    /// клиенты получают его через SyncVar и подписываются на события.
    /// Кладётся в онлайн-сцену как сцено-объект (NetworkIdentity + этот компонент):
    /// меню Mangilik/Add GameState To Open Scene делает это одним кликом.
    /// </summary>
    [RequireComponent(typeof(NetworkIdentity))]
    public class GameState : NetworkBehaviour
    {
        public static GameState Instance { get; private set; }

        [Header("Settings")]
        [SerializeField] private int maxPlayers = 4;

        [SyncVar(hook = nameof(OnDayChanged))] private int day = 1;
        [SyncVar(hook = nameof(OnPhaseChanged))] private DayPhase phase = DayPhase.Lobby;
        [SyncVar(hook = nameof(OnZoneChanged))] private ZoneType zone = ZoneType.Light;
        [SyncVar(hook = nameof(OnPlayerCountChanged))] private int playerCount;

        [Header("Economy")]
        [SyncVar] private int fuel;              // литры в баке
        [SyncVar] private int money;             // тенге, только с чёрного рынка
        [SyncVar] private int quotaCollected;    // сданная радиация
        // shortcut: одна квота на всю игру, квота по зонам и дням появится на этапе 3
        [SyncVar] private int quotaNeeded = 300;

        /// <summary>Спрос на чёрном рынке по имени предмета. Нет записи - обычная цена.</summary>
        public readonly SyncDictionary<string, float> Demand = new SyncDictionary<string, float>();

        public int Fuel => fuel;
        public int Money => money;
        public int QuotaCollected => quotaCollected;
        public int QuotaNeeded => quotaNeeded;

        public float DemandFor(string itemName) => Demand.TryGetValue(itemName, out float d) ? d : 1f;
        public static int SaleValue(int price, float demand) => Mathf.RoundToInt(price * demand);
        // Каждая проданная вещь сбивает цену на следующие такие же.
        public static float DemandAfterSale(float demand) => Mathf.Max(0.5f, demand * 0.9f);

        [Server]
        public void ServerAddFuel(int liters) => fuel += liters;

        [Server]
        public void ServerAddQuota(int radiation) => quotaCollected += radiation;

        [Server]
        public void ServerSell(string itemName, int price)
        {
            float demand = DemandFor(itemName);
            money += SaleValue(price, demand);
            Demand[itemName] = DemandAfterSale(demand);
        }

        // Новый день - новые цены.
        [Server]
        private void ServerRerollDemand()
        {
            foreach (string itemName in new List<string>(Demand.Keys))
                Demand[itemName] = UnityEngine.Random.Range(0.8f, 1.2f);
        }

        public int Day => day;
        public DayPhase Phase => phase;
        public ZoneType Zone => zone;
        public int PlayerCount => playerCount;
        public int MaxPlayers => maxPlayers;

        // Старое значение, новое значение. На хосте вызываются тоже.
        public event Action<int, int> DayChanged;
        public event Action<DayPhase, DayPhase> PhaseChanged;
        public event Action<ZoneType, ZoneType> ZoneChanged;
        public event Action<int, int> PlayerCountChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public override void OnStartServer()
        {
            // Игра рассчитана на 1–4 игроков.
            if (NetworkManager.singleton != null)
                NetworkManager.singleton.maxConnections = maxPlayers;
        }

        [ServerCallback]
        private void Update()
        {
            int count = NetworkServer.connections.Count;
            if (count != playerCount)
                playerCount = count;
        }

        // ---------- Серверный API (вызывать только на хосте) ----------

        /// <summary>Начало игры: из лобби в планирование первого дня.</summary>
        [Server]
        public void ServerStartGame()
        {
            if (phase != DayPhase.Lobby) return;
            day = 1;
            phase = DayPhase.Planning;
        }

        /// <summary>Следующая фаза дня. После ночи начинается новый день.</summary>
        [Server]
        public void ServerAdvancePhase()
        {
            switch (phase)
            {
                case DayPhase.Lobby:
                    ServerStartGame();
                    break;
                case DayPhase.Night:
                    day++;
                    ServerRerollDemand();
                    phase = DayPhase.Planning;
                    break;
                default:
                    phase = (DayPhase)((int)phase + 1);
                    break;
            }
        }

        [Server]
        public void ServerSetPhase(DayPhase newPhase)
        {
            phase = newPhase;
        }

        [Server]
        public void ServerSetZone(ZoneType newZone)
        {
            zone = newZone;
        }

        // ---------- Запросы клиентов ----------

        /// <summary>Двигать фазы может только хост. Остальные игроки просто ждут.</summary>
        [Command(requiresAuthority = false)]
        public void CmdHostAdvancePhase(NetworkConnectionToClient sender = null)
        {
            if (sender != NetworkServer.localConnection)
                return;
            ServerAdvancePhase();
        }

        // ---------- Хуки SyncVar ----------

        private void OnDayChanged(int oldValue, int newValue) => DayChanged?.Invoke(oldValue, newValue);
        private void OnPhaseChanged(DayPhase oldValue, DayPhase newValue) => PhaseChanged?.Invoke(oldValue, newValue);
        private void OnZoneChanged(ZoneType oldValue, ZoneType newValue) => ZoneChanged?.Invoke(oldValue, newValue);
        private void OnPlayerCountChanged(int oldValue, int newValue) => PlayerCountChanged?.Invoke(oldValue, newValue);
    }
}
