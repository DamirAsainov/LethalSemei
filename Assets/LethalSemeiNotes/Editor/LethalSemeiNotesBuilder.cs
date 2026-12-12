// LethalSemei: editor side of the notes system.
//  • LethalSemei/Записки/Создать префаб записки      → Assets/LethalSemeiNotes/Prefabs/Note.prefab (+ paper texture & material)
//  • LethalSemei/Записки/Собрать базу записок…        → NoteData assets + NoteDatabase from <map>/notes.json
//  • LethalSemei/Записки/Расставить записки в сцене… → replaces the map's note markers in the open scene with Note prefabs
// The map scene builder calls Populate() automatically when <map>/notes.json exists.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LethalSemei.Notes;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class LethalSemeiNotesBuilder
{
    const string Root = "Assets/LethalSemeiNotes";
    const string PrefabPath = Root + "/Prefabs/Note.prefab";
    const string MarkerGroup = "Записки";

    [Serializable] class NoteJson { public string id; public int order; public string title; public string heading; public string body; public string signature; public string hint; public string kind; public string marker; }
    [Serializable] class NotesFile { public string mapTitle; public int required; public string revealTitle; public string revealBody; public NoteJson[] notes; }

    // ------------------------------------------------------------------ menus
    [MenuItem("LethalSemei/Записки/Создать префаб записки")]
    public static GameObject CreatePrefab()
    {
        Folder(Root + "/Prefabs"); Folder(Root + "/Art");
        var mat = PaperMaterial();
        var go = new GameObject("Note");
        int items = LayerMask.NameToLayer("Items"); if (items >= 0) go.layer = items;
        var col = go.AddComponent<BoxCollider>(); col.size = new Vector3(0.42f, 0.12f, 0.5f); col.center = new Vector3(0, 0.05f, 0);
        // A4 sheet, slightly crumpled: two quads at a small angle
        for (int i = 0; i < 2; i++)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
            q.name = i == 0 ? "Paper_Top" : "Paper_Bottom";
            q.transform.SetParent(go.transform, false);
            q.transform.localScale = new Vector3(0.21f, 0.1485f, 1);
            q.transform.localPosition = new Vector3(0, 0.004f + i * 0.002f, i == 0 ? 0.0735f : -0.0735f);
            q.transform.localRotation = Quaternion.Euler(90 + (i == 0 ? -4 : 3), 0, 0);
            var r = q.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (items >= 0) q.layer = items;
            // second half shows the lower part of the texture
            var mf = q.GetComponent<MeshFilter>(); var m = UnityEngine.Object.Instantiate(mf.sharedMesh); m.name = "PaperHalf" + i;
            var uv = m.uv; for (int k = 0; k < uv.Length; k++) uv[k] = new Vector2(uv[k].x, (i == 0 ? 0.5f : 0f) + uv[k].y * 0.5f);
            m.uv = uv; string mp = $"{Root}/Art/{m.name}.asset"; AssetDatabase.DeleteAsset(mp); AssetDatabase.CreateAsset(m, mp); mf.sharedMesh = m;
        }
        var lg = new GameObject("Glow"); lg.transform.SetParent(go.transform, false); lg.transform.localPosition = new Vector3(0, 0.35f, 0);
        var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.range = 2.4f; l.intensity = 0.6f; l.color = new Color(1f, 0.86f, 0.6f); l.shadows = LightShadows.None;
        var pick = go.AddComponent<NotePickup>(); pick.glow = l; pick.paperRenderer = go.GetComponentInChildren<Renderer>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        UnityEngine.Object.DestroyImmediate(go);
        Debug.Log($"[LethalSemei] префаб записки: {PrefabPath}");
        return prefab;
    }

    [MenuItem("LethalSemei/Записки/Собрать базу записок для карты…")]
    static void MenuDatabase()
    {
        string dir = PickMapFolder(); if (dir == null) return;
        var db = BuildDatabase(dir);
        if (db != null) { Selection.activeObject = db; EditorGUIUtility.PingObject(db); }
    }

    [MenuItem("LethalSemei/Записки/Расставить записки в открытой сцене…")]
    static void MenuPopulate()
    {
        string dir = PickMapFolder(); if (dir == null) return;
        var groups = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(t => t.name == MarkerGroup).ToList();
        if (groups.Count == 0) { EditorUtility.DisplayDialog("LethalSemei", "В сцене нет группы «Записки» с маркерами. Соберите карту через LethalSemei → Сцены.", "OK"); return; }
        var markers = new List<Transform>();
        foreach (var g in groups) foreach (Transform c in g) if (c.GetComponent<NotePickup>() == null) markers.Add(c);
        Populate(groups[0].root.gameObject, dir, markers);
        EditorSceneManager.MarkSceneDirty(groups[0].gameObject.scene);
    }

    [MenuItem("LethalSemei/Записки/Починить систему записок в открытой сцене")]
    static void MenuRepair()
    {
        int fixedN = 0;
        foreach (var ns in UnityEngine.Object.FindObjectsByType<NoteSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var id = ns.GetComponent<NetworkIdentity>();
            if (id == null) continue;
            var relay = ns.GetComponent<NoteNetworkRelay>();
            var net = new GameObject("Notes Network (синхронизация)"); net.transform.SetParent(ns.transform, false);
            net.AddComponent<NetworkIdentity>(); net.AddComponent<NoteNetworkRelay>();
            if (relay != null) UnityEngine.Object.DestroyImmediate(relay);
            UnityEngine.Object.DestroyImmediate(id);
            EditorSceneManager.MarkSceneDirty(ns.gameObject.scene); fixedN++;
        }
        EditorUtility.DisplayDialog("LethalSemei", fixedN > 0 ? $"Исправлено систем записок: {fixedN}. Сохраните сцену." : "Чинить нечего.", "OK");
    }

    // ------------------------------------------------------------------ database
    public static NoteDatabase BuildDatabase(string mapDir)
    {
        string json = Path.Combine(mapDir, "notes.json");
        if (!File.Exists(json)) { Debug.LogWarning($"[LethalSemei] нет {json}"); return null; }
        var file = JsonUtility.FromJson<NotesFile>(File.ReadAllText(json));
        string map = Path.GetFileName(mapDir.TrimEnd('/', '\\'));
        string folder = $"{Root}/Data/{map}"; Folder(folder);
        string dbPath = $"{folder}/{map}_Notes.asset";
        var db = AssetDatabase.LoadAssetAtPath<NoteDatabase>(dbPath);
        if (db == null) { db = ScriptableObject.CreateInstance<NoteDatabase>(); AssetDatabase.CreateAsset(db, dbPath); }
        db.mapId = map; db.mapTitle = file.mapTitle; db.requiredForReveal = file.required; db.revealTitle = file.revealTitle; db.revealBody = file.revealBody;
        db.notes.Clear();
        foreach (var n in file.notes)
        {
            string p = $"{folder}/{n.order:00}_{Safe(n.title)}.asset";
            var d = AssetDatabase.LoadAssetAtPath<NoteData>(p);
            if (d == null) { d = ScriptableObject.CreateInstance<NoteData>(); AssetDatabase.CreateAsset(d, p); }
            d.id = string.IsNullOrEmpty(n.id) ? $"{map}_{n.order:00}" : n.id; d.order = n.order; d.title = n.title; d.heading = n.heading;
            d.body = n.body; d.signature = n.signature; d.hint = n.hint;
            d.kind = n.kind == "hint" ? NoteKind.Hint : n.kind == "clue" ? NoteKind.Clue : NoteKind.Lore;
            EditorUtility.SetDirty(d); db.notes.Add(d);
        }
        EditorUtility.SetDirty(db); AssetDatabase.SaveAssets();
        Debug.Log($"[LethalSemei] база записок {map}: {db.notes.Count} шт., финал после {db.Required}");
        return db;
    }

    // ------------------------------------------------------------------ placement
    /// Replaces note markers with Note prefabs, wires NoteSystem (+ network relay). Returns how many were placed.
    public static int Populate(GameObject mapRoot, string mapDir, List<Transform> markers)
    {
        if (!File.Exists(Path.Combine(mapDir, "notes.json"))) return 0;
        var db = BuildDatabase(mapDir); if (db == null) return 0;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) prefab = CreatePrefab();
        var file = JsonUtility.FromJson<NotesFile>(File.ReadAllText(Path.Combine(mapDir, "notes.json")));
        Physics.SyncTransforms();
        var used = new HashSet<NoteData>(); int placed = 0;
        var ordered = (markers ?? new List<Transform>()).Where(m => m != null).ToList();
        foreach (var mk in ordered)
        {
            NoteData note = null;
            // 1) explicit "marker" substring in notes.json, 2) "Записка N", 3) title in label, 4) next unused
            foreach (var nj in file.notes)
            {
                var d = db.notes.FirstOrDefault(x => x.order == nj.order);
                if (d != null && !used.Contains(d) && !string.IsNullOrEmpty(nj.marker) && mk.name.Contains(nj.marker)) { note = d; break; }
            }
            if (note == null)
            {
                var m = Regex.Match(mk.name, @"Записка\s+(\d+)");
                if (m.Success) note = db.notes.FirstOrDefault(x => x.order == int.Parse(m.Groups[1].Value) && !used.Contains(x));
            }
            if (note == null) note = db.notes.FirstOrDefault(x => !used.Contains(x) && !string.IsNullOrEmpty(x.title) && mk.name.Contains(x.title));
            if (note == null) note = db.notes.OrderBy(x => x.order).FirstOrDefault(x => !used.Contains(x));
            if (note == null) break;
            used.Add(note);

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            go.name = $"Записка {note.order}: {note.title}";
            go.transform.SetParent(mk.parent, false);
            Vector3 p = mk.position;
            // lay it on whatever is below (terrain, bridge deck, floor)
            var hits = Physics.RaycastAll(p + Vector3.up * 3f, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore)
                              .Where(h => h.point.y <= p.y + 1.5f && !h.transform.IsChildOf(go.transform)).OrderBy(h => h.distance).ToArray();
            if (hits.Length > 0)
            { var hit = hits[0]; go.transform.position = hit.point + hit.normal * 0.01f; go.transform.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0); }
            else { go.transform.position = p; go.transform.rotation = Quaternion.Euler(0, UnityEngine.Random.Range(0f, 360f), 0); }
            go.GetComponent<NotePickup>().note = note;
            UnityEngine.Object.DestroyImmediate(mk.gameObject);
            placed++;
        }
        // scene controller
        var old = UnityEngine.Object.FindObjectsByType<NoteSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var o in old) if (o.gameObject.scene == mapRoot.scene) UnityEngine.Object.DestroyImmediate(o.gameObject);
        // NoteSystem must stay on a plain object: Mirror disables scene objects with a NetworkIdentity until they are spawned
        var sys = new GameObject("Notes (система записок)");
        sys.transform.SetParent(mapRoot.transform, false);
        var ns = sys.AddComponent<NoteSystem>(); ns.database = db;
        var net = new GameObject("Notes Network (синхронизация)");
        net.transform.SetParent(sys.transform, false);
        net.AddComponent<NetworkIdentity>();
        net.AddComponent<NoteNetworkRelay>();
        Debug.Log($"[LethalSemei] записки расставлены: {placed} из {db.notes.Count} (маркеров было {ordered.Count})");
        if (placed < db.notes.Count) Debug.LogWarning($"[LethalSemei] на карте меньше маркеров записок, чем записок в notes.json: {placed} < {db.notes.Count}");
        return placed;
    }

    // ------------------------------------------------------------------ art
    static Material PaperMaterial()
    {
        string mp = Root + "/Art/NotePaper.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(mp);
        if (mat != null) return mat;
        var tex = PaperTexture();
        var sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        mat = new Material(sh) { name = "NotePaper" };
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        mat.mainTexture = tex;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.15f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);          // double sided
        mat.EnableKeyword("_EMISSION");
        if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(0.25f, 0.22f, 0.15f));
        if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", tex);
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        AssetDatabase.CreateAsset(mat, mp);
        return mat;
    }

    static Texture2D PaperTexture()
    {
        const int W = 512, H = 724;
        var t = new Texture2D(W, H, TextureFormat.RGB24, true);
        var rnd = new System.Random(7);
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float n = Mathf.PerlinNoise(x * 0.02f, y * 0.02f) * 0.08f + Mathf.PerlinNoise(x * 0.15f, y * 0.15f) * 0.03f;
                float edge = Mathf.Min(Mathf.Min(x, W - x), Mathf.Min(y, H - y)) / 60f;
                float stain = Mathf.Clamp01(1 - Vector2.Distance(new Vector2(x, y), new Vector2(W * 0.7f, H * 0.25f)) / 120f) * 0.15f;
                var c = new Color(0.88f, 0.83f, 0.68f) * (1 - n) - new Color(0.12f, 0.1f, 0.05f) * (1 - Mathf.Clamp01(edge)) - new Color(0.1f, 0.08f, 0.02f) * stain;
                px[y * W + x] = c;
            }
        // ruled lines + handwriting scribbles
        for (int line = 0; line < 26; line++)
        {
            int y = H - 90 - line * 24;
            for (int x = 40; x < W - 40; x++) px[y * W + x] = Color.Lerp(px[y * W + x], new Color(0.55f, 0.62f, 0.75f), 0.35f);
            int x0 = 50, x1 = 60 + rnd.Next(200, W - 120);
            float ph = (float)rnd.NextDouble() * 10;
            for (int x = x0; x < x1; x++)
            {
                if (rnd.NextDouble() < 0.07) { x += rnd.Next(4, 10); continue; }   // gaps between words
                int yy = y + 4 + Mathf.RoundToInt(Mathf.Sin(x * 0.55f + ph) * 3 + Mathf.Sin(x * 0.13f) * 2);
                for (int k = 0; k < 2; k++) { int i = (yy + k) * W + x; if (i >= 0 && i < px.Length) px[i] = Color.Lerp(px[i], new Color(0.13f, 0.12f, 0.2f), 0.8f); }
            }
        }
        t.SetPixels(px); t.Apply();
        string path = Root + "/Art/note_paper.png";
        File.WriteAllBytes(path, t.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ------------------------------------------------------------------ util
    static string PickMapFolder()
    {
        string abs = EditorUtility.OpenFolderPanel("Папка карты (с notes.json)", "Assets/LethalSemeiMaps", "");
        if (string.IsNullOrEmpty(abs)) return null;
        string rel = abs.Replace('\\', '/'); int i = rel.IndexOf("/Assets/", StringComparison.Ordinal);
        return i >= 0 ? rel.Substring(i + 1) : rel;
    }

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        Folder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static string Safe(string s) => Regex.Replace(s ?? "note", @"[^\w\- ]", "").Trim();
}
