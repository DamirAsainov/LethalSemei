using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mirror;
using Transports;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Собирает сцену Pavlodarv2 по схеме карты (map.json + ground.jpg): сетка кварталов 100 x 100 м,
/// панельки генератором V2, мечеть с парком, трамвай. Повторный запуск пересобирает сцену.
/// </summary>
public static class PavlodarV2Builder
{
    private const string Data = "Assets/Scenes/Test Damir/Pavlodarv2Data";
    private const string Target = "Assets/Scenes/Test Damir/Pavlodarv2.unity";
    private const string Stamp = "Library/Pavlodarv2.built";
    private const string Backup = "Backups/Pavlodarv2.unity";
    private const string MosqueSource = "Assets/Scenes/Test Damir/Pavlodar.unity";
    private const string Mosque = "Assets/Models/Buildings/Mashhur/Moshee.fbx";
    private const string Panelka = "Assets/Prefabs/Test level generation/Panelka.prefab";
    private const string Player = "Assets/Prefabs/Hero/Character V4 offline.prefab";
    private const string Props = "Assets/Prefabs/Props/";
    private const float Cell = 100f, TrackOffset = 2.5f;
    private static float sizeX, sizeZ;

    [Serializable] private class Map { public float sizeX, sizeZ; public Building[] buildings; public Line[] rails; public Fence[] fences; public float domeX, domeZ, entranceX, entranceZ; public float[] parkedZ; public Point[] points; public Spot[] trees; }
    [Serializable] private class Building { public float x, z, w, d, yaw; public int floors; public string label, kind; }
    [Serializable] private class Line { public Spot[] points; }
    [Serializable] private class Spot { public float x, z; }
    [Serializable] private class Fence { public float x1, z1, x2, z2; }
    [Serializable] private class Point { public string kind; public float x, z; public string note; }

    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    private static Transform grid;

    [InitializeOnLoadMethod]
    private static void AutoRun()
    {
        if (!File.Exists(Data + "/map.json")) return;
        // Пересборка, если сцену собирали по другой версии схемы (сохранение сцены не в счёт)
        if (File.Exists(Target) && File.Exists(Stamp) && File.ReadAllText(Stamp) == MapHash()) return;
        // Два delayCall: сначала PropsSetup должен успеть создать префаб трамвая
        EditorApplication.delayCall += () => EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var active = SceneManager.GetActiveScene();
            bool wasOpen = active.path == Target;
            if (active.isDirty)
            {
                Debug.Log("Pavlodarv2: в открытой сцене есть несохранённые правки, запустите Mangilik > Create Pavlodarv2 Scene.");
                return;
            }
            if (wasOpen) EditorSceneManager.OpenScene(MosqueSource);
            if (string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            {
                Debug.Log("Pavlodarv2: открыта несохранённая сцена, запустите Mangilik > Create Pavlodarv2 Scene.");
                return;
            }
            Build();
            if (wasOpen) EditorSceneManager.OpenScene(Target);
        };
    }

    [MenuItem("Mangilik/Create Pavlodarv2 Scene")]
    private static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (File.Exists(Target) &&
            !EditorUtility.DisplayDialog("Pavlodarv2", "Сцена уже есть. Пересобрать? Ручные правки в ней пропадут.", "Пересобрать", "Отмена"))
            return;

        var open = SceneManager.GetActiveScene();
        if (open.path == Target || string.IsNullOrEmpty(open.path))
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        if (string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            EditorSceneManager.OpenScene(MosqueSource);
        Build();
    }

