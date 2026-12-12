using System.Collections.Generic;
using System.Linq;
using ItemSystem;
using MangilikDays.Core;
using Mirror;
using Transports;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UpdatedSpawner;

/// <summary>Собирает отдельную онлайн-сцену Павлодара из офлайн-сцены. Исходную сцену не меняет.</summary>
public static class PavlodarOnlineBuilder
{
    private const string Source = "Assets/Scenes/Test Damir/Pavlodar.unity";
    private const string Target = "Assets/Scenes/Online/Pavlodar Online.unity";
    private const string MainMenu = "Assets/Scenes/main menu.unity";

    [MenuItem("Mangilik/Create Pavlodar Online Scene")]
    private static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (System.IO.File.Exists(Target) &&
            !EditorUtility.DisplayDialog("Pavlodar Online", "Сцена уже есть. Перезаписать?", "Перезаписать", "Отмена"))
            return;

        LootSetup.SetupPrefabs();
        var scene = EditorSceneManager.OpenScene(Source);

        // Офлайн-игрок заменяется точкой появления сетевых
        var offline = Object.FindAnyObjectByType<FirstPersonController>(FindObjectsInactive.Include);
        var truck = Object.FindAnyObjectByType<WaypointDrive>(FindObjectsInactive.Include);
        var city = Object.FindAnyObjectByType<CityGenerator>(FindObjectsInactive.Include);
        var stop = Object.FindAnyObjectByType<KamazStop>(FindObjectsInactive.Include);
        if (offline == null || truck == null || city == null || stop == null)
        {
            EditorUtility.DisplayDialog("Pavlodar Online", "В исходной сцене нет игрока, Камаза, города или KamazStop.", "OK");
            return;
        }

        var spawn = new GameObject("SpawnPosition");
        spawn.transform.SetPositionAndRotation(offline.transform.position, offline.transform.rotation);
        spawn.AddComponent<NetworkStartPosition>();
        // Офлайн-игрок сидел в Камазе: точка появления едет вместе с ним.
        // Иначе игроки появляются в начале маршрута.
        spawn.transform.SetParent(truck.transform, true);
        GameObject playerRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(offline.gameObject);
        Object.DestroyImmediate(playerRoot != null ? playerRoot : offline.gameObject);

        // RoundLogic держит список офлайн-игроков
        var round = Object.FindAnyObjectByType<Round.RoundLogic>(FindObjectsInactive.Include);
        if (round != null) Object.DestroyImmediate(round.gameObject);

        GameObject truckObject = truck.gameObject;
        if (truckObject.GetComponent<NetworkIdentity>() == null) truckObject.AddComponent<NetworkIdentity>();
        truckObject.AddComponent<NetworkTransformReliable>().syncDirection = SyncDirection.ServerToClient;
        truckObject.AddComponent<NetworkTruck>();

        // Город теперь строит NetworkCity, а не CityGenerator.Start
        city.enabled = false;

        var state = new GameObject("GameState");
        state.AddComponent<NetworkIdentity>();
        state.AddComponent<GameState>();
        state.AddComponent<GameStateOverlay>();

        // Порядок компонентов важен: город и точки, потом пул, потом спавнер
        var loot = new GameObject("City And Loot");
        loot.AddComponent<NetworkIdentity>();
        var networkCity = loot.AddComponent<NetworkCity>();
        var pooler = loot.AddComponent<ObjectPooler>();
        var spawner = loot.AddComponent<ItemSpawner>();
        networkCity.city = city;
        networkCity.spawner = spawner;
        networkCity.lootCenter = stop.transform;

        pooler.itemsToPool = new List<ObjectPooler.PoolItem>();
        spawner.items = new List<SpawnableItem>();
        spawner.spawnPoints = new List<Transform>();
        spawner.budget = 30000;
        foreach (string path in LootSetup.FindItemPrefabs())
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var item = prefab.GetComponent<Item>();
            if (item.itemSO == null || prefab.GetComponent<NetworkIdentity>() == null) continue;

            int price = Mathf.Max(100, (item.itemSO.minPrice + item.itemSO.maxPrice) / 2);
            Rarity rarity = price >= 4000 ? Rarity.SuperRare : price >= 1500 ? Rarity.Rare : Rarity.Common;
            pooler.itemsToPool.Add(new ObjectPooler.PoolItem { tag = prefab.name, prefab = prefab, size = 8 });
            spawner.items.Add(new SpawnableItem { prefab = prefab, price = price, rarity = rarity });
        }

        FixLighting();

        if (!AssetDatabase.IsValidFolder("Assets/Scenes/Online"))
            AssetDatabase.CreateFolder("Assets/Scenes", "Online");
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, Target);
        int lootKinds = spawner.items.Count;

        // Mirror выдаёт sceneId объектам из префабов только при открытии сохранённой сцены
        var reopened = EditorSceneManager.OpenScene(Target);
        EditorSceneManager.MarkSceneDirty(reopened);
        EditorSceneManager.SaveScene(reopened);

        if (EditorBuildSettings.scenes.All(s => s.path != Target))
            EditorBuildSettings.scenes = EditorBuildSettings.scenes
                .Append(new EditorBuildSettingsScene(Target, true)).ToArray();

        EditorUtility.DisplayDialog("Pavlodar Online",
            $"Сцена создана: {lootKinds} видов лута. Нажмите Play - запустится локальный хост.", "OK");
    }

    [MenuItem("Mangilik/Main Menu Leads To Pavlodar Online")]
    private static void UseFromMainMenu()
    {
        if (!System.IO.File.Exists(Target))
        {
            EditorUtility.DisplayDialog("Pavlodar Online", "Сначала создайте сцену.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var scene = EditorSceneManager.OpenScene(MainMenu);
        var manager = Object.FindAnyObjectByType<NetworkManager>(FindObjectsInactive.Include);
        if (manager == null) return;

        LootSetup.RegisterPrefabs();
        manager.onlineScene = Target;
        EditorUtility.SetDirty(manager);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    [MenuItem("Mangilik/Fix Dark Shadows In Open Scene")]
    private static void FixLighting()
    {
        // Свет не запечён, поэтому ambient от skybox чёрный. Задаём его цветами.
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.6f, 0.7f);
        RenderSettings.ambientEquatorColor = new Color(0.42f, 0.42f, 0.42f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.2f);

        foreach (Light light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (light.type == LightType.Directional)
                light.shadowStrength = 0.75f;
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }
}
