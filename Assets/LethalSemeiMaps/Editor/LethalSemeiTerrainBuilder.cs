// LethalSemei: builds a Terrain + markers from a generated variant folder
// (heightmap_513.raw, splat_control.png, trees.csv, terrain.json, objects.json).
// Put this file in any "Editor" folder inside Assets.
// Unity 6 (6000.x), also compiles on 2022.3. Menu: LethalSemei/Сцены/… creates a ready scene; LethalSemei/Terrains/… builds into the open scene.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static partial class LethalSemeiTerrainBuilder
{
    [Serializable] class TerrainMeta
    {
        public string name; public float size; public float height; public int resolution;
        public float waterLevel; public string[] layers; public string[] treePrefabs;
        public DetailMeta[] details;
        public string skybox;
        public AmbientMeta[] ambience;
    }
    [Serializable] public class AmbientMeta { public string label; public string clip; public float x, z, volume = 1, minDist = 5, maxDist = 60, minGap, maxGap; public int spatial, loop = 1; }
    [Serializable] class DetailMeta { public string texture; public string prefab; public string mask; public float minW, maxW, minH, maxH; public string dry, healthy; }
    [Serializable] class Marker { public string cat; public string label; public float x, z, w, h, yaw; public int floors; public string shape; public float elev; public float hgt; public float absY; public string kind; public int tier; public string prefab; public int fit; public float scale; public float sink; public int tile; public float light; public float lightRange; public string lightColor; public int align; }
    [Serializable] class MarkerList { public Marker[] markers; }

    const string OutFolder = "Assets/_Project/Terrains";

    static bool interiors;

    [MenuItem("LethalSemei/Terrains/Build Variant (панельки с подъездами)…")]
    static void BuildOneInteriors() { interiors = true; try { BuildOne(); } finally { interiors = false; } }

    [MenuItem("LethalSemei/Terrains/Build All Variants (панельки с подъездами)…")]
    static void BuildAllInteriors() { interiors = true; try { BuildAll(); } finally { interiors = false; } }

    [MenuItem("LethalSemei/Terrains/Build Variant…")]
    static void BuildOne()
    {
        string dir = EditorUtility.OpenFolderPanel("Папка карты (mine, aul, …, pavlodar, semey, kurchatov)", Application.dataPath, "");
        if (!string.IsNullOrEmpty(dir)) Build(dir, Vector3.zero);
    }

    [MenuItem("LethalSemei/Terrains/Build All Variants…")]
    static void BuildAll()
    {
        string root = EditorUtility.OpenFolderPanel("Папка LethalSemeiTerrains или LethalSemeiCities", Application.dataPath, "");
        if (string.IsNullOrEmpty(root)) return;
        int i = 0;
        foreach (string dir in Directory.GetDirectories(root))
        {
            if (!File.Exists(Path.Combine(dir, "terrain.json"))) continue;
            Build(dir, new Vector3(i * 600f, 0, 0));   // side by side, 100 m apart
            i++;
        }
    }

    static GameObject Build(string dir, Vector3 origin)
    {
        collected.Clear();
        var meta = JsonUtility.FromJson<TerrainMeta>(File.ReadAllText(Path.Combine(dir, "terrain.json")));
        int res = meta.resolution;
        EnsureFolder(OutFolder);

        // ---- heights: raw uint16 little endian, row 0 = south (z = 0)
        byte[] raw = File.ReadAllBytes(Path.Combine(dir, "heightmap_513.raw"));
        if (raw.Length != res * res * 2) { Debug.LogError($"[{meta.name}] heightmap size mismatch"); return null; }
        var heights = new float[res, res];
        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
            {
                int i = (z * res + x) * 2;
                heights[z, x] = (raw[i] | (raw[i + 1] << 8)) / 65535f;
            }

        var td = new TerrainData();
        td.heightmapResolution = res;
        td.size = new Vector3(meta.size, meta.height, meta.size);
        td.SetHeights(0, 0, heights);
        // save first: only a TerrainData that is already an asset keeps its alphamap textures
        string tdPath = AssetDatabase.GenerateUniqueAssetPath($"{OutFolder}/{meta.name}_TerrainData.asset");
        AssetDatabase.CreateAsset(td, tdPath);

        // ---- layers
        var layers = new List<TerrainLayer>();
        for (int i = 0; i < meta.layers.Length; i++)
        {
            TerrainLayer l = null;
            if (meta.layers[i].Contains("|") || !meta.layers[i].EndsWith(".terrainlayer"))
            {
                // "albedo.png|normal.png|tile" → build a layer from raw textures
                string[] f = meta.layers[i].Split('|');
                var alb = AssetDatabase.LoadAssetAtPath<Texture2D>(f[0]);
                if (alb != null)
                {
                    l = new TerrainLayer { diffuseTexture = alb, tileSize = Vector2.one * (f.Length > 2 ? float.Parse(f[2], CultureInfo.InvariantCulture) : 8f) };
                    if (f.Length > 1)
                    {
                        var nimp = AssetImporter.GetAtPath(f[1]) as TextureImporter;
                        if (nimp != null && nimp.textureType != TextureImporterType.NormalMap) { nimp.textureType = TextureImporterType.NormalMap; nimp.SaveAndReimport(); }
                        l.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(f[1]);
                    }
                    AssetDatabase.CreateAsset(l, AssetDatabase.GenerateUniqueAssetPath($"{OutFolder}/{meta.name}_layer{i}.terrainlayer"));
                }
            }
            else l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(meta.layers[i]);
            if (l == null)
            {
                Debug.LogWarning($"[{meta.name}] не найден слой {meta.layers[i]}, создаю заглушку");
                l = new TerrainLayer { diffuseTexture = Texture2D.grayTexture, tileSize = new Vector2(8, 8) };
                AssetDatabase.CreateAsset(l, $"{OutFolder}/{meta.name}_layer{i}_placeholder.terrainlayer");
            }
            layers.Add(l);
        }
        td.terrainLayers = layers.ToArray();

        // ---- splat: PNG RGBA, GetPixel(x, 0) is the south row
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        tex.LoadImage(File.ReadAllBytes(Path.Combine(dir, "splat_control.png")));
        int ar = tex.width;
        td.alphamapResolution = ar;
        int nl = layers.Count;
        var alpha = new float[ar, ar, nl];
        for (int y = 0; y < ar; y++)
            for (int x = 0; x < ar; x++)
            {
                Color c = tex.GetPixel(x, y);
                float[] w = { c.r, c.g, c.b, c.a };
                float sum = 0;
                for (int k = 0; k < nl; k++) sum += w[k];
                if (sum < 1e-4f) { w[0] = 1; sum = 1; }
                for (int k = 0; k < nl; k++) alpha[y, x, k] = w[k] / sum;
            }
        td.SetAlphamaps(0, 0, alpha);
        UnityEngine.Object.DestroyImmediate(tex);

        // ---- trees
        var protos = new List<TreePrototype>();
        foreach (string p in meta.treePrefabs)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (prefab != null) protos.Add(new TreePrototype { prefab = prefab });
            else Debug.LogWarning($"[{meta.name}] не найдено дерево {p}");
        }
        if (protos.Count > 0)
        {
            td.treePrototypes = protos.ToArray();
            td.RefreshPrototypes();
            var rnd = new System.Random(meta.name.GetHashCode());
            var trees = new List<TreeInstance>();
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "trees.csv")))
            {
                string[] f = line.Split(',');
                if (f.Length < 3 || !float.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)) continue;
                float tz = float.Parse(f[1], CultureInfo.InvariantCulture);
                int pi = int.Parse(f[2], CultureInfo.InvariantCulture) % protos.Count;
                float s = 0.85f + (float)rnd.NextDouble() * 0.3f;
                trees.Add(new TreeInstance
                {
                    position = new Vector3(tx / meta.size, 0, tz / meta.size),
                    widthScale = s, heightScale = s,
                    rotation = (float)(rnd.NextDouble() * Math.PI * 2),
                    color = Color.white, lightmapColor = Color.white, prototypeIndex = pi
                });
            }
            td.SetTreeInstances(trees.ToArray(), true);
        }

        // ---- detail grass: one density PNG per prototype (white = up to 16 per cell, top = north)
        if (meta.details != null && meta.details.Length > 0)
        {
            var dprotos = new List<DetailPrototype>(); var masks = new List<int[,]>();
            int dres = 0;
            foreach (var d in meta.details)
            {
                var mpath = Path.Combine(dir, d.mask);
                if (!File.Exists(mpath)) continue;
                var mt = new Texture2D(2, 2, TextureFormat.R8, false, true); mt.LoadImage(File.ReadAllBytes(mpath));
                dres = mt.width;
                var proto = new DetailPrototype
                {
                    minWidth = d.minW, maxWidth = d.maxW, minHeight = d.minH, maxHeight = d.maxH, noiseSpread = 0.6f,
                    dryColor = ColorUtility.TryParseHtmlString(d.dry, out Color dc) ? dc : new Color(0.62f, 0.55f, 0.32f),
                    healthyColor = ColorUtility.TryParseHtmlString(d.healthy, out Color hc) ? hc : new Color(0.42f, 0.5f, 0.28f),
                };
                if (!string.IsNullOrEmpty(d.prefab))
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(d.prefab);
                    if (pf == null) { Debug.LogWarning($"[{meta.name}] нет префаба травы {d.prefab}"); continue; }
                    proto.prototype = pf; proto.usePrototypeMesh = true; proto.renderMode = DetailRenderMode.VertexLit; proto.useInstancing = true;
                    foreach (var r in pf.GetComponentsInChildren<Renderer>()) foreach (var mm in r.sharedMaterials) if (mm != null && !mm.enableInstancing) { mm.enableInstancing = true; EditorUtility.SetDirty(mm); }
                }
                else
                {
                    var tx = AssetDatabase.LoadAssetAtPath<Texture2D>(d.texture);
                    if (tx == null) { Debug.LogWarning($"[{meta.name}] нет текстуры травы {d.texture}"); continue; }
                    proto.prototypeTexture = tx; proto.renderMode = DetailRenderMode.GrassBillboard; proto.usePrototypeMesh = false;
                }
                var dens = new int[dres, dres];
                for (int y = 0; y < dres; y++) for (int x = 0; x < dres; x++) dens[y, x] = Mathf.RoundToInt(mt.GetPixel(x, y).r * 16f);
                UnityEngine.Object.DestroyImmediate(mt);
                dprotos.Add(proto); masks.Add(dens);
            }
            if (dprotos.Count > 0)
            {
                td.SetDetailResolution(dres, 32);
                td.detailPrototypes = dprotos.ToArray();
                for (int i = 0; i < masks.Count; i++) td.SetDetailLayer(0, 0, i, masks[i]);
                td.wavingGrassStrength = 0.25f; td.wavingGrassAmount = 0.3f; td.wavingGrassSpeed = 0.4f;
                td.wavingGrassTint = new Color(0.55f, 0.6f, 0.45f);
            }
        }

        EditorUtility.SetDirty(td);
        AssetDatabase.SaveAssets();

        var root = new GameObject($"Variant_{meta.name}");
        root.transform.position = origin;
        var terrainGo = Terrain.CreateTerrainGameObject(td);
        terrainGo.name = $"Terrain_{meta.name}";
        terrainGo.transform.SetParent(root.transform, false);
        var terrain = terrainGo.GetComponent<Terrain>();
        terrain.detailObjectDistance = 90f; terrain.detailObjectDensity = 1f; terrain.treeBillboardDistance = 220f;

        // ---- water
        if (meta.waterLevel > 0)
        {
            var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "Water";
            UnityEngine.Object.DestroyImmediate(water.GetComponent<Collider>());
            water.transform.SetParent(root.transform, false);
            water.transform.localPosition = new Vector3(meta.size / 2, meta.waterLevel, meta.size / 2);
            water.transform.localScale = new Vector3(meta.size / 10f, 1, meta.size / 10f);
            water.GetComponent<Renderer>().sharedMaterial = WaterMaterial();
        }

        // ---- markers
        string objPath = Path.Combine(dir, "objects.json");
        if (File.Exists(objPath))
        {
            var list = JsonUtility.FromJson<MarkerList>(File.ReadAllText(objPath));
            var groups = new Dictionary<string, Transform>();
            Type startPos = Type.GetType("Mirror.NetworkStartPosition, Mirror");
            foreach (var m in list.markers)
            {
                string gkey = m.tier > 0 ? m.cat + m.tier : m.cat;
                if (!groups.TryGetValue(gkey, out Transform g))
                {
                    string gname = GroupName(m.cat);
                    if (m.tier > 0) gname += m.cat == "loot" ? $" — ярус {m.tier}" : m.cat == "zombie" ? $" — {(m.tier == 1 ? "день" : m.tier == 2 ? "вечер" : "ночь")}" : $" {m.tier}";
                    g = new GameObject(gname).transform;
                    g.SetParent(root.transform, false);
                    groups[gkey] = g;
                }
                Vector3 local = new Vector3(m.x, 0, m.z);
                local.y = m.absY > 0 ? m.absY : terrain.SampleHeight(root.transform.TransformPoint(local)) - root.transform.position.y;
                GameObject go;
                if (!string.IsNullOrEmpty(m.prefab))
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(m.prefab);
                    if (pf != null)
                    {
                        if (m.tile == 1)
                        {
                            // repeat the prefab along the marker's length (fences, walls)
                            var probe = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                            Bounds pb = MeshBounds(probe);
                            bool alongZ = pb.size.z > pb.size.x;
                            float seg = Mathf.Max(0.5f, alongZ ? pb.size.z : pb.size.x);
                            UnityEngine.Object.DestroyImmediate(probe);
                            int n = Mathf.Max(1, Mathf.RoundToInt(m.w / seg));
                            float sx = m.w / (n * seg);
                            var holder = new GameObject(m.label).transform; holder.SetParent(g, false);
                            holder.localPosition = new Vector3(m.x, 0, m.z); holder.localRotation = Quaternion.Euler(0, -m.yaw, 0);
                            for (int ti = 0; ti < n; ti++)
                            {
                                var piece = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                                piece.transform.SetParent(holder, false);
                                piece.transform.localRotation = alongZ ? Quaternion.Euler(0, 90, 0) : Quaternion.identity;
                                piece.transform.localScale = Vector3.Scale(piece.transform.localScale, alongZ ? new Vector3(1, 1, sx) : new Vector3(sx, 1, 1));
                                float off = (ti + 0.5f) * seg * sx - m.w / 2;
                                piece.transform.localPosition = new Vector3(off, 0, 0);
                                GroundToTerrain(piece, terrain, -m.sink);
                            }
                            continue;
                        }
                        go = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                        go.name = m.label;
                        float s = m.scale > 0 ? m.scale : 1f;
                        float extraYaw = 0;
                        if (m.fit == 1 && Mathf.Max(m.w, m.h) > 0.1f)
                        {
                            Bounds rb = RendererBounds(go);
                            float cur = Mathf.Max(rb.size.x, rb.size.z);
                            if (cur > 0.05f) s *= Mathf.Max(m.w, m.h) / cur;
                        }
                        else if (m.fit == 2 && Mathf.Max(m.w, m.h) > 0.1f)
                        {
                            // keep proportions: align the prefab's long side with the footprint's long side, scale only a little
                            Bounds rb = MeshBounds(go);
                            bool prefabLongZ = rb.size.z > rb.size.x, markerLongZ = m.h > m.w;
                            if (prefabLongZ != markerLongZ) extraYaw = 90;
                            float cur = Mathf.Max(rb.size.x, rb.size.z);
                            if (cur > 0.05f) s *= Mathf.Clamp(Mathf.Max(m.w, m.h) / cur, 0.7f, 1.35f);
                        }
                        go.transform.SetParent(g, false);
                        go.transform.localScale = go.transform.localScale * s;
                        go.transform.localRotation = Quaternion.Euler(0, -m.yaw + extraYaw, 0) * go.transform.localRotation;
                        // centre the mesh footprint on the marker (pivots of bought assets are often in a corner)
                        go.transform.localPosition = local;
                        if (m.fit == 2)
                        {
                            Bounds wb = MeshBounds(go);
                            Vector3 want = g.TransformPoint(local);
                            go.transform.position += new Vector3(want.x - wb.center.x, 0, want.z - wb.center.z);
                            local = go.transform.localPosition;
                        }
                        if (m.light > 0) SetupLamp(go, m);
                        else if (m.light < 0) foreach (var dl in go.GetComponentsInChildren<Light>(true)) dl.enabled = false;   // dead lamp
                        go.transform.localPosition = local;
                        if (m.align == 1 && m.absY <= 0) AlignToTerrain(go.transform, terrain);
                        if (m.absY <= 0) GroundToTerrain(go, terrain, m.elev - m.sink);
                        else go.transform.localPosition += Vector3.up * (m.elev - m.sink);
                        Record(m.cat, m.tier, go.transform);
                        continue;
                    }
                    Debug.LogWarning($"[LethalSemei] нет префаба {m.prefab}, ставлю заглушку");
                }
                if (interiors && m.cat == "struct" && (m.kind == "panel" || m.kind == "tower" || m.kind == "brick") && m.floors > 0)
                {
                    int sections = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(m.w, m.h) / PanelBuildingGenerator.SectionWidth));
                    bool alongZ = m.h > m.w;
                    go = PanelBuildingGenerator.Build(m.label, sections, m.floors, Mathf.Min(m.w, m.h), PanelBuildingGenerator.ConcreteMaterial());
                    go.transform.SetParent(g, false);
                    go.transform.localPosition = local;
                    go.transform.localRotation = Quaternion.Euler(0, -m.yaw + (alongZ ? 90f : 0f), 0);
                    var lps = go.transform.Find("LootPoints");
                    if (lps != null) foreach (Transform lp in lps) Record("lootpoint", 0, lp);
                    continue;
                }
                if (m.cat == "struct" || m.cat == "fence" || m.cat == "rail")
                {
                    float hgt = m.hgt > 0 ? m.hgt : m.floors > 0 ? m.floors * 3f : m.cat == "fence" ? 1.8f : m.cat == "rail" ? 0.15f : 3.5f;
                    Vector3 size = new Vector3(Mathf.Max(m.w, .15f), hgt, Mathf.Max(m.h, .15f));
                    if (m.shape == "sphere") go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    else if (m.shape == "cylinder") { go = GameObject.CreatePrimitive(PrimitiveType.Cylinder); size.y = hgt / 2f; }
                    else go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.transform.localScale = size;
                    if (m.cat == "struct") go.GetComponent<Renderer>().sharedMaterial = PanelBuildingGenerator.ConcreteMaterial();
                    else if (m.cat == "rail") go.GetComponent<Renderer>().sharedMaterial = m.label.Contains("Шпала") ? SimpleMaterial("Rail_Sleeper", new Color(0.28f, 0.2f, 0.13f), 0f, 0.15f) : SimpleMaterial("Rail_Steel", new Color(0.32f, 0.25f, 0.2f), 0.75f, 0.35f);
                    local.y += m.elev + hgt / 2;
                    if (m.cat == "struct" && m.floors > 0) go.isStatic = true;
                }
                else go = new GameObject();
                go.name = m.label;
                go.transform.SetParent(g, false);
                go.transform.localPosition = local;
                go.transform.localRotation = Quaternion.Euler(0, -m.yaw, 0);   // yaw on the map is counter-clockwise
                if ((m.align == 1 || m.cat == "rail") && m.absY <= 0) AlignToTerrain(go.transform, terrain);
                if (m.cat == "patrol") go.tag = "PatrolPoint";
                Record(m.cat, m.tier, go.transform);
                if (m.cat == "start" && startPos != null)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        var sp = new GameObject($"spawn point {k + 1}");
                        sp.transform.SetParent(go.transform, false);
                        sp.transform.localPosition = new Vector3((k % 2) * 2.5f - 1.25f, 0.2f, (k / 2) * 2.5f - 1.25f);
                        sp.AddComponent(startPos);
                    }
                }
                if (go.GetComponent<Renderer>() == null) SetIcon(go, m.cat);
            }
        }

        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Debug.Log($"[LethalSemei] Вариант {meta.name} собран: {tdPath}");
        return root;
    }

    // tilt an object so its up axis follows the terrain normal under it, keeping its heading
    static void AlignToTerrain(Transform t, Terrain terrain)
    {
        var td = terrain.terrainData; Vector3 tp = terrain.transform.position;
        Vector3 p = t.position;
        Vector3 n = td.GetInterpolatedNormal((p.x - tp.x) / td.size.x, (p.z - tp.z) / td.size.z);
        if (Vector3.Angle(n, Vector3.up) > 40f) n = Vector3.Slerp(Vector3.up, n, 40f / Vector3.Angle(n, Vector3.up));
        t.rotation = Quaternion.FromToRotation(Vector3.up, n) * t.rotation;
    }

    static readonly Dictionary<string, Material> simpleMats = new Dictionary<string, Material>();
    static Material SimpleMaterial(string name, Color c, float metallic, float smooth)
    {
        if (simpleMats.TryGetValue(name, out var m) && m != null) return m;
        string path = $"{OutFolder}/{name}.mat";
        m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metallic); m.SetFloat("_Smoothness", smooth);
            AssetDatabase.CreateAsset(m, path);
        }
        simpleMats[name] = m; return m;
    }

    static void SetupLamp(GameObject go, Marker m)
    {
        Color col = new Color(1f, 0.78f, 0.5f);
        if (!string.IsNullOrEmpty(m.lightColor)) ColorUtility.TryParseHtmlString(m.lightColor, out col);
        float range = m.lightRange > 0 ? m.lightRange : 16f;
        var lights = go.GetComponentsInChildren<Light>(true);
        if (lights.Length == 0)
        {
            Bounds b = MeshBounds(go);
            var lg = new GameObject("Lamp Light"); lg.transform.SetParent(go.transform, false);
            lg.transform.position = new Vector3(b.center.x, b.max.y - 0.4f, b.center.z);
            lights = new[] { lg.AddComponent<Light>() };
        }
        for (int li = 1; li < lights.Length; li++) lights[li].enabled = false;   // one light per lamp keeps us under URP's 256 visible lights
        lights = new[] { lights[0] };
        foreach (var l in lights)
        {
            l.enabled = true; l.gameObject.SetActive(true);
            if (l.type == LightType.Directional) l.type = LightType.Point;
            l.lightmapBakeType = LightmapBakeType.Realtime;
            l.color = col; l.intensity = m.light; l.range = range;
            l.shadows = LightShadows.None;
        }
    }

    // drop the object so the lowest point of its mesh sits on the lowest terrain point under its footprint
    static void GroundToTerrain(GameObject go, Terrain terrain, float offset)
    {
        Bounds b = MeshBounds(go);
        float ground = float.MaxValue;
        float ty = terrain.transform.position.y;
        for (int ix = -1; ix <= 1; ix++)
            for (int iz = -1; iz <= 1; iz++)
            {
                var p = new Vector3(b.center.x + ix * b.extents.x * 0.9f, 0, b.center.z + iz * b.extents.z * 0.9f);
                ground = Mathf.Min(ground, terrain.SampleHeight(p) + ty);
            }
        go.transform.position += Vector3.up * (ground - b.min.y + offset);
    }

    // world bounds from mesh vertices' local bounds (renderer bounds can be stale right after a move)
    static Bounds MeshBounds(GameObject go)
    {
        bool any = false; Bounds res = new Bounds(go.transform.position, Vector3.zero);
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var lb = mf.sharedMesh.bounds; var m = mf.transform.localToWorldMatrix;
            for (int k = 0; k < 8; k++)
            {
                var c = lb.center + Vector3.Scale(lb.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                var w = m.MultiplyPoint3x4(c);
                if (!any) { res = new Bounds(w, Vector3.zero); any = true; } else res.Encapsulate(w);
            }
        }
        return any ? res : RendererBounds(go);
    }

    static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static string GroupName(string cat)
    {
        switch (cat)
        {
            case "struct": return "Постройки (заглушки)";
            case "fence": return "Заборы (заглушки)";
            case "start": return "Старт и сдача лута";
            case "lair": return "Логово";
            case "capture": return "Точка поимки";
            case "bait": return "Приманки";
            case "vantage": return "Вышки и укрытия";
            case "task": return "Задания";
            case "loot": return "Лут";
            case "enemy": return "Другие угрозы";
            case "note": return "Записки";
            case "patrol": return "Патруль (PatrolPoint)";
            case "zombie": return "Зомби: точки спавна (перетащить в NPCSpawner.spawnPoints)";
            case "bunker": return "Входы в бункер";
            case "extract": return "Эвакуация №2";
            case "rail": return "Рельсы";
            case "decor": return "Декор (камни, ящики, бочки)";
            default: return cat;
        }
    }

    static void SetIcon(GameObject go, string cat)
    {
        int color = cat == "lair" || cat == "enemy" || cat == "zombie" ? 6 : cat == "bunker" ? 3 : cat == "loot" ? 4 : cat == "note" ? 0 : cat == "patrol" ? 7 : cat == "start" || cat == "extract" ? 1 : 5;
        var icon = EditorGUIUtility.IconContent($"sv_label_{color}").image as Texture2D;
        if (icon != null) EditorGUIUtility.SetIconForObject(go, icon);
    }

    static Material WaterMaterial()
    {
        var fg = AssetDatabase.LoadAssetAtPath<Material>("Assets/Flooded_Grounds/Content/Materials/BGR_Water.mat");
        if (fg != null) return fg;
        string path = $"{OutFolder}/Water_Placeholder.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        mat = new Material(shader) { color = new Color(0.16f, 0.28f, 0.34f, 1f) };
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.95f);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static void EnsureFolder(string path)
    {
        string[] parts = path.Split('/');
        string cur = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = cur + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
            cur = next;
        }
    }
}
