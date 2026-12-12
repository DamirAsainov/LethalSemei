using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Новая версия PanelHouseGenerator (старый скрипт не тронут). Строит панельку как замкнутый
/// прямоугольник нужного размера из тех же блоков.
/// Что исправлено по сравнению со старым:
///  - дом не заворачивает сам в себя: ставится только внешний контур, внутри нет ни одной панели;
///  - стены, закрытые соседним домом не ниже нашего, не создаются;
///  - размеры блоков считаются один раз по мешам, а не созданием объекта на каждый замер;
///  - результат повторяем по seed, нет Debug.Log в цикле, есть крыша;
///  - один коллайдер на дом вместо коллайдера на каждой панели.
/// Соглашение блоков то же, что и раньше: лицевая сторона смотрит по -X, длина идёт по Z.
/// </summary>
public class PanelHouseGeneratorV2 : MonoBehaviour
{
    public const float Module = 5f;

    /// <summary>Прямоугольник соседнего дома на плане: сквозь него наши стены не видно.</summary>
    [Serializable]
    public struct Footprint
    {
        public Vector2 center, size;
        public float yaw; // градусы, как Transform.eulerAngles.y
        public int floors;

        public bool Contains(Vector3 world)
        {
            Vector3 local = Quaternion.Euler(0f, -yaw, 0f) * new Vector3(world.x - center.x, 0f, world.z - center.y);
            return Mathf.Abs(local.x) < size.x / 2f && Mathf.Abs(local.z) < size.y / 2f;
        }
    }

    [Header("Блоки (те же префабы, что у старого генератора)")]
    public GameObject[] doorPrefabs;
    public GameObject[] stairsPrefabs;
    public GameObject[] balconyPrefabs;
    public GameObject lowerWallPrefab;
    public GameObject upperWallPrefab;

    [Header("Дом")]
    [Min(2)] public int floors = 9;
    [Min(1)] public int lengthModules = 8; // вдоль X
    [Min(1)] public int depthModules = 3;  // вдоль Z
    public int seed;
    public List<Footprint> neighbours = new List<Footprint>();

    private readonly Dictionary<GameObject, Bounds> sizes = new Dictionary<GameObject, Bounds>();
    private System.Random random;
    private Transform parts;

    [ContextMenu("Generate")]
    public void Generate()
    {
        Clear();
        sizes.Clear();
        random = new System.Random(seed);
        parts = new GameObject("Panels").transform;
        parts.SetParent(transform, false);

        float width = lengthModules * Module, depth = depthModules * Module;
        float top = 0f;

        for (int i = 0; i < lengthModules; i++)
        {
            float x = -width / 2f + Module * (i + 0.5f);
            // Дворовая сторона (-Z): подъезды через один с балконами; с улицы (+Z) только балконы
            top = Mathf.Max(top, Column(new Vector3(x, 0f, -depth / 2f), Vector3.back, i % 2 == 1 ? Kind.Door : Kind.Balcony));
            top = Mathf.Max(top, Column(new Vector3(x, 0f, depth / 2f), Vector3.forward, Kind.Balcony));
        }

        for (int i = 0; i < depthModules; i++)
        {
            float z = -depth / 2f + Module * (i + 0.5f);
            top = Mathf.Max(top, Column(new Vector3(width / 2f, 0f, z), Vector3.right, Kind.FullWall));
            top = Mathf.Max(top, Column(new Vector3(-width / 2f, 0f, z), Vector3.left, Kind.FullWall));
        }

        if (top <= 0f) top = (floors + 2) * Size(upperWallPrefab).size.y; // дом целиком закрыт соседями
        Roof(width, depth, top);

        var box = GetComponent<BoxCollider>();
        if (box == null) box = gameObject.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, top / 2f, 0f);
        box.size = new Vector3(width, top, depth);
    }

    public void Clear()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            Destroy_(transform.GetChild(i).gameObject);
    }

    private enum Kind { FullWall, Door, Balcony }

    /// <summary>Одна вертикаль шириной в модуль. Возвращает высоту, на которой она закончилась.</summary>
    private float Column(Vector3 local, Vector3 outward, Kind kind)
    {
        Vector3 justOutside = transform.TransformPoint(local + outward * 0.3f);
        foreach (Footprint other in neighbours)
            if (other.floors >= floors && other.Contains(justOutside))
                return 0f;

        var rotation = Quaternion.Euler(0f, Vector3.SignedAngle(Vector3.left, outward, Vector3.up), 0f);
        float y = 0f;

        switch (kind)
        {
            case Kind.Door:
                y += Place(Pick(doorPrefabs), local, rotation, y);
                for (int i = 0; i < floors - 1; i++) y += Place(Pick(stairsPrefabs), local, rotation, y);
                break;
            case Kind.Balcony:
                y += Place(lowerWallPrefab, local, rotation, y);
                for (int i = 0; i < floors; i++) y += Place(Pick(balconyPrefabs), local, rotation, y);
                break;
            default:
                y += Place(lowerWallPrefab, local, rotation, y);
                for (int i = 0; i <= floors; i++) y += Place(upperWallPrefab, local, rotation, y);
                return y;
        }

        y += Place(upperWallPrefab, local, rotation, y);
        return y;
    }

    private float Place(GameObject prefab, Vector3 local, Quaternion rotation, float y)
    {
        // Опорная точка блока лежит в плоскости стены, вдоль стены выравниваем по середине меша
        float along = Size(upperWallPrefab).center.z;
        Vector3 position = local + Vector3.up * y - rotation * new Vector3(0f, 0f, along);

        GameObject block = Spawn(prefab);
        block.transform.SetLocalPositionAndRotation(position, rotation);
        foreach (Collider c in block.GetComponentsInChildren<Collider>())
            Destroy_(c);

        return Size(prefab).size.y;
    }

    private GameObject Spawn(GameObject prefab)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
            return (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parts);
#endif
        return Instantiate(prefab, parts);
    }

    private GameObject Pick(GameObject[] prefabs) => prefabs[random.Next(prefabs.Length)];

    // Габариты блока в координатах его корня (поворот корня генератор задаёт сам)
    private Bounds Size(GameObject prefab)
    {
        if (sizes.TryGetValue(prefab, out Bounds bounds)) return bounds;

        MeshFilter filter = prefab.GetComponentInChildren<MeshFilter>();
        Matrix4x4 toRoot = Matrix4x4.Scale(prefab.transform.localScale) * prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        Bounds mesh = filter.sharedMesh.bounds;
        bounds = new Bounds(toRoot.MultiplyPoint3x4(mesh.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
            bounds.Encapsulate(toRoot.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, corner)));
        }

        sizes[prefab] = bounds;
        return bounds;
    }

    private void Roof(float width, float depth, float top)
    {
        GameObject roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
        roof.name = "Roof";
        roof.transform.SetParent(parts, false);
        roof.transform.localPosition = new Vector3(0f, top - 0.15f, 0f);
        roof.transform.localScale = new Vector3(width, 0.3f, depth);
        Destroy_(roof.GetComponent<Collider>());
        roof.GetComponent<Renderer>().sharedMaterial = upperWallPrefab.GetComponentInChildren<Renderer>().sharedMaterial;
    }

    private static void Destroy_(UnityEngine.Object target)
    {
        if (Application.isPlaying) Destroy(target);
        else DestroyImmediate(target);
    }
}
