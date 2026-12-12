// LethalSemei: modular panel building ("панелька") with walkable stairwells and apartments.
// One section = one entrance (подъезд): 15 m wide, 2.8 m per floor, a switchback stair core in the middle
// and a two-room apartment on each side. All boxes are merged into one mesh with a MeshCollider.
// Loot points are empty children named "LootPoint" (two per apartment).
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class PanelBuildingGenerator
{
    public const float SectionWidth = 15f, FloorHeight = 2.8f, Wall = 0.2f, CoreWidth = 3f, DoorH = 2.2f;
    const string MeshFolder = "Assets/_Project/Terrains/Meshes";

    class Boxes
    {
        public readonly List<CombineInstance> list = new List<CombineInstance>();
        readonly Mesh cube;
        public Boxes(Mesh cube) { this.cube = cube; }
        public void Add(Vector3 center, Vector3 size, Quaternion rot)
        {
            if (size.x <= 0.01f || size.y <= 0.01f || size.z <= 0.01f) return;
            list.Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(center, rot, size) });
        }
        public void Add(Vector3 center, Vector3 size) => Add(center, size, Quaternion.identity);
        // wall along X between x0..x1 at depth z, with optional door gap g0..g1
        public void WallX(float x0, float x1, float z, float y0, float h, float g0 = 0, float g1 = 0)
        {
            if (g1 > g0)
            {
                WallX(x0, g0, z, y0, h); WallX(g1, x1, z, y0, h);
                Add(new Vector3((g0 + g1) / 2, y0 + (DoorH + h) / 2, z), new Vector3(g1 - g0, h - DoorH, Wall));
                return;
            }
            Add(new Vector3((x0 + x1) / 2, y0 + h / 2, z), new Vector3(x1 - x0, h, Wall));
        }
        public void WallZ(float z0, float z1, float x, float y0, float h, float g0 = 0, float g1 = 0)
        {
            if (g1 > g0)
            {
                WallZ(z0, g0, x, y0, h); WallZ(g1, z1, x, y0, h);
                Add(new Vector3(x, y0 + (DoorH + h) / 2, (g0 + g1) / 2), new Vector3(Wall, h - DoorH, g1 - g0));
                return;
            }
            Add(new Vector3(x, y0 + h / 2, (z0 + z1) / 2), new Vector3(Wall, h, z1 - z0));
        }
    }

    public static GameObject Build(string name, int sections, int floors, float depth, Material mat)
    {
        sections = Mathf.Max(1, sections); floors = Mathf.Clamp(floors, 1, 25);
        float D = Mathf.Clamp(depth, 10f, 16f), H = FloorHeight, L = sections * SectionWidth, hc = CoreWidth / 2;
        var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var b = new Boxes(temp.GetComponent<MeshFilter>().sharedMesh);
        var root = new GameObject(name);
        var lootRoot = new GameObject("LootPoints").transform; lootRoot.SetParent(root.transform, false);

        float zf = -D / 2, zb = D / 2;                 // front (entrances) and back facades
        float landing = 2f, midLanding = 2.5f;
        float z0 = zf + landing, z1 = zb - midLanding, run = z1 - z0, rise = H / 2;
        float ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg, rampLen = Mathf.Sqrt(run * run + rise * rise);

        for (int f = 0; f <= floors; f++)
        {
            float y = f * H;
            for (int s = 0; s < sections; s++)
            {
                float cx = -L / 2 + SectionWidth * (s + 0.5f), xl = cx - SectionWidth / 2, xr = cx + SectionWidth / 2;
                // slabs: apartments full depth, core only landing (ground floor and roof are solid)
                b.Add(new Vector3((xl + cx - hc) / 2, y - Wall / 2, 0), new Vector3(SectionWidth / 2 - hc, Wall, D));
                b.Add(new Vector3((xr + cx + hc) / 2, y - Wall / 2, 0), new Vector3(SectionWidth / 2 - hc, Wall, D));
                if (f == 0 || f == floors) b.Add(new Vector3(cx, y - Wall / 2, 0), new Vector3(CoreWidth, Wall, D));
                else b.Add(new Vector3(cx, y - Wall / 2, zf + landing / 2), new Vector3(CoreWidth, Wall, landing));
                if (f == floors) continue;

                // stairs to the next floor: flight A up along +z (left half), mid landing, flight B back along -z (right half)
                b.Add(new Vector3(cx - hc / 2, y + rise / 2, (z0 + z1) / 2), new Vector3(hc, Wall, rampLen), Quaternion.Euler(-ang, 0, 0));
                b.Add(new Vector3(cx, y + rise - Wall / 2, zb - midLanding / 2), new Vector3(CoreWidth, Wall, midLanding));
                b.Add(new Vector3(cx + hc / 2, y + rise + rise / 2, (z0 + z1) / 2), new Vector3(hc, Wall, rampLen), Quaternion.Euler(ang, 0, 0));
                b.Add(new Vector3(cx, y + 0.5f, (z0 + z1) / 2), new Vector3(0.08f, 1f, run));            // railing between flights

                // facades
                if (f == 0) b.WallX(xl, xr, zf, y, H, cx - 0.8f, cx + 0.8f);                           // entrance door
                else b.WallX(xl, xr, zf, y, H);
                b.WallX(xl, xr, zb, y, H);
                // core walls with apartment doors from the landing
                b.WallZ(zf, zb, cx - hc, y, H, zf + 0.4f, zf + 1.6f);
                b.WallZ(zf, zb, cx + hc, y, H, zf + 0.4f, zf + 1.6f);
                // two rooms per apartment
                b.WallX(xl, cx - hc, 0, y, H, (xl + cx - hc) / 2 - 0.5f, (xl + cx - hc) / 2 + 0.5f);
                b.WallX(cx + hc, xr, 0, y, H, (xr + cx + hc) / 2 - 0.5f, (xr + cx + hc) / 2 + 0.5f);
                // party / end walls
                b.WallZ(zf, zb, xl, y, H);
                if (s == sections - 1) b.WallZ(zf, zb, xr, y, H);

                foreach (float ax in new[] { (xl + cx - hc) / 2, (xr + cx + hc) / 2 })
                    foreach (float az in new[] { -D / 4, D / 4 })
                    {
                        var lp = new GameObject("LootPoint").transform;
                        lp.SetParent(lootRoot, false);
                        lp.localPosition = new Vector3(ax, y + 0.4f, az);
                    }
            }
        }

        var mesh = new Mesh { name = name + "_mesh", indexFormat = IndexFormat.UInt32 };
        mesh.CombineMeshes(b.list.ToArray(), true, true);
        mesh.RecalculateBounds();
        Object.DestroyImmediate(temp);
        SaveMesh(mesh);
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        root.AddComponent<MeshRenderer>().sharedMaterial = mat;
        root.AddComponent<MeshCollider>().sharedMesh = mesh;
        root.isStatic = true;
        return root;
    }

    static void SaveMesh(Mesh mesh)
    {
        string[] parts = MeshFolder.Split('/'); string cur = parts[0];
        for (int i = 1; i < parts.Length; i++) { string n = cur + "/" + parts[i]; if (!AssetDatabase.IsValidFolder(n)) AssetDatabase.CreateFolder(cur, parts[i]); cur = n; }
        AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{MeshFolder}/{Sanitize(mesh.name)}.asset"));
    }

    static string Sanitize(string s)
    {
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace(' ', '_').Replace(',', '_').Replace('.', '_');
    }

    public static Material ConcreteMaterial()
    {
        const string path = "Assets/_Project/Terrains/Panel_Concrete.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        mat = new Material(shader) { color = new Color(0.72f, 0.71f, 0.68f) };
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    [MenuItem("LethalSemei/Panel Building/Test: 4 подъезда × 9 этажей")]
    static void Test()
    {
        var go = Build("Test_9x4", 4, 9, 12f, ConcreteMaterial());
        Selection.activeGameObject = go;
    }
}