    private static void Build()
    {
        SelfCheck();
        var map = JsonUtility.FromJson<Map>(File.ReadAllText(Data + "/map.json"));
        sizeX = map.sizeX;
        sizeZ = map.sizeZ;
        materials.Clear();
        var mosqueMaterials = ReadMosqueMaterials();

        var previous = SceneManager.GetActiveScene();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        try
        {
            Lighting();
            Ground();
            grid = new GameObject("Grid").transform;
            var footprints = map.buildings.Where(b => b.kind == "panel" || b.kind == "public").Select(FootprintOf).ToList();
            int panels = Buildings(map, footprints);
            footprints.Add(PlaceMosque(map, mosqueMaterials));
            Park(map, footprints);
            foreach (var t in grid.GetComponentsInChildren<Transform>())
                GameObjectUtility.SetStaticEditorFlags(t.gameObject,
                    StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            Trams(map);
            Spawn(map);

            if (File.Exists(Target))
            {
                // Прошлая версия сцены на случай ручных правок, вне Assets
                Directory.CreateDirectory(Path.GetDirectoryName(Backup));
                File.Copy(Target, Backup, true);
            }
            EditorSceneManager.SaveScene(scene, Target);
            File.WriteAllText(Stamp, MapHash());
            Debug.Log($"Pavlodarv2: сцена готова, блоков панелек {panels}. {Target}");
        }
        finally
        {
            SceneManager.SetActiveScene(previous);
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static string MapHash() => Hash128.Compute(File.ReadAllText(Data + "/map.json")).ToString();

    private static PanelHouseGeneratorV2.Footprint FootprintOf(Building b)
    {
        // Размер округляется до модулей, как его построит генератор
        bool panel = b.kind == "panel";
        Vector2 size = panel
            ? new Vector2(Modules(b.w), Modules(b.d)) * PanelHouseGeneratorV2.Module
            : new Vector2(b.w, b.d);
        // Схема крутит против часовой стрелки, Unity по часовой
        return new PanelHouseGeneratorV2.Footprint { center = new Vector2(b.x, b.z), size = size, yaw = -b.yaw, floors = b.floors };
    }

    private static int Modules(float metres) => Mathf.Max(1, Mathf.RoundToInt(metres / PanelHouseGeneratorV2.Module));

    private static Transform CellAt(float x, float z)
    {
        int countX = Mathf.CeilToInt(sizeX / Cell), countZ = Mathf.CeilToInt(sizeZ / Cell);
        string name = $"Cell {Mathf.Clamp((int)(x / Cell), 0, countX - 1)}_{Mathf.Clamp((int)(z / Cell), 0, countZ - 1)}";
        Transform cell = grid.Find(name);
        if (cell == null)
        {
            cell = new GameObject(name).transform;
            cell.SetParent(grid);
        }
        return cell;
    }

    private static int Buildings(Map map, List<PanelHouseGeneratorV2.Footprint> footprints)
    {
        var old = new SerializedObject(AssetDatabase.LoadAssetAtPath<GameObject>(Panelka).GetComponentInChildren<PanelHouseGenerator>(true));
        GameObject[] Array(string field)
        {
            var property = old.FindProperty(field);
            return Enumerable.Range(0, property.arraySize).Select(i => (GameObject)property.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        }
        var doors = Array("doorPrefabs");
        var stairs = Array("stairsPrefabs");
        var balconies = Array("bacloniesPrefabs");
        var lower = (GameObject)old.FindProperty("lowerWallPrefab").objectReferenceValue;
        var upper = (GameObject)old.FindProperty("upperWallPrefab").objectReferenceValue;

        int panels = 0, index = 0, own = 0;
        foreach (var b in map.buildings)
        {
            var position = new Vector3(b.x, 0f, b.z);
            var rotation = Quaternion.Euler(0f, -b.yaw, 0f);
            Transform cell = CellAt(b.x, b.z);
            index++;

            if (b.kind == "panel")
            {
                var house = new GameObject(b.label).AddComponent<PanelHouseGeneratorV2>();
                house.transform.SetParent(cell);
                house.transform.SetPositionAndRotation(position, rotation);
                house.doorPrefabs = doors;
                house.stairsPrefabs = stairs;
                house.balconyPrefabs = balconies;
                house.lowerWallPrefab = lower;
                house.upperWallPrefab = upper;
                house.floors = b.floors;
                house.lengthModules = Modules(b.w);
                house.depthModules = Modules(b.d);
                house.seed = index * 7919;
                // footprints идут в том же порядке, что panel/public в map.buildings
                house.neighbours = footprints.Where((_, i) => i != own).ToList();
                house.Generate();
                panels += house.transform.Find("Panels").childCount - 1;
                own++;
            }
            else if (b.kind == "public")
            {
                Box(cell, b.label, position, rotation, new Vector3(b.w, b.floors * 3.3f, b.d), new Color(0.72f, 0.6f, 0.47f));
                own++;
            }
            else if (b.kind == "house")
            {
                var walls = Box(cell, b.label, position, rotation, new Vector3(b.w, 3f, b.d), new Color(0.85f, 0.78f, 0.62f));
                var roof = Box(walls.transform, "Крыша", Vector3.zero, rotation, Vector3.one, new Color(0.45f, 0.3f, 0.25f));
                roof.transform.localPosition = new Vector3(0f, 0.6f, 0f);
                roof.transform.localScale = new Vector3(1.08f, 0.25f, 1.08f);
                Object.DestroyImmediate(roof.GetComponent<Collider>());
            }
            else if (b.kind == "barricade")
                Barricade(cell, position, rotation, b.w);
            else if (b.kind == "fountain")
            {
                var bowl = Primitive(PrimitiveType.Cylinder, cell, b.label, new Color(0.6f, 0.65f, 0.68f));
                bowl.transform.position = position + Vector3.up * 0.5f;
                bowl.transform.localScale = new Vector3(b.w, 0.5f, b.d);
                Object.DestroyImmediate(bowl.GetComponent<Collider>());
                bowl.AddComponent<MeshCollider>();
            }
            else if (b.kind != "mosque") // киоски, машины, автобус, скамейки, стройка — простые укрытия
            {
                float height = b.kind == "car" ? 1.5f : b.kind == "bus" ? 3f : b.kind == "kiosk" ? 3f : 1f;
                Color color = b.kind == "car" ? new Color(0.29f, 0.31f, 0.35f) : b.kind == "bus" ? new Color(0.79f, 0.64f, 0.15f) : new Color(0.6f, 0.55f, 0.48f);
                Box(cell, b.label, position, rotation, new Vector3(b.w, height, b.d), color);
            }
        }
        return panels;
    }

    private static void Barricade(Transform cell, Vector3 position, Quaternion rotation, float length)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props + "Barrier.prefab");
        if (prefab == null)
        {
            Box(cell, "Баррикада", position, rotation, new Vector3(length, 1.2f, 2f), new Color(0.94f, 0.55f, 0.18f));
            return;
        }
        Bounds bounds = BoundsOf(prefab);
        bool alongZ = bounds.size.z > bounds.size.x;
        float step = Mathf.Max(1f, alongZ ? bounds.size.z : bounds.size.x);
        int count = Mathf.Max(1, Mathf.RoundToInt(length / step));
        for (int i = 0; i < count; i++)
        {
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            piece.transform.SetParent(cell);
            piece.transform.SetPositionAndRotation(position + rotation * Vector3.right * ((i - (count - 1) / 2f) * step),
                rotation * Quaternion.Euler(0f, alongZ ? 90f : 0f, 0f));
        }
    }

    // Мечеть: настроенные материалы берутся из старой сцены Павлодара, где модель уже стоит
    private static Dictionary<string, Material[]> ReadMosqueMaterials()
    {
        var result = new Dictionary<string, Material[]>();
        if (!File.Exists(MosqueSource)) return result;
        var source = SceneManager.GetSceneByPath(MosqueSource);
        bool opened = !source.isLoaded;
        if (opened) source = EditorSceneManager.OpenScene(MosqueSource, OpenSceneMode.Additive);
        foreach (var renderer in source.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Renderer>(true)))
            if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(renderer.gameObject) == Mosque)
                result[renderer.name] = renderer.sharedMaterials;
        if (opened) EditorSceneManager.CloseScene(source, true);
        return result;
    }

