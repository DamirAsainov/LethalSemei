using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools → LethalSemei → Create AK-47 Prefab.
/// Собирает Assets/Prefabs/Items/AK-47.prefab из модели AK-47.fbx:
/// разворачивает модель стволом в +Z, приводит к реальному размеру (~0.88 м),
/// находит магазин и гильзу, создаёт дуло, вспышку, коллайдер и ItemSO.
/// </summary>
[InitializeOnLoad]
public static class AK47PrefabBuilder
{
    // Одноразовый запрос на сборку из открытого редактора: файл-маркер удаляется после выполнения
    private const string RequestFile = "Temp/AK47_BUILD_REQUEST";

    static AK47PrefabBuilder()
    {
        if (!System.IO.File.Exists(RequestFile)) return;
        EditorApplication.delayCall += () =>
        {
            if (!System.IO.File.Exists(RequestFile)) return;
            bool place = System.IO.File.ReadAllText(RequestFile).Contains("place");
            System.IO.File.Delete(RequestFile);
            if (BuildPrefab() != null && place) PlaceInScene();
        };
    }

    private const string FbxPath = "Assets/DownloadedAssets/Weapons/AK-47/AK-47.fbx";
    private const string PrefabPath = "Assets/Prefabs/Items/AK-47.prefab";
    private const string ItemSOPath = "Assets/Resourses/Items/AK-47.asset";
    private const string BulletHolePath = "Assets/VFX/PistolBulletHole.prefab";
    private const float RealLength = 0.88f;
    private const int ItemsLayer = 3;

    [MenuItem("Tools/LethalSemei/Create AK-47 Prefab")]
    public static void Build() => BuildPrefab();

