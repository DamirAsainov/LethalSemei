using System.Collections.Generic;
using ItemSystem;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Подготовка префабов лута к сети. Меню Mangilik:
///  1) Setup Loot Prefabs - добавляет на каждый префаб с компонентом Item из Assets/Prefabs/Items
///     NetworkIdentity и NetworkTransformReliable (позицию шлёт сервер);
///  2) Register Loot Prefabs In NetworkManager - вносит эти префабы в Registered Spawnable Prefabs
///     менеджера открытой сцены (откройте сцену main menu).
/// </summary>
public static class LootSetup
{
    private const string ItemsFolder = "Assets/Prefabs/Items";

    [MenuItem("Mangilik/Setup Loot Prefabs")]
    private static void SetupPrefabs()
    {
        int changed = 0;
        foreach (string path in FindItemPrefabs())
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                bool dirty = false;

                if (root.GetComponent<NetworkIdentity>() == null)
                {
                    root.AddComponent<NetworkIdentity>();
                    dirty = true;
                }

                if (root.GetComponent<NetworkTransformBase>() == null)
                {
                    var nt = root.AddComponent<NetworkTransformReliable>();
                    nt.syncDirection = SyncDirection.ServerToClient;
                    dirty = true;
                }

                var item = root.GetComponent<Item>();
                if (item != null && item.rb == null && root.TryGetComponent(out Rigidbody body))
                {
                    item.rb = body;
                    dirty = true;
                }

                if (dirty)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    changed++;
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        EditorUtility.DisplayDialog("Loot prefabs", $"Обновлено префабов: {changed}", "OK");
    }

    [MenuItem("Mangilik/Register Loot Prefabs In NetworkManager")]
    private static void RegisterPrefabs()
    {
        NetworkManager manager = Object.FindAnyObjectByType<NetworkManager>();
        if (manager == null)
        {
            EditorUtility.DisplayDialog("Loot prefabs", "В открытой сцене нет NetworkManager. Откройте сцену main menu.", "OK");
            return;
        }

        int added = 0;
        foreach (string path in FindItemPrefabs())
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null || prefab.GetComponent<NetworkIdentity>() == null) continue;
            if (manager.spawnPrefabs.Contains(prefab)) continue;

            Undo.RecordObject(manager, "Register loot prefab");
            manager.spawnPrefabs.Add(prefab);
            added++;
        }

        if (added > 0)
        {
            EditorUtility.SetDirty(manager);
            EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        }

        EditorUtility.DisplayDialog("Loot prefabs", $"Добавлено в NetworkManager: {added}. Сохраните сцену.", "OK");
    }

    private static IEnumerable<string> FindItemPrefabs()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { ItemsFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab != null && prefab.GetComponent<Item>() != null)
                yield return path;
        }
    }
}
