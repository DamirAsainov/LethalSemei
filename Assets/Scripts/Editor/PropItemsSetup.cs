using System.Collections.Generic;
using System.IO;
using System.Linq;
using MangilikDays.Core;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UpdatedSpawner;

/// <summary>
/// Делает из моделей Assets/Prefabs/Props подбираемые предметы лута: ItemSO, иконку, сетевой префаб
/// и добавляет их в спавнер онлайн-Павлодара. Запускается сам, когда модели готовы; повторно — из меню.
/// </summary>
public static class PropItemsSetup
{
    private const string ItemsFolder = "Assets/Prefabs/Items";
    private const string DataFolder = "Assets/Resourses/Items";
    private const string IconFolder = "Assets/Resourses/Items/Icons";
    private const string OnlineScene = "Assets/Scenes/Online/Pavlodar Online.unity";

    private class Def
    {
        public string prefab, prop, title, offsetsFrom;
        public float scale = 1f, mass;
        public Vector2Int price, radiation, fuel;
        public bool ball, twoCarriers;
    }

    private static readonly Def[] Items =
    {
        new Def { prefab = "Jerrycan20L", prop = "Jerrycan", title = "Jerrycan 20L", offsetsFrom = "Canistra", mass = 18f,
            price = new Vector2Int(2500, 4500), radiation = new Vector2Int(0, 20), fuel = new Vector2Int(15, 20) },
        new Def { prefab = "Samovar", prop = "Samovar", title = "Samovar", offsetsFrom = "Kettle", mass = 8f,
            price = new Vector2Int(2000, 6000), radiation = new Vector2Int(30, 120) },
        new Def { prefab = "MilitaryBox", prop = "AmmoBox", title = "Military Box", offsetsFrom = "Canistra", mass = 25f,
            price = new Vector2Int(1500, 3500), radiation = new Vector2Int(20, 90), twoCarriers = true },
        new Def { prefab = "Football", prop = "Football", title = "Football", offsetsFrom = "Canistra", mass = 0.45f,
            scale = 0.4f, // модель 55 см, настоящий мяч 22 см
            price = new Vector2Int(200, 600), radiation = new Vector2Int(5, 40), ball = true },
    };

