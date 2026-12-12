using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Настраивает скачанные модели из Assets/DownloadedAssets/Props по списку props.json:
/// импорт текстур, материалы URP, масштаб, коллайдеры и префабы в Assets/Prefabs/Props.
/// Запускается сам после компиляции, если какого-то префаба не хватает, повторно — из меню.
/// </summary>
public static class PropsSetup
{
    private const string Manifest = "Assets/DownloadedAssets/Props/props.json";
    private const string PrefabFolder = "Assets/Prefabs/Props";
    private const string Report = "Logs/props_report.txt";
    private const string Preview = "Logs/props_preview.png";

    [Serializable] private class Mat
    {
        public string name, @base, normal, ms, ao;
        public float metallic, smoothness, alpha;
        public bool clip, transparent, doubleSided;
    }

    [Serializable] private class Item
    {
        public string name, model;
        public float size; // ожидаемый наибольший размер в метрах
        public bool meshCollider;
        public bool exact; // подогнать наибольший размер ровно под size
        public Mat[] materials;
    }

    [Serializable] private class List { public Item[] items; }

    [InitializeOnLoadMethod]
    private static void RunOnce()
    {
        EditorApplication.delayCall += () =>
        {
            if (File.Exists(Manifest) && !EditorApplication.isPlayingOrWillChangePlaymode &&
                JsonUtility.FromJson<List>(File.ReadAllText(Manifest)).items
                    .Any(i => !File.Exists($"{PrefabFolder}/{i.name}.prefab")))
                Run();
        };
    }

    [MenuItem("Mangilik/Setup Downloaded Props")]
    public static void Run()
    {
        AssetDatabase.Refresh();
        var list = JsonUtility.FromJson<List>(File.ReadAllText(Manifest));
        EnsureFolder(PrefabFolder);

        var report = new StringBuilder();
        var prefabs = new System.Collections.Generic.List<GameObject>();
        foreach (Item item in list.items)
        {
            try { prefabs.Add(Setup(item, report)); }
            catch (Exception e) { report.AppendLine($"{item.name}: ОШИБКА {e}"); Debug.LogException(e); }
        }

        AssetDatabase.SaveAssets();
        try { RenderPreview(prefabs); }
        catch (Exception e) { report.AppendLine($"preview: {e.Message}"); }

        Directory.CreateDirectory("Logs");
        File.WriteAllText(Report, report.ToString());
        Debug.Log($"Props: готово {prefabs.Count} из {list.items.Length}. Отчёт: {Report}");
    }

    private static GameObject Setup(Item item, StringBuilder report)
    {
        string folder = Path.GetDirectoryName(item.model).Replace('\\', '/');
        EnsureFolder(folder + "/Materials");

        var materials = new Dictionary<string, Material>();
        foreach (Mat m in item.materials ?? new Mat[0])
            materials[m.name] = Build(folder, m);

        var importer = (ModelImporter)AssetImporter.GetAtPath(item.model);
        importer.importCameras = false;
        importer.importLights = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.SaveAndReimport();

        // Материалы, для которых в списке ничего нет, берём из самой модели и переводим на URP Lit
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(item.model);
        foreach (Material source in model.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials))
        {
            if (source == null || materials.ContainsKey(source.name)) continue;
            materials[source.name] = Copy(folder, source);
        }

        foreach (var pair in materials)
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
        importer.SaveAndReimport();

        // Чиним масштаб только если он явно неправдоподобный (сантиметры, дюймы и т.п.)
        Bounds bounds = Measure(item.model);
        float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (largest > 0f && (largest > item.size * 2.5f || largest < item.size / 2.5f ||
                             item.exact && Mathf.Abs(largest / item.size - 1f) > 0.02f))
        {
            importer.globalScale *= item.size / largest;
            importer.SaveAndReimport();
        }

