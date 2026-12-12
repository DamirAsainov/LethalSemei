// LethalSemei: builds a map scene automatically after scripts compile when <map>/BUILD_NOW.txt exists.
// Delete the trigger file (it is removed automatically after the build) to stop it.
using System.IO;
using UnityEditor;

[InitializeOnLoad]
static class LethalSemeiAutoBuild
{
    static LethalSemeiAutoBuild()
    {
        EditorApplication.delayCall += Check;
        // also try again when the user leaves Play mode
        EditorApplication.playModeStateChanged += st => { if (st == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += Check; };
    }

    [MenuItem("LethalSemei/Сцены/Тест: собрать «Медный рудник» (лог + превью)")]
    static void BuildMine() => LethalSemeiTerrainBuilder.AutoBuild("Assets/LethalSemeiMaps/mine");

    [MenuItem("LethalSemei/Сцены/Тест: собрать «Семей 900» (лог + превью)")]
    static void BuildSemey() => LethalSemeiTerrainBuilder.AutoBuild("Assets/LethalSemeiMaps/semey900");

    static void Check()
    {
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;   // re-run on EnteredEditMode
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        { EditorApplication.delayCall += Check; return; }
        const string root = "Assets/LethalSemeiMaps";
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.GetDirectories(root))
        {
            string trig = Path.Combine(dir, "BUILD_NOW.txt");
            if (!File.Exists(trig)) continue;
            File.Delete(trig);
            if (File.Exists(trig + ".meta")) File.Delete(trig + ".meta");
            LethalSemeiTerrainBuilder.AutoBuild(dir.Replace('\\', '/'));
        }
    }
}
