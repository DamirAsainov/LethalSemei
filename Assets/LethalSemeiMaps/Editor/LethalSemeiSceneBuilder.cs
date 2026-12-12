// LethalSemei: one click → a saved, ready-to-play scene for a generated map (Unity 6 / 6000.x; also 2022.3).
// Creates a new scene, builds terrain + panel buildings with stairwells, lighting and fog, bakes the NavMesh
// (AI Navigation package), wires the project's NPCSpawner / ItemSpawner / ObjectPooler to the map markers,
// saves Assets/_Project/Scenes/<Map>.unity and adds it to Build Settings.
// Project types are found by reflection, so this file compiles even if a script is renamed or moved.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public static partial class LethalSemeiTerrainBuilder
{
    const string SceneFolder = "Assets/_Project/Scenes";
    const string ZombiePrefabPath = "Assets/Prefabs/NPC/Zombie3.prefab";

    class LootEntry { public string path; public int price, rarity; public LootEntry(string p, int c, int r) { path = p; price = c; rarity = r; } }
    // rarity: 0 Common, 1 Rare, 2 SuperRare
    static readonly LootEntry[] LootTable =
    {
        new LootEntry("Assets/Prefabs/Items/Kettle.prefab", 150, 0),
        new LootEntry("Assets/Prefabs/Items/Treska.prefab", 120, 0),
        new LootEntry("Assets/Prefabs/Items/Prop_Vase_A.prefab", 250, 0),
        new LootEntry("Assets/Prefabs/Items/Flashlight.prefab", 350, 0),
        new LootEntry("Assets/Prefabs/Items/Axe.prefab", 450, 1),
        new LootEntry("Assets/Prefabs/Items/Benzin.prefab", 550, 1),
        new LootEntry("Assets/Prefabs/Items/Geiger.prefab", 900, 2),
    };

    static readonly Dictionary<string, List<Transform>> collected = new Dictionary<string, List<Transform>>();

    static void Record(string cat, int tier, Transform t)
    {
        string key = tier > 0 ? cat + tier : cat;
        if (!collected.TryGetValue(key, out var list)) collected[key] = list = new List<Transform>();
        list.Add(t);
        if (tier > 0)
        {
            if (!collected.TryGetValue(cat, out var all)) collected[cat] = all = new List<Transform>();
            all.Add(t);
        }
    }

    static List<Transform> Get(params string[] keys)
    {
        var r = new List<Transform>();
        foreach (var k in keys) if (collected.TryGetValue(k, out var l)) r.AddRange(l);
        return r;
    }

    [MenuItem("LethalSemei/Сцены/Создать сцену карты…", priority = 0)]
    static void CreateSceneMenu()
    {
        string dir = EditorUtility.OpenFolderPanel("Папка карты (pavlodar, semey, kurchatov, mine, aul, …)", Application.dataPath, "");
        if (!string.IsNullOrEmpty(dir)) CreateScene(dir);
    }

    [MenuItem("LethalSemei/Сцены/Создать сцены всех карт в папке…", priority = 1)]
    static void CreateAllScenesMenu()
    {
        string root = EditorUtility.OpenFolderPanel("Папка LethalSemeiCities или LethalSemeiTerrains", Application.dataPath, "");
        if (string.IsNullOrEmpty(root)) return;
        foreach (string dir in Directory.GetDirectories(root))
            if (File.Exists(Path.Combine(dir, "terrain.json"))) CreateScene(dir);
    }

    static void CreateScene(string dir) => CreateScene(dir, false);

    static void EnsureTag(string tag)
    {
        var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var tags = tm.FindProperty("tags");
        for (int i = 0; i < tags.arraySize; i++) if (tags.GetArrayElementAtIndex(i).stringValue == tag) return;
        tags.InsertArrayElementAtIndex(tags.arraySize);
        tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
        tm.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log($"[LethalSemei] добавлен тег {tag}");
    }

    static Scene CreateScene(string dir, bool auto)
    {
        EnsureTag("PatrolPoint");
        if (!auto && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return default(Scene);
        string mapName = Path.GetFileName(dir.TrimEnd('/', '\\'));
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, auto ? NewSceneMode.Additive : NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        bool night = File.Exists(Path.Combine(dir, "terrain.json")) && File.ReadAllText(Path.Combine(dir, "terrain.json")).Replace(" ", "").Contains("\"night\":true");
        TerrainMeta tmeta = File.Exists(Path.Combine(dir, "terrain.json")) ? JsonUtility.FromJson<TerrainMeta>(File.ReadAllText(Path.Combine(dir, "terrain.json"))) : null;
        SetupLighting(night, tmeta != null ? tmeta.skybox : null);
        GameObject root;
        interiors = true;
        try
        {
            EditorUtility.DisplayProgressBar("LethalSemei", $"{mapName}: террейн и дома…", 0.2f);
            root = Build(dir, Vector3.zero);
        }
        finally { interiors = false; }
        if (root == null) { EditorUtility.ClearProgressBar(); return scene; }

        if (collected.TryGetValue("note", out var noteMarkers)) LethalSemeiNotesBuilder.Populate(root, dir, new List<Transform>(noteMarkers));
        ValidatePlacement(root);
        EditorUtility.DisplayProgressBar("LethalSemei", $"{mapName}: спавнеры…", 0.6f);
        SetupGameplay(root);
        if (tmeta != null) SetupAmbience(root, tmeta);
        EditorUtility.DisplayProgressBar("LethalSemei", $"{mapName}: NavMesh…", 0.75f);
        BakeNavMesh(root, mapName);
        AddPreviewCamera(root);

        EnsureFolder(SceneFolder);
        string path = $"{SceneFolder}/{Title(mapName)}.unity";
        // a scene with the same path is open in the editor: close it if it has no unsaved edits, otherwise save next to it
        for (int i = SceneManager.sceneCount - 1; i >= 0; i--)
        {
            var other = SceneManager.GetSceneAt(i);
            if (other == scene || other.path != path) continue;
            if (!other.isDirty && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(other, true);
            else path = path.Replace(".unity", " (новая).unity");
        }
        EditorSceneManager.SaveScene(scene, path);
        AddToBuildSettings(path);
        EditorUtility.ClearProgressBar();
        Debug.Log($"[LethalSemei] Сцена готова: {path}. Укажите её как Online Scene у NetworkManager и добавьте Zombie3 и предметы в Registered Spawnable Prefabs.");
        return scene;
    }

    // ------------------------------------------------------------------ unattended build + previews (triggered by BUILD_NOW.txt)
    public static void AutoBuild(string dir)
    {
        var log = new StringBuilder();
        Application.LogCallback cb = (c, st, type) => log.AppendLine(type == LogType.Log ? c : $"{type}: {c}" + (type == LogType.Exception ? "\n" + st : ""));
        Application.logMessageReceived += cb;
        var t0 = DateTime.Now;
        Scene scene = default(Scene);
        try
        {
            scene = CreateScene(dir, true);
            log.AppendLine($"build seconds: {(DateTime.Now - t0).TotalSeconds:F1}");
            foreach (var kv in collected) log.AppendLine($"markers {kv.Key}: {kv.Value.Count}");
            ReportFloating(log);
            RenderPreviews(dir, log);
        }
        catch (Exception e) { log.AppendLine("EXCEPTION: " + e); }
        finally
        {
            Application.logMessageReceived -= cb;
            EditorUtility.ClearProgressBar();
            File.WriteAllText(Path.Combine(dir, "build_log.txt"), log.ToString());
            if (scene.IsValid() && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.Refresh();
        }
    }

    // every placed object: is it hovering above the ground or buried below it? fix it and log what was fixed.
    static readonly string[] SkipPlacement = { "Рельс", "Шпала", "моста", "Пилон", "на мосту", "на воде", "в окне", "над крыльцом", "Water", "Terrain_", "Патрул", "Зомби", "Лут", "Записк", "Старт", "Убежищ", "Точка" };
    static void ValidatePlacement(GameObject root)
    {
        var t = root.GetComponentInChildren<Terrain>(); if (t == null) return;
        float ty = t.transform.position.y;
        int checkedN = 0, floatFix = 0, sunkFix = 0, kin = 0; var notes = new List<string>();
        foreach (Transform group in root.transform)
        {
            if (group.GetComponent<Terrain>() != null) continue;
            foreach (Transform obj in group)
            {
                string n = obj.name;
                if (SkipPlacement.Any(k => n.Contains(k))) continue;
                if (obj.GetComponentsInChildren<MeshFilter>().Length == 0) continue;
                foreach (var rb in obj.GetComponentsInChildren<Rigidbody>()) { if (!rb.isKinematic) { rb.isKinematic = true; kin++; } }
                Bounds b = MeshBounds(obj.gameObject); checkedN++;
                float gmin = float.MaxValue, gmax = float.MinValue;
                for (int ix = -1; ix <= 1; ix++) for (int iz = -1; iz <= 1; iz++)
                {
                    var p = new Vector3(b.center.x + ix * b.extents.x * 0.85f, 0, b.center.z + iz * b.extents.z * 0.85f);
                    float h = t.SampleHeight(p) + ty; gmin = Mathf.Min(gmin, h); gmax = Mathf.Max(gmax, h);
                }
                if (b.min.y > gmin + 0.35f)
                {
                    float d = b.min.y - gmin + 0.05f; obj.position -= Vector3.up * d; floatFix++;
                    if (notes.Count < 40) notes.Add($"висел {d:F2} м: {group.name}/{n}");
                }
                else if (b.max.y < t.SampleHeight(b.center) + ty + 0.15f)
                {
                    // buried at its own centre (a rock half-sunk into a steep slope is fine): lift until half of it shows
                    float gc = t.SampleHeight(b.center) + ty;
                    float d = gc + 0.5f * b.size.y - b.max.y; obj.position += Vector3.up * d; sunkFix++;
                    if (notes.Count < 40) notes.Add($"утонул {d:F2} м: {group.name}/{n}");
                }
            }
        }
        Debug.Log($"[LethalSemei] проверка посадки: объектов {checkedN}, висели {floatFix}, утонули {sunkFix}, физика заморожена у {kin}");
        foreach (var s in notes) Debug.Log("[LethalSemei]   " + s);
    }

    static void ReportFloating(StringBuilder log)
    {
        var t = Terrain.activeTerrain; if (t == null) return;
        int n = 0;
        foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (r.gameObject.scene != SceneManager.GetActiveScene() || r is ParticleSystemRenderer) continue;
            var b = r.bounds; float g = t.SampleHeight(b.center) + t.transform.position.y;
            if (b.min.y - g > 1.5f && b.size.y > 2f && n++ < 25)
                log.AppendLine($"floating: {GetPath(r.transform)} gap={b.min.y - g:F1} size={b.size}");
        }
        log.AppendLine($"floating total: {n}");
    }

    static string GetPath(Transform tr) => tr.parent == null ? tr.name : GetPath(tr.parent) + "/" + tr.name;

    static void RenderPreviews(string dir, StringBuilder log)
    {
        (Vector3 pos, Vector3 look, string name)[] shots = new (Vector3 pos, Vector3 look, string name)[]
        {
            (new Vector3(120, 170, 60), new Vector3(300, 30, 300), "preview_1_overview"),
            (new Vector3(150, 70, 110), new Vector3(205, 30, 198), "preview_2_factory"),
            (new Vector3(300, 70, 300), new Vector3(345, 55, 350), "preview_3_adit"),
            (new Vector3(70, 40, 120), new Vector3(125, 30, 150), "preview_4_village"),
            (new Vector3(28, 12, 84), new Vector3(54, 0, 106), "preview_5_ground_gas"),
            (new Vector3(175, 10, 132), new Vector3(160, 0, 152), "preview_6_ground_shop"),
            (new Vector3(250, 0, 245), new Vector3(275, 0, 270), "preview_7_ground_rails"),
        };
        var tr0 = Terrain.activeTerrain;
        if (!dir.EndsWith("mine") && tr0 != null)
        {
            float S = tr0.terrainData.size.x; Vector3 o = tr0.transform.position;
            Func<float, float, float, Vector3> V = (x, y, z) => o + new Vector3(x * S, y, z * S);
            shots = new (Vector3 pos, Vector3 look, string name)[]
            {
                (V(0.50f, 230, 0.05f), V(0.55f, 0, 0.60f), "preview_1_overview"),
                (V(0.10f, 55, 0.66f), V(0.20f, 0, 0.45f), "preview_2_bridge"),
                (V(0.45f, 70, 0.47f), V(0.66f, 0, 0.62f), "preview_3_center"),
                (V(0.40f, 65, 0.72f), V(0.66f, 0, 0.88f), "preview_4_north"),
                (V(0.80f, 60, 0.36f), V(0.86f, 0, 0.18f), "preview_5_private"),
                (V(0.47f, 0, 0.58f), V(0.53f, 0, 0.64f), "preview_6_ground_yard"),
                (V(0.80f, 0, 0.30f), V(0.84f, 0, 0.24f), "preview_7_ground_private"),
            };
        }
        // hide every other open scene so only the new map is in the shots
        var hidden = new List<GameObject>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var sc = SceneManager.GetSceneAt(i);
            if (sc == SceneManager.GetActiveScene() || !sc.isLoaded) continue;
            foreach (var r in sc.GetRootGameObjects()) if (r.activeSelf) { r.SetActive(false); hidden.Add(r); }
        }
        var go = new GameObject("PreviewCam");
        var cam = go.AddComponent<Camera>();
        cam.farClipPlane = 2000f; cam.fieldOfView = 60f;
        if (RenderSettings.skybox == null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = RenderSettings.fogColor; }
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        var amb = (RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.fogDensity);
        bool dark = RenderSettings.skybox == null;
        foreach (var s in shots)
        {
            if (dark && s.name != "preview_2_bridge")   // review shots: lift ambient so the layout is readable; the bridge shot stays true night
            {
                RenderSettings.ambientSkyColor = new Color(0.45f, 0.48f, 0.55f); RenderSettings.ambientEquatorColor = new Color(0.35f, 0.36f, 0.38f);
                RenderSettings.ambientGroundColor = new Color(0.2f, 0.2f, 0.2f); RenderSettings.fogDensity = 0.004f;
            }
            else { RenderSettings.ambientSkyColor = amb.Item1; RenderSettings.ambientEquatorColor = amb.Item2; RenderSettings.ambientGroundColor = amb.Item3; RenderSettings.fogDensity = amb.Item4; }
            Vector3 p = s.pos, l = s.look;
            var terrain = Terrain.activeTerrain;
            if (terrain != null) { p.y = s.name.Contains("ground") ? terrain.SampleHeight(p) + 1.7f : Mathf.Max(p.y, terrain.SampleHeight(p) + 18f); l.y = terrain.SampleHeight(l) + 2f; }
            go.transform.position = p; go.transform.LookAt(l);
            try
            {
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, s.name + ".png"), tex.EncodeToPNG());
                log.AppendLine("preview ok: " + s.name);
            }
            catch (Exception e) { log.AppendLine("preview failed: " + s.name + " " + e.Message); }
            finally { RenderTexture.active = null; }
        }
        RenderSettings.ambientSkyColor = amb.Item1; RenderSettings.ambientEquatorColor = amb.Item2; RenderSettings.ambientGroundColor = amb.Item3; RenderSettings.fogDensity = amb.Item4;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(go);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
        foreach (var r in hidden) if (r != null) r.SetActive(true);
    }

    static string Title(string n) => n.Length == 0 ? n : char.ToUpperInvariant(n[0]) + n.Substring(1);

    // ------------------------------------------------------------------ lighting
    static void SetupAmbience(GameObject root, TerrainMeta meta)
    {
        if (meta.ambience == null || meta.ambience.Length == 0) return;
        var group = new GameObject("Звуки окружения").transform; group.SetParent(root.transform, false);
        var terrain = root.GetComponentInChildren<Terrain>();
        int n = 0;
        foreach (var a in meta.ambience)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(a.clip);
            if (clip == null) { Debug.LogWarning($"[LethalSemei] нет звука {a.clip}"); continue; }
            var go = new GameObject(a.label); go.transform.SetParent(group, false);
            Vector3 p = new Vector3(a.x, 0, a.z);
            if (terrain != null) p.y = terrain.SampleHeight(root.transform.TransformPoint(p)) + 1.5f;
            go.transform.localPosition = p;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip; src.volume = a.volume; src.spatialBlend = a.spatial == 1 ? 1f : 0f;
            src.rolloffMode = AudioRolloffMode.Logarithmic; src.minDistance = a.minDist; src.maxDistance = a.maxDist;
            src.dopplerLevel = 0f;
            if (a.loop == 1) { src.loop = true; src.playOnAwake = true; src.time = 0f; }
            else
            {
                src.playOnAwake = false;
                var os = go.AddComponent<AmbientOneShot>(); os.minGap = a.minGap > 0 ? a.minGap : 20f; os.maxGap = a.maxGap > 0 ? a.maxGap : 60f;
                os.wanderAroundListener = a.spatial == 0;
                if (a.spatial == 0) { src.spatialBlend = 0.6f; src.minDistance = 10f; src.maxDistance = 80f; }
            }
            n++;
        }
        Debug.Log($"[LethalSemei] звуки окружения: {n}");
    }

    static void SetupLighting(bool night = false, string skyTexture = null)
    {
        if (night)
        {
            var moon = new GameObject("Moon");
            var ml = moon.AddComponent<Light>();
            ml.type = LightType.Directional; ml.intensity = 0.22f; ml.color = new Color(0.55f, 0.65f, 0.9f);
            ml.shadows = LightShadows.Soft; ml.shadowStrength = 0.6f;
            moon.transform.rotation = Quaternion.Euler(28f, 140f, 0f);
            RenderSettings.sun = ml;
            RenderSettings.skybox = null;
            var skyTex = string.IsNullOrEmpty(skyTexture) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(skyTexture);
            if (skyTex != null)
            {
                var imp = AssetImporter.GetAtPath(skyTexture) as TextureImporter;
                if (imp != null && (imp.wrapModeU != TextureWrapMode.Repeat || imp.mipmapEnabled || imp.maxTextureSize < 4096))
                { imp.wrapModeU = TextureWrapMode.Repeat; imp.wrapModeV = TextureWrapMode.Clamp; imp.mipmapEnabled = false; imp.maxTextureSize = 4096; imp.SaveAndReimport(); skyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(skyTexture); }
                string mp = OutFolder + "/NightSky.mat";
                var sky = AssetDatabase.LoadAssetAtPath<Material>(mp);
                if (sky == null) { sky = new Material(Shader.Find("Skybox/Panoramic")); AssetDatabase.CreateAsset(sky, mp); }
                sky.SetTexture("_MainTex", skyTex); sky.SetFloat("_Exposure", 1f); sky.SetFloat("_Rotation", 0f);
                if (sky.HasProperty("_Mapping")) sky.SetFloat("_Mapping", 1f);   // latitude-longitude
                EditorUtility.SetDirty(sky);
                RenderSettings.skybox = sky;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.10f, 0.12f, 0.19f);
            RenderSettings.ambientEquatorColor = new Color(0.06f, 0.07f, 0.10f);
            RenderSettings.ambientGroundColor = new Color(0.02f, 0.02f, 0.025f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.035f, 0.045f, 0.065f);
            RenderSettings.fogDensity = 0.011f;
            RenderSettings.reflectionIntensity = 0.3f;
            return;
        }
        var sun = new GameObject("Sun");
        var light = sun.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 0.9f;
        light.color = new Color(1f, 0.92f, 0.82f);
        light.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(38f, -35f, 0f);
        RenderSettings.sun = light;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.42f, 0.45f, 0.5f);
        RenderSettings.ambientEquatorColor = new Color(0.33f, 0.33f, 0.32f);
        RenderSettings.ambientGroundColor = new Color(0.16f, 0.15f, 0.13f);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.55f, 0.57f, 0.58f);
        RenderSettings.fogDensity = 0.006f;
    }

    static void AddPreviewCamera(GameObject root)
    {
        // editor-only overview camera; the player prefab brings its own camera in play mode
        var cam = new GameObject("Overview Camera (editor only)");
        cam.tag = "EditorOnly";
        var c = cam.AddComponent<Camera>();
        c.farClipPlane = 1500f;
        cam.transform.position = new Vector3(250f, 260f, -60f);
        cam.transform.rotation = Quaternion.Euler(55f, 0f, 0f);
        c.enabled = false;
    }

    // ------------------------------------------------------------------ gameplay wiring
    static Type FindType(string name)
    {
        foreach (var t in TypeCache.GetTypesDerivedFrom<Component>())
            if (t.FullName == name || t.Name == name) return t;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type t;
            try { t = asm.GetTypes().FirstOrDefault(x => x.FullName == name || x.Name == name); }
            catch (Exception) { continue; }
            if (t != null) return t;
        }
        return null;
    }

    static void SetField(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f == null) { Debug.LogWarning($"[LethalSemei] нет поля {field} у {target.GetType().Name}"); return; }
        f.SetValue(target, value);
    }

    static IList TypedList(Type elem)
    {
        return (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elem));
    }

    static void SetupGameplay(GameObject root)
    {
        Type netId = FindType("Mirror.NetworkIdentity");
        Type npcSpawner = FindType("NPCSpawner");
        Type itemSpawner = FindType("UpdatedSpawner.ItemSpawner");
        Type pooler = FindType("UpdatedSpawner.ObjectPooler");
        Type spawnable = FindType("UpdatedSpawner.SpawnableItem");
        Type rarity = FindType("UpdatedSpawner.Rarity");
        var systems = new GameObject("Gameplay").transform;
        systems.SetParent(root.transform, false);

        // zombies: one spawner per phase; day is on, evening/night are switched on by your time-of-day logic
        var zombie = AssetDatabase.LoadAssetAtPath<GameObject>(ZombiePrefabPath)
                     ?? AssetDatabase.FindAssets("Zombie t:Prefab").Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault();
        if (npcSpawner != null && netId != null)
        {
            string[] phase = { "день", "вечер", "ночь" };
            int[] maxCount = { 6, 10, 16 };
            for (int p = 1; p <= 3; p++)
            {
                var pts = Get("zombie" + p);
                if (p == 1 && pts.Count == 0) pts = Get("zombie");          // maps without phases
                if (pts.Count == 0) continue;
                var go = new GameObject($"Zombies — {phase[p - 1]}");
                go.transform.SetParent(systems, false);
                go.AddComponent(netId);
                var sp = (Behaviour)go.AddComponent(npcSpawner);
                SetField(sp, "npcPrefab", zombie);
                SetField(sp, "spawnPoints", pts);
                SetField(sp, "maxNPCCount", maxCount[p - 1]);
                SetField(sp, "spawnInterval", p == 3 ? 5f : 10f);
                sp.enabled = p == 1;
            }
            if (zombie == null) Debug.LogWarning("[LethalSemei] префаб зомби не найден — назначьте npcPrefab вручную");
        }
        else Debug.LogWarning($"[LethalSemei] зомби не настроены: NPCSpawner={(npcSpawner != null)}, NetworkIdentity={(netId != null)}");

        // loot: one pooler + one ItemSpawner per tier on a single networked object (pooler starts first)
        if (itemSpawner != null && pooler != null && spawnable != null && rarity != null && netId != null)
        {
            var go = new GameObject("Loot");
            go.transform.SetParent(systems, false);
            go.AddComponent(netId);
            var pool = go.AddComponent(pooler);
            Type poolItem = pooler.GetNestedType("PoolItem");
            var poolList = TypedList(poolItem);
            var items = TypedList(spawnable);
            foreach (var e in LootTable)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(e.path);
                if (prefab == null) { Debug.LogWarning($"[LethalSemei] нет предмета {e.path}"); continue; }
                var pi = Activator.CreateInstance(poolItem);
                SetField(pi, "tag", prefab.name); SetField(pi, "prefab", prefab); SetField(pi, "size", 25);
                poolList.Add(pi);
                var si = Activator.CreateInstance(spawnable);
                SetField(si, "prefab", prefab); SetField(si, "price", e.price); SetField(si, "rarity", Enum.ToObject(rarity, e.rarity));
                items.Add(si);
            }
            SetField(pool, "itemsToPool", poolList);
            bool tiered = Get("loot1", "loot2", "loot3").Count > 0;
            var tiers = new List<KeyValuePair<List<Transform>, int>>();
            if (tiered)
            {
                tiers.Add(new KeyValuePair<List<Transform>, int>(Get("loot1", "lootpoint"), 3000));
                tiers.Add(new KeyValuePair<List<Transform>, int>(Get("loot2"), 3000));
                tiers.Add(new KeyValuePair<List<Transform>, int>(Get("loot3", "bunker"), 4500));
            }
            else tiers.Add(new KeyValuePair<List<Transform>, int>(Get("loot", "lootpoint", "bunker"), 6000));
            foreach (var tier in tiers)
            {
                var pts = tier.Key; int budget = tier.Value;
                if (pts.Count == 0) continue;
                var spn = go.AddComponent(itemSpawner);
                SetField(spn, "items", items);
                SetField(spn, "spawnPoints", pts);
                SetField(spn, "budget", budget);
            }
        }
        else Debug.LogWarning("[LethalSemei] ItemSpawner / ObjectPooler не найдены — лут не настроен");

        // patrol manager (optional, the project has PatrolPointManager)
        Type ppm = FindType("PatrolPointManager");
        if (ppm != null)
        {
            var go = new GameObject("Patrol Manager");
            go.transform.SetParent(systems, false);
            var c = go.AddComponent(ppm);
            SetField(c, "patrolPoints", Get("patrol"));
        }
        EditorUtility.SetDirty(root);
    }

    // ------------------------------------------------------------------ navmesh
    static void BakeNavMesh(GameObject root, string mapName)
    {
        Type surfaceType = FindType("Unity.AI.Navigation.NavMeshSurface");
        if (surfaceType == null) { Debug.LogWarning("[LethalSemei] пакет AI Navigation не найден — NavMesh не запечён"); return; }
        var surface = root.AddComponent(surfaceType);
        var collect = surfaceType.GetProperty("collectObjects");
        if (collect != null) collect.SetValue(surface, Enum.ToObject(collect.PropertyType, 0));        // All
        var useGeo = surfaceType.GetProperty("useGeometry");
        if (useGeo != null) useGeo.SetValue(surface, Enum.ToObject(useGeo.PropertyType, 1));          // PhysicsColliders
        surfaceType.GetMethod("BuildNavMesh")?.Invoke(surface, null);
        var dataProp = surfaceType.GetProperty("navMeshData");
        if (dataProp?.GetValue(surface) is UnityEngine.Object data)
        {
            EnsureFolder(SceneFolder);
            string p = AssetDatabase.GenerateUniqueAssetPath($"{SceneFolder}/{Title(mapName)}_NavMesh.asset");
            AssetDatabase.CreateAsset(data, p);
        }
    }

    static void AddToBuildSettings(string path)
    {
        var list = EditorBuildSettings.scenes.ToList();
        if (list.Any(s => s.path == path)) return;
        list.Add(new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = list.ToArray();
    }
}