    private static PanelHouseGeneratorV2.Footprint PlaceMosque(Map map, Dictionary<string, Material[]> saved)
    {
        var mosque = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Mosque));
        mosque.name = "Мечеть Машхур Жусупа";
        var renderers = mosque.GetComponentsInChildren<Renderer>();
        foreach (var renderer in renderers)
            if (saved.TryGetValue(renderer.name, out Material[] original)) renderer.sharedMaterials = original;

        // Купол на схеме 54 м, в модели со шпилем это около 58 м
        mosque.transform.localScale *= 58.6f / BoundsOf(mosque).size.y;

        Vector3 Dome()
        {
            var dome = renderers.FirstOrDefault(r => r.name == "Sphere020.002");
            return dome != null ? dome.bounds.center : BoundsOf(mosque).center;
        }
        // Лестница идёт от купола на восток, к отметке входа на схеме
        var toEntrance = new Vector3(map.entranceX - map.domeX, 0f, map.entranceZ - map.domeZ);
        Vector3 stairs = Vector3.ProjectOnPlane(BoundsOf(mosque).center - Dome(), Vector3.up);
        if (stairs.sqrMagnitude > 1f)
            mosque.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(stairs, toEntrance, Vector3.up), Vector3.up) * mosque.transform.rotation;

        Vector3 offset = new Vector3(map.domeX, 0f, map.domeZ) - Dome();
        offset.y = -BoundsOf(mosque).min.y;
        mosque.transform.position += offset;

        foreach (var filter in mosque.GetComponentsInChildren<MeshFilter>())
            filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        mosque.transform.SetParent(CellAt(map.domeX, map.domeZ), true);

        // Прямоугольник "зал + лестница", чтобы деревья не росли сквозь мечеть
        const float behind = 30f, ahead = 86f, width = 62f;
        Vector3 axis = toEntrance.normalized;
        Vector3 center = new Vector3(map.domeX, 0f, map.domeZ) + axis * ((ahead - behind) / 2f);
        return new PanelHouseGeneratorV2.Footprint
        {
            center = new Vector2(center.x, center.z),
            size = new Vector2(ahead + behind, width),
            yaw = Vector3.SignedAngle(Vector3.right, axis, Vector3.up),
        };
    }

    private static void Park(Map map, List<PanelHouseGeneratorV2.Footprint> footprints)
    {
        var trees = Enumerable.Range(1, 3)
            .Select(i => AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/DownloadedAssets/Tree_Packs/URP_Tree_Pack/Prefabs/URP_Tree_{i}.prefab"))
            .Where(p => p != null).ToArray();
        var track = map.rails[0].points.Select((p, i) => new Vector3((p.x + map.rails[1].points[i].x) / 2f, 0f, (p.z + map.rails[1].points[i].z) / 2f)).ToArray();
        var random = new System.Random(1);

        foreach (var spot in map.trees)
        {
            var position = new Vector3(spot.x, 0f, spot.z);
            if (trees.Length == 0) break;
            if (footprints.Any(f => f.Contains(position)) || DistanceToLine(position, track) < 7f) continue;
            var tree = (GameObject)PrefabUtility.InstantiatePrefab(trees[random.Next(trees.Length)]);
            tree.transform.SetParent(CellAt(spot.x, spot.z));
            tree.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, random.Next(360), 0f) * tree.transform.rotation);
            tree.transform.localScale *= 0.8f + (float)random.NextDouble() * 0.4f;
        }

        var iron = new Color(0.16f, 0.2f, 0.18f);
        foreach (var f in map.fences)
        {
            var from = new Vector3(f.x1, 0f, f.z1);
            var to = new Vector3(f.x2, 0f, f.z2);
            var rotation = Quaternion.LookRotation(to - from);
            int count = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(from, to) / 4f));
            float step = Vector3.Distance(from, to) / count;
            for (int i = 0; i < count; i++)
            {
                if (i % 10 == 5) continue; // калитка каждые ~40 м
                Vector3 middle = Vector3.Lerp(from, to, (i + 0.5f) / count);
                Box(CellAt(middle.x, middle.z), "Ограда", middle, rotation, new Vector3(0.12f, 1.1f, step - 0.3f), iron);
            }
        }
    }

    private static float DistanceToLine(Vector3 point, Vector3[] line)
    {
        float best = float.MaxValue;
        for (int i = 1; i < line.Length; i++)
        {
            Vector3 segment = line[i] - line[i - 1];
            float t = Mathf.Clamp01(Vector3.Dot(point - line[i - 1], segment) / segment.sqrMagnitude);
            best = Mathf.Min(best, Vector3.Distance(point, line[i - 1] + segment * t));
        }
        return best;
    }

    private static void Trams(Map map)
    {
        var parent = new GameObject("Трамвай").transform;
        // Ось путей со схемы, концы обрезаны по краям карты
        var axis = map.rails[0].points
            .Select((p, i) => new Vector3((p.x + map.rails[1].points[i].x) / 2f, 0.12f, Mathf.Clamp((p.z + map.rails[1].points[i].z) / 2f, 12f, sizeZ - 12f)))
            .ToArray();
        // Сдвиг вбок от оси: путь изгибается, просто по X нельзя
        Vector3[] Shift(float by) => axis.Select((p, i) =>
        {
            Vector3 along = axis[Mathf.Min(i + 1, axis.Length - 1)] - axis[Mathf.Max(i - 1, 0)];
            return p + Vector3.Cross(Vector3.up, along).normalized * -by;
        }).ToArray();

        var steel = new Color(0.35f, 0.33f, 0.31f);
        foreach (float rail in new[] { -TrackOffset - 0.75f, -TrackOffset + 0.75f, TrackOffset - 0.75f, TrackOffset + 0.75f })
        {
            var line = Shift(rail);
            for (int i = 1; i < line.Length; i++)
            {
                var piece = Box(parent, "Рельс", Vector3.zero, Quaternion.LookRotation(line[i] - line[i - 1]),
                    new Vector3(0.15f, 0.12f, Vector3.Distance(line[i - 1], line[i])), steel);
                piece.transform.position = (line[i - 1] + line[i]) / 2f - Vector3.up * 0.06f;
                Object.DestroyImmediate(piece.GetComponent<Collider>());
            }
        }

        var moving = Tram(parent, "Трамвай (ездит)");
        var shuttle = moving.AddComponent<TramShuttle>();
        shuttle.path = Shift(TrackOffset).Reverse().ToArray(); // с юга на север
        shuttle.Place(0f);
        var body = moving.AddComponent<Rigidbody>();
        body.isKinematic = true;

        // Брошенные вагоны №5 и №8 стоят на соседнем пути
        var parked = Shift(-TrackOffset);
        foreach (float z in map.parkedZ)
        {
            var tram = Tram(parent, "Брошенный трамвай");
            var place = tram.AddComponent<TramShuttle>();
            place.path = parked;
            float distance = 0f;
            for (int i = 1; i < parked.Length; i++)
            {
                float segment = Vector3.Distance(parked[i - 1], parked[i]);
                if (parked[i].z <= z)
                {
                    distance += segment * Mathf.InverseLerp(parked[i - 1].z, parked[i].z, z);
                    break;
                }
                distance += segment;
            }
            place.Place(distance);
            Object.DestroyImmediate(place);
        }

        var stop = AssetDatabase.LoadAssetAtPath<GameObject>(Props + "BusStopA.prefab");
        var point = map.points.FirstOrDefault(p => p.kind == "stop");
        if (stop != null && point != null)
        {
            var shelter = (GameObject)PrefabUtility.InstantiatePrefab(stop);
            shelter.transform.SetParent(parent);
            shelter.transform.position = new Vector3(point.x + TrackOffset + 3f, 0f, point.z);
            shelter.transform.rotation = Quaternion.Euler(0f, -90f, 0f) * shelter.transform.rotation;
        }
    }

    // Вагон длиной вдоль +Z с опорной точкой снизу по центру
    private static GameObject Tram(Transform parent, string name)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Props + "Tatra.prefab");
        if (prefab == null)
        {
            Debug.LogWarning("Pavlodarv2: нет Props/Tatra.prefab, вместо трамвая коробка. Выполните Mangilik > Setup Downloaded Props и пересоберите сцену.");
            Box(root.transform, "Коробка", new Vector3(0f, 1.6f, 0f), Quaternion.identity, new Vector3(2.6f, 3.2f, 15f), new Color(0.82f, 0.24f, 0.24f))
                .transform.localPosition = new Vector3(0f, 1.6f, 0f);
            return root;
        }
        var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        model.transform.SetParent(root.transform);
        model.transform.localPosition = Vector3.zero;
        Bounds bounds = BoundsOf(model);
        if (bounds.size.x > bounds.size.z) model.transform.localRotation = Quaternion.Euler(0f, 90f, 0f) * model.transform.localRotation;
        // Вогнутый MeshCollider нельзя двигать с Rigidbody, поэтому одна коробка по габаритам
        foreach (var collider in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(collider);
        bounds = BoundsOf(model);
        var box = root.AddComponent<BoxCollider>();
        box.center = bounds.center - root.transform.position;
        box.size = bounds.size;
        return root;
    }

    private static void Spawn(Map map)
    {
        var start = map.points.First(p => p.kind == "start");
        var position = new Vector3(start.x, 1.2f, start.z);
        var spawn = new GameObject("SpawnPosition");
        spawn.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, -90f, 0f));
        spawn.AddComponent<NetworkStartPosition>();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Player);
        if (prefab == null) return;
        var player = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        player.transform.SetPositionAndRotation(position, spawn.transform.rotation);
    }

    private static void Lighting()
    {
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.75f;
        sun.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
        RenderSettings.sun = sun;
        RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.55f, 0.6f, 0.7f);
        RenderSettings.ambientEquatorColor = new Color(0.42f, 0.42f, 0.42f);
        RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.2f);
    }

    // Террейн 500 x 500 с картинкой улиц и дорожек из схемы
    private static void Ground()
    {
        AssetDatabase.ImportAsset(Data + "/ground.png");
        var layer = new TerrainLayer
        {
            diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Data + "/ground.png"),
            tileSize = new Vector2(sizeX, sizeZ),
        };
        AssetDatabase.CreateAsset(layer, Data + "/ground.terrainlayer");
        var data = new TerrainData { heightmapResolution = 33, size = new Vector3(sizeX, 10f, sizeZ) };
        AssetDatabase.CreateAsset(data, Data + "/ground.asset");
        data.terrainLayers = new[] { layer };
        Terrain.CreateTerrainGameObject(data).name = "Ground";
    }

    private static GameObject Primitive(PrimitiveType type, Transform parent, string name, Color color)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent);
        string key = ColorUtility.ToHtmlStringRGB(color);
        if (!materials.TryGetValue(key, out Material material))
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
            material.SetFloat("_Smoothness", 0.1f);
            AssetDatabase.CreateAsset(material, $"{Data}/color_{key}.mat");
            materials[key] = material;
        }
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    /// <summary>Коробка, стоящая на точке position.</summary>
    private static GameObject Box(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 size, Color color)
    {
        var box = Primitive(PrimitiveType.Cube, parent, name, color);
        box.transform.SetPositionAndRotation(position + Vector3.up * size.y / 2f, rotation);
        box.transform.localScale = size;
        return box;
    }

    private static Bounds BoundsOf(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds bounds = renderers[0].bounds;
        foreach (var r in renderers) bounds.Encapsulate(r.bounds);
        return bounds;
    }

    private static void SelfCheck()
    {
        var turned = new PanelHouseGeneratorV2.Footprint { center = new Vector2(10f, 10f), size = new Vector2(20f, 4f), yaw = -90f };
        Debug.Assert(turned.Contains(new Vector3(10f, 0f, 19f)), "Footprint: повёрнутый дом должен тянуться вдоль Z");
        Debug.Assert(!turned.Contains(new Vector3(19f, 0f, 10f)), "Footprint: поперёк он узкий");
        Debug.Assert(Modules(127.3f) == 25 && Modules(1f) == 1, "Modules: округление до блоков по 5 м");
        Debug.Assert(Mathf.Approximately(DistanceToLine(new Vector3(3f, 0f, 5f), new[] { Vector3.zero, new Vector3(0f, 0f, 10f) }), 3f), "DistanceToLine");
    }
}
