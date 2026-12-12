using MangilikDays.Core;
using Mirror;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DeliveryPointSetup
{
    [MenuItem("Mangilik/Add Delivery Points To Open Scene")]
    private static void Add()
    {
        Vector3 origin = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        var kinds = (DeliveryKind[])System.Enum.GetValues(typeof(DeliveryKind));

        for (int i = 0; i < kinds.Length; i++)
        {
            // Куб-кнопка, на неё смотрят и жмут F
            var button = GameObject.CreatePrimitive(PrimitiveType.Cube);
            button.name = "DeliveryPoint " + kinds[i];
            button.transform.position = origin + Vector3.right * (i * 3f) + Vector3.up * 0.5f;
            button.transform.localScale = Vector3.one * 0.4f;

            button.AddComponent<NetworkIdentity>();
            button.AddComponent<DeliveryPoint>().Setup(kinds[i]);

            Undo.RegisterCreatedObjectUndo(button, "Add delivery point");
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorUtility.DisplayDialog("Delivery points",
            "Добавлено 3 кнопки. Жёлтая рамка - куда бросать вещи. Поставьте их на место и сохраните сцену.", "OK");
    }

    // Самопроверка расчёта продажи: ошибка появится в консоли после компиляции.
    [InitializeOnLoadMethod]
    private static void CheckSaleMath()
    {
        Debug.Assert(GameState.SaleValue(1000, 1f) == 1000, "SaleValue: обычная цена");
        Debug.Assert(GameState.SaleValue(1000, GameState.DemandAfterSale(1f)) == 900, "Продажа сбивает цену на 10%");
        Debug.Assert(GameState.DemandAfterSale(0.5f) == 0.5f, "Цена не падает ниже половины");
    }
}