    [InitializeOnLoadMethod]
    private static void RunOnce()
    {
        // Второй delayCall: сначала PropsSetup должен успеть сделать сами модели
        EditorApplication.delayCall += () => EditorApplication.delayCall += () =>
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && Items.All(d => File.Exists(PropPath(d))) &&
                Items.Any(d => !File.Exists(ItemPath(d))))
                Run();
        };
    }

    [MenuItem("Mangilik/Create Items From Props")]
    public static void Run()
    {
        if (!AssetDatabase.IsValidFolder(IconFolder))
            AssetDatabase.CreateFolder(DataFolder, "Icons");

        var prefabs = new List<(GameObject prefab, Def def)>();
        foreach (Def def in Items)
            prefabs.Add((Create(def), def));

        AssetDatabase.SaveAssets();
        AddToOnlineScene(prefabs);
        Debug.Log("PropItems: готово " + string.Join(", ", prefabs.Select(p => p.prefab.name)));
    }

    private static string PropPath(Def def) => $"Assets/Prefabs/Props/{def.prop}.prefab";
    private static string ItemPath(Def def) => $"{ItemsFolder}/{def.prefab}.prefab";

    private static GameObject Create(Def def)
    {
        var prop = AssetDatabase.LoadAssetAtPath<GameObject>(PropPath(def));
        var root = new GameObject(def.prefab) { layer = 3 }; // слой, по которому инвентарь ищет предметы
        var model = (GameObject)PrefabUtility.InstantiatePrefab(prop);
        model.transform.SetParent(root.transform, false);
        model.transform.localScale = Vector3.one * def.scale;
        foreach (Collider c in model.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(c); // коллайдер нужен только на корне

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>();
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);

        var body = root.AddComponent<Rigidbody>();
        body.mass = def.mass;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        if (def.ball)
        {
            var sphere = root.AddComponent<SphereCollider>();
            sphere.center = bounds.center;
            sphere.radius = bounds.extents.y;
            sphere.sharedMaterial = Bouncy();
            body.angularDamping = 0.5f;
        }
        else
        {
            var box = root.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
        }

        root.AddComponent<NetworkIdentity>();
        root.AddComponent<NetworkTransformReliable>().syncDirection = SyncDirection.ServerToClient;
        var item = root.AddComponent<SimpleItem>();
        item.rb = body;
        item.itemSO = Data(def, prop);
        if (def.ball) root.AddComponent<Kickable>();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, ItemPath(def));
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static ItemSO Data(Def def, GameObject prop)
    {
        string path = $"{DataFolder}/{def.title}.asset";
        var data = AssetDatabase.LoadAssetAtPath<ItemSO>(path);
        if (data != null) return data; // уже есть: не затираем настроенные руками значения

        data = ScriptableObject.CreateInstance<ItemSO>();
        data.itemName = def.title;
        data.type = ItemType.Simple;
        data.minPrice = def.price.x;
        data.maxPrice = def.price.y;
        data.minRadiation = def.radiation.x;
        data.maxRadiation = def.radiation.y;
        data.minFuel = def.fuel.x;
        data.maxFuel = def.fuel.y;
        data.needsTwoCarriers = def.twoCarriers;
        data.itemSprite = Icon(def, prop);

        // Положение в руке берём у похожего предмета, дальше его подгоняют на глаз
        var similar = AssetDatabase.LoadAssetAtPath<ItemSO>($"{DataFolder}/{def.offsetsFrom}.asset");
        if (similar != null)
        {
            data.itemPositionOffset = similar.itemPositionOffset;
            data.itemRotationOffset = similar.itemRotationOffset;
            data.rightHandPosition = similar.rightHandPosition;
            data.rightHandRotation = similar.rightHandRotation;
        }

        AssetDatabase.CreateAsset(data, path);
        return data;
    }

    private static PhysicsMaterial Bouncy()
    {
        const string path = "Assets/Resourses/Items/Ball.physicMaterial";
        var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (material != null) return material;

        material = new PhysicsMaterial("Ball") { bounciness = 0.75f, bounceCombine = PhysicsMaterialCombine.Maximum };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static Sprite Icon(Def def, GameObject prop)
    {
        var preview = new PreviewRenderUtility();
        var instance = Object.Instantiate(prop);
        preview.AddSingleGO(instance);

        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();
        Bounds b = renderers[0].bounds;
        foreach (Renderer r in renderers) b.Encapsulate(r.bounds);

        Camera cam = preview.camera;
        cam.fieldOfView = 30f;
        cam.nearClipPlane = 0.01f;
        cam.farClipPlane = 100f;
        cam.transform.position = b.center + new Vector3(-1f, 0.6f, -1f).normalized * b.extents.magnitude * 3.6f;
        cam.transform.LookAt(b.center);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.12f, 0.12f, 0.12f);
        preview.lights[0].intensity = 1.3f;
        preview.ambientColor = new Color(0.5f, 0.5f, 0.5f);

        preview.BeginStaticPreview(new Rect(0, 0, 256, 256));
        preview.Render(true);
        Texture2D shot = preview.EndStaticPreview();

        string path = $"{IconFolder}/{def.prefab}.png";
        File.WriteAllBytes(path, shot.EncodeToPNG());
        preview.Cleanup();

        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static void AddToOnlineScene(List<(GameObject prefab, Def def)> prefabs)
    {
        if (!File.Exists(OnlineScene)) return;

        Scene scene = SceneManager.GetSceneByPath(OnlineScene);
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(OnlineScene, OpenSceneMode.Additive);

        var spawner = scene.GetRootGameObjects().Select(g => g.GetComponentInChildren<ItemSpawner>(true)).FirstOrDefault(s => s != null);
        if (spawner != null)
        {
            var pooler = spawner.GetComponent<ObjectPooler>();
            foreach (var (prefab, def) in prefabs)
            {
                if (pooler.itemsToPool.Any(p => p.prefab == prefab)) continue;

                int price = (def.price.x + def.price.y) / 2;
                pooler.itemsToPool.Add(new ObjectPooler.PoolItem { tag = prefab.name, prefab = prefab, size = 8 });
                spawner.items.Add(new SpawnableItem { prefab = prefab, price = price, rarity = price >= 4000 ? Rarity.SuperRare : price >= 1500 ? Rarity.Rare : Rarity.Common });
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (opened) EditorSceneManager.CloseScene(scene, true);
    }
}