        var root = new GameObject(item.name);
        var child = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(item.model));
        child.transform.SetParent(root.transform, false);

        var renderers = child.GetComponentsInChildren<Renderer>();
        var unresolved = new HashSet<string>();
        foreach (Renderer r in renderers)
        {
            // Если переназначение не сработало по имени, назначаем прямо на объект
            r.sharedMaterials = r.sharedMaterials.Select(m =>
            {
                if (m != null && materials.ContainsValue(m)) return m;
                if (m != null && materials.TryGetValue(m.name, out Material ours)) return ours;
                unresolved.Add(m != null ? m.name : "(пусто)");
                return m;
            }).ToArray();
        }

        // Низ модели на y = 0, центр по горизонтали в начале координат
        bounds = Encapsulate(renderers);
        child.transform.position -= new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        bounds = Encapsulate(renderers);

        if (item.meshCollider)
        {
            foreach (MeshFilter filter in child.GetComponentsInChildren<MeshFilter>())
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
        }
        else
        {
            var box = root.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;
        }

        int triangles = child.GetComponentsInChildren<MeshFilter>().Sum(f => f.sharedMesh.triangles.Length / 3)
                        + child.GetComponentsInChildren<SkinnedMeshRenderer>().Sum(s => s.sharedMesh.triangles.Length / 3);

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/{item.name}.prefab");
        UnityEngine.Object.DestroyImmediate(root);

        report.AppendLine($"{item.name}: size={bounds.size} tris={triangles} scale={importer.globalScale} " +
                          $"materials=[{string.Join(", ", materials.Keys)}] unresolved=[{string.Join(", ", unresolved)}] " +
                          $"noTexture=[{string.Join(", ", materials.Where(p => p.Value.mainTexture == null).Select(p => p.Key))}]");
        return prefab;
    }

    private static Bounds Measure(string path)
    {
        var instance = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
        Bounds bounds = Encapsulate(instance.GetComponentsInChildren<Renderer>());
        UnityEngine.Object.DestroyImmediate(instance);
        return bounds;
    }

    private static Bounds Encapsulate(Renderer[] renderers)
    {
        if (renderers.Length == 0) throw new InvalidOperationException("в модели нет мешей");
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
        return bounds;
    }

    private static Material Build(string folder, Mat m)
    {
        Material mat = Asset($"{folder}/Materials/{Safe(m.name)}.mat");
        mat.SetTexture("_BaseMap", Texture(m.@base, TextureImporterType.Default, true));
        mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, m.alpha));
        mat.SetFloat("_Metallic", m.metallic);
        mat.SetFloat("_Smoothness", m.smoothness);

        Set(mat, "_BumpMap", "_NORMALMAP", Texture(m.normal, TextureImporterType.NormalMap, false));
        Set(mat, "_MetallicGlossMap", "_METALLICSPECGLOSSMAP", Texture(m.ms, TextureImporterType.Default, false));
        Set(mat, "_OcclusionMap", "_OCCLUSIONMAP", Texture(m.ao, TextureImporterType.Default, false));

        if (m.clip)
        {
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", 0.5f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }
        if (m.transparent)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        if (m.doubleSided) mat.SetFloat("_Cull", 0f);

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material Copy(string folder, Material source)
    {
        Material mat = Asset($"{folder}/Materials/{Safe(source.name)}.mat");
        mat.SetTexture("_BaseMap", source.mainTexture);
        Color color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor")
                    : source.HasProperty("_Color") ? source.color : Color.white;
        color.a = 1f;
        // Под текстурой цвет из редактора моделей только затемняет картинку
        mat.SetColor("_BaseColor", source.mainTexture != null ? Color.white : color);
        mat.SetFloat("_Smoothness", 0.2f);
        mat.SetFloat("_Cull", 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static Material Asset(string path)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;

        mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    private static void Set(Material mat, string property, string keyword, Texture2D texture)
    {
        mat.SetTexture(property, texture);
        if (texture != null) mat.EnableKeyword(keyword);
        else mat.DisableKeyword(keyword);
    }

    private static Texture2D Texture(string path, TextureImporterType type, bool color)
    {
        if (string.IsNullOrEmpty(path)) return null;

        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new FileNotFoundException(path);
        importer.textureType = type;
        if (type == TextureImporterType.Default) importer.sRGBTexture = color;
        importer.maxTextureSize = 2048;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>Картинка со всеми префабами по порядку, чтобы проверить материалы глазами.</summary>
    private static void RenderPreview(System.Collections.Generic.List<GameObject> prefabs)
    {
        const int Cell = 384, Columns = 4;
        int rows = (prefabs.Count + Columns - 1) / Columns;
        var sheet = new Texture2D(Cell * Columns, Cell * rows, TextureFormat.RGBA32, false);

        for (int i = 0; i < prefabs.Count; i++)
        {
            var preview = new PreviewRenderUtility();
            var instance = UnityEngine.Object.Instantiate(prefabs[i]);
            preview.AddSingleGO(instance);

            Bounds b = Encapsulate(instance.GetComponentsInChildren<Renderer>());
            float radius = b.extents.magnitude;
            Camera cam = preview.camera;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = radius * 20f;
            cam.transform.position = b.center + new Vector3(-1f, 0.6f, -1f).normalized * radius * 3.6f;
            cam.transform.LookAt(b.center);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.35f, 0.45f, 0.55f);
            preview.lights[0].intensity = 1.3f;
            preview.lights[0].transform.rotation = Quaternion.Euler(40f, 30f, 0f);
            preview.ambientColor = new Color(0.5f, 0.5f, 0.5f);

            preview.BeginStaticPreview(new Rect(0, 0, Cell, Cell));
            preview.Render(true);
            Texture2D shot = preview.EndStaticPreview();
            var rt = RenderTexture.GetTemporary(Cell, Cell);
            Graphics.Blit(shot, rt);
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            sheet.ReadPixels(new Rect(0, 0, Cell, Cell), (i % Columns) * Cell, (rows - 1 - i / Columns) * Cell);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            preview.Cleanup();
        }

        sheet.Apply();
        Directory.CreateDirectory("Logs");
        File.WriteAllBytes(Preview, sheet.EncodeToPNG());
    }

    private static string Safe(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;

        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