    [MenuItem("Tools/LethalSemei/Place AK-47 In Scene")]
    public static void PlaceInScene()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) prefab = BuildPrefab();
        if (prefab == null) return;

        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        bool wasDirty = scene.isDirty;

        // Точка: перед игроком, иначе у точки спавна, иначе в центре окна Scene
        Vector3 pos;
        Vector3 fwd = Vector3.forward;
        var fpc = Object.FindAnyObjectByType<FirstPersonController>();
        var spawn = Object.FindAnyObjectByType<Mirror.NetworkStartPosition>();
        if (fpc != null) { fwd = fpc.transform.forward; pos = fpc.transform.position + fwd * 2f; }
        else if (spawn != null) { fwd = spawn.transform.forward; pos = spawn.transform.position + fwd * 2f; }
        else if (SceneView.lastActiveSceneView != null) pos = SceneView.lastActiveSceneView.pivot;
        else pos = Vector3.zero;

        if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out var hit, 50f, ~0, QueryTriggerInteraction.Ignore))
            pos = hit.point + Vector3.up * 0.15f;

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.position = pos;
        go.transform.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, fwd).normalized, Vector3.up);
        Undo.RegisterCreatedObjectUndo(go, "Place AK-47");
        Selection.activeGameObject = go;
        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();

        EditorSceneManager.MarkSceneDirty(scene);
        if (!wasDirty) EditorSceneManager.SaveScene(scene); // чужие несохранённые правки не сохраняем молча
        Debug.Log($"[AK-47] Placed in scene '{scene.path}' at {pos}. Scene saved: {!wasDirty}");
    }

    public static GameObject BuildPrefab()
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (fbx == null)
        {
            Debug.LogError("[AK-47] Не найдена модель: " + FbxPath);
            return null;
        }

        var root = new GameObject("AK-47");
        try
        {
            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);

            var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            model.name = "Model";
            model.transform.SetParent(visual, false);

            Transform body = FindDeep(model.transform, "AK_47");
            Transform mag = FindDeep(model.transform, "AK_47_Magazine");
            Transform shell = FindDeep(model.transform, "Ak_47_Shell");
            if (body == null || body.GetComponent<MeshFilter>() == null)
                body = model.GetComponentsInChildren<MeshFilter>().OrderByDescending(m => m.sharedMesh.vertexCount).First().transform;

            OrientModel(model.transform, body, mag);

            // Центрируем модель по габаритам
            Bounds b = WorldBounds(body);
            model.transform.position -= b.center;
            b = WorldBounds(body);

            // Дуло: самая дальняя по +Z точка ствола
            var tip = Verts(body).Where(v => v.z > b.max.z - 0.02f).ToList();
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(visual, false);
            muzzle.localPosition = new Vector3(tip.Average(v => v.x), tip.Average(v => v.y), b.max.z + 0.01f);

            // Пистолетная рукоять: нижние точки корпуса позади магазина — за неё держит рука
            Vector3 grip = new Vector3(0, b.center.y - 0.05f, b.center.z - 0.15f);
            if (mag != null)
            {
                Bounds mb = WorldBounds(mag);
                var gv = Verts(body).Where(v => v.z < mb.min.z - 0.03f && v.z > mb.min.z - 0.22f && v.y < b.center.y - 0.02f).ToList();
                grip = gv.Count > 0
                    ? new Vector3(gv.Average(v => v.x), gv.Average(v => v.y), gv.Average(v => v.z))
                    : new Vector3(0, mb.center.y, mb.min.z - 0.1f);
            }
            var gripT = new GameObject("Grip").transform;
            gripT.SetParent(visual, false);
            gripT.localPosition = grip;

            // Цевьё для левой руки: низ корпуса впереди магазина
            Vector3 hand2 = new Vector3(0, b.center.y - 0.02f, b.center.z + 0.15f);
            if (mag != null)
            {
                Bounds mb = WorldBounds(mag);
                // Деревянное цевьё начинается сразу перед магазином; дальше — газовая трубка и ствол
                var hv = Verts(body).Where(v => v.z > mb.max.z - 0.03f && v.z < mb.max.z + 0.06f).ToList();
                if (hv.Count > 0) hand2 = new Vector3(hv.Average(v => v.x), hv.Min(v => v.y) + 0.02f, mb.max.z + 0.015f);
            }
            var leftGrip = new GameObject("LeftHandGrip").transform;
            leftGrip.SetParent(visual, false);
            leftGrip.localPosition = hand2;

            var flashGo = new GameObject("MuzzleFlash");
            flashGo.transform.SetParent(muzzle, false);
            var flash = flashGo.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = new Color(1f, 0.72f, 0.35f);
            flash.range = 5f;
            flash.intensity = 3f;
            flash.enabled = false;

            var port = new GameObject("EjectionPort").transform;
            port.SetParent(visual, false);
            port.position = shell != null ? WorldBounds(shell).center : new Vector3(b.max.x, b.center.y + b.extents.y * 0.3f, b.center.z - b.extents.z * 0.2f);

            // Коллайдер для подбора (луч PlayerInventory по слою Items)
            var col = root.AddComponent<BoxCollider>();
            Bounds all = model.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((x, y) => { x.Encapsulate(y); return x; });
            col.center = all.center;
            col.size = all.size;

            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 3.5f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            var audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.maxDistance = 60f;

            var ak = root.AddComponent<AK47Item>();
            ak.rb = rb;
            ak.itemSO = GetOrCreateItemSO();
            ak.visual = visual;
            ak.magazine = mag;
            ak.shellTemplate = shell;
            ak.muzzle = muzzle;
            ak.ejectionPort = port;
            ak.muzzleFlash = flash;
            ak.gripLocal = grip;
            ak.leftHandGrip = leftGrip;
            ak.audioSource = audio;
            ak.bulletHolePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BulletHolePath);
            AudioClip Clip(string n) => AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Sounds/Weapons/AK47/ak47_{n}.wav");
            ak.shotClip = Clip("shot");
            ak.magOutClip = Clip("mag_out");
            ak.magInClip = Clip("mag_in");
            ak.boltClip = Clip("bolt");
            ak.emptyClip = Clip("empty");

            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ItemsLayer;

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefabPath));
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
            if (!ok) throw new System.Exception("SaveAsPrefabAsset failed");

            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            AssetDatabase.SaveAssets();
            Debug.Log($"[AK-47] Prefab created: {PrefabPath}. Длина модели {b.size.z:F2} м, магазин: {(mag != null ? "найден" : "НЕ найден")}, гильза: {(shell != null ? "найдена" : "НЕ найдена")}.");
            return prefab;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// Ствол = самая длинная ось, верх = от магазина к корпусу, дуло = более тонкий конец.
    private static void OrientModel(Transform model, Transform body, Transform mag)
    {
        Bounds b = WorldBounds(body);
        int fwdAxis = MaxAxis(b.size);
        Vector3 fwd = Axis(fwdAxis);

        int upAxis;
        Vector3 up;
        if (mag != null)
        {
            Vector3 d = b.center - WorldBounds(mag).center;
            d[fwdAxis] = 0;
            upAxis = MaxAxis(Abs(d));
            up = Axis(upAxis) * Mathf.Sign(d[upAxis]);
        }
        else
        {
            Vector3 s = b.size; s[fwdAxis] = 0;
            upAxis = MaxAxis(s);
            up = Axis(upAxis);
        }

        // Дуло — конец, где модель тоньше по вертикали (на другом конце приклад)
        var verts = Verts(body);
        float len = b.size[fwdAxis];
        float Height(IEnumerable<Vector3> vs) { var l = vs.ToList(); return l.Count == 0 ? 0 : l.Max(v => v[upAxis]) - l.Min(v => v[upAxis]); }
        float hiEnd = Height(verts.Where(v => v[fwdAxis] > b.max[fwdAxis] - len * 0.12f));
        float loEnd = Height(verts.Where(v => v[fwdAxis] < b.min[fwdAxis] + len * 0.12f));
        if (loEnd < hiEnd) fwd = -fwd;

        model.rotation = Quaternion.Inverse(Quaternion.LookRotation(fwd, up)) * model.rotation;

        float scale = RealLength / Mathf.Max(len, 1e-4f);
        if (scale < 0.5f || scale > 2f) model.localScale *= scale; // единицы модели не метры
    }

    private static ItemSO GetOrCreateItemSO()
    {
        var so = AssetDatabase.LoadAssetAtPath<ItemSO>(ItemSOPath);
        if (so != null) return so;
        so = ScriptableObject.CreateInstance<ItemSO>();
        so.itemName = "AK-47";
        so.type = ItemType.Gun;
        so.itemPositionOffset = Vector3.zero;
        so.itemRotationOffset = Quaternion.identity;
        so.minPrice = 3000;
        so.maxPrice = 6000;
        so.minRadiation = 0;
        so.maxRadiation = 10;
        so.rightHandRotation = Quaternion.identity;
        AssetDatabase.CreateAsset(so, ItemSOPath);
        AssetDatabase.SaveAssets();
        return so;
    }

    private static Transform FindDeep(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true))
            if (string.Equals(c.name, name, System.StringComparison.OrdinalIgnoreCase)) return c;
        return null;
    }

    private static List<Vector3> Verts(Transform t)
    {
        var mf = t.GetComponent<MeshFilter>();
        if (mf == null) mf = t.GetComponentInChildren<MeshFilter>();
        var m = mf.transform.localToWorldMatrix;
        return mf.sharedMesh.vertices.Select(v => m.MultiplyPoint3x4(v)).ToList();
    }

    private static Bounds WorldBounds(Transform t)
    {
        var v = Verts(t);
        var b = new Bounds(v[0], Vector3.zero);
        foreach (var p in v) b.Encapsulate(p);
        return b;
    }

    private static int MaxAxis(Vector3 v) => v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;
    private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
    private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
}
