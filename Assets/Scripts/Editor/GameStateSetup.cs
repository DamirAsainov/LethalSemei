using Mirror;
using MangilikDays.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class GameStateSetup
{
    [MenuItem("Mangilik/Add GameState To Open Scene")]
    private static void AddGameState()
    {
        if (Object.FindAnyObjectByType<GameState>() != null)
        {
            EditorUtility.DisplayDialog("GameState", "В этой сцене GameState уже есть.", "OK");
            return;
        }

        var go = new GameObject("GameState");
        go.AddComponent<NetworkIdentity>();
        go.AddComponent<GameState>();
        go.AddComponent<GameStateOverlay>();

        Undo.RegisterCreatedObjectUndo(go, "Add GameState");
        Selection.activeGameObject = go;
        EditorSceneManager.MarkSceneDirty(go.scene);
    }
}
