using UnityEngine;

namespace UpdatedSpawner
{
    /// <summary>
    /// Точка появления лута. radiationDepth: 0 - край зоны, 1 - центр.
    /// Чем ближе к центру, тем радиоактивнее предметы (см. «Лут и экономика»).
    /// Без этого компонента предмет получает случайную радиацию.
    /// </summary>
    public class LootSpawnPoint : MonoBehaviour
    {
        [Range(0f, 1f)] public float radiationDepth = 0.5f;
    }
}
