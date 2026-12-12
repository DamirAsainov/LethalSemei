#if UNITY_EDITOR
using System.Linq;
using ItemSystem;
using kcp2k;
using Mirror;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Только в редакторе: если нажать Play в тестовой сцене с офлайн-игроком и без NetworkManager,
/// поднимает локальный хост и заменяет офлайн-игрока сетевым. Сцены при этом не меняются.
/// </summary>
public static class EditorAutoHost
{
    private const string PlayerPrefabPath = "Assets/Prefabs/Hero/Character V4.prefab";
    private const string ItemsFolder = "Assets/Prefabs/Items";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Start()
    {
        var offline = Object.FindAnyObjectByType<FirstPersonController>();
        // Онлайн-сцена (есть GameState) тоже запускается хостом прямо из редактора
        bool onlineScene = Object.FindAnyObjectByType<MangilikDays.Core.GameState>(FindObjectsInactive.Include) != null;
        if ((offline == null && !onlineScene) || Object.FindAnyObjectByType<NetworkManager>(FindObjectsInactive.Include) != null) return;

        if (offline != null)
        {
            var spawn = new GameObject("AutoHost Spawn");
            spawn.transform.SetPositionAndRotation(offline.transform.position, offline.transform.rotation);
            spawn.AddComponent<NetworkStartPosition>();
            offline.gameObject.SetActive(false);
            Object.Destroy(offline.gameObject);
        }

        // Объект выключен, чтобы Awake менеджера увидел уже заполненные поля
        var host = new GameObject("AutoHost NetworkManager");
        host.SetActive(false);
        var transport = host.AddComponent<KcpTransport>();
        var manager = host.AddComponent<NetworkManager>();
        manager.transport = transport;
        manager.playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        manager.spawnPrefabs = AssetDatabase.FindAssets("t:Prefab", new[] { ItemsFolder })
            .Select(guid => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(prefab => prefab.GetComponent<Item>() != null && prefab.GetComponent<NetworkIdentity>() != null)
            .ToList();
        host.SetActive(true);

        manager.StartHost();
    }
}
#endif
