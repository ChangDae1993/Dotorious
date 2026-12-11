using JYW.Game.EventPlay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Stores explicit event references so authored assets can live outside Resources.</summary>
public static class AllinOneSceneDocuments
{
    public static bool Register(EventSO document, Scene scene)
    {
        if (!document || !scene.IsValid() || !scene.isLoaded) return false;
        AllinOneManager manager = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            manager = root.GetComponentInChildren<AllinOneManager>(true);
            if (manager) break;
        }
        if (!manager) return false;
        var serialized = new SerializedObject(manager);
        var bindings = serialized.FindProperty("authoredEvents");
        SerializedProperty binding = null;
        for (int i = 0; i < bindings.arraySize; i++)
        {
            var candidate = bindings.GetArrayElementAtIndex(i);
            if (candidate.FindPropertyRelative("sceneName").stringValue == scene.name) { binding = candidate; break; }
        }
        Undo.RecordObject(manager, "Register scene EventSO");
        if (binding == null)
        {
            bindings.arraySize++;
            binding = bindings.GetArrayElementAtIndex(bindings.arraySize - 1);
            binding.FindPropertyRelative("sceneName").stringValue = scene.name;
            binding.FindPropertyRelative("events").arraySize = 0;
        }
        var events = binding.FindPropertyRelative("events");
        for (int i = 0; i < events.arraySize; i++)
            if (events.GetArrayElementAtIndex(i).objectReferenceValue == document) return true;
        events.arraySize++;
        events.GetArrayElementAtIndex(events.arraySize - 1).objectReferenceValue = document;
        serialized.ApplyModifiedProperties();
        EditorUtility.SetDirty(manager);
        PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
        EditorSceneManager.MarkSceneDirty(scene);
        return true;
    }
}
