using System;
using Mirror;
using UnityEngine;
using UpdatedSpawner;
using Random = UnityEngine.Random;

namespace MangilikDays.Core
{
    /// <summary>
    /// Город по сети: сервер выбирает seed, каждый клиент строит из него тот же самый город локально.
    /// Сервер ещё раскладывает точки лута вокруг остановки. Должен стоять на объекте ПЕРЕД
    /// ObjectPooler и ItemSpawner, чтобы точки были готовы до спавна.
    /// </summary>
    public class NetworkCity : NetworkBehaviour
    {
        public CityGenerator city;
        public ItemSpawner spawner;
        public Transform lootCenter;
        public float lootRadius = 40f;
        public int lootPoints = 40;

        [SyncVar] private int seed;

        public override void OnStartServer()
        {
            seed = Random.Range(1, int.MaxValue);
            Build();
            CreateLootPoints();
        }

        public override void OnStartClient()
        {
            if (!isServer) Build();
        }

        private void Build()
        {
            Random.InitState(seed);
            city.GenerateCityGrid();
            Random.InitState(Environment.TickCount);
        }

        private void CreateLootPoints()
        {
            Physics.SyncTransforms();
            int made = 0;
            for (int attempt = 0; attempt < lootPoints * 10 && made < lootPoints; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * lootRadius;
                Vector3 from = lootCenter.position + new Vector3(offset.x, 100f, offset.y);
                // Только земля: не крыши и не балконы
                if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 300f) || !(hit.collider is TerrainCollider))
                    continue;

                var point = new GameObject("LootPoint");
                point.transform.position = hit.point + Vector3.up * 0.5f;
                // Дальше от остановки - радиоактивнее
                point.AddComponent<LootSpawnPoint>().radiationDepth = offset.magnitude / lootRadius;
                spawner.spawnPoints.Add(point.transform);
                made++;
            }

            if (made == 0)
                Debug.LogWarning("NetworkCity: не нашлось ни одной точки лута на террейне вокруг lootCenter.");
        }
    }
}
