using System;
using UnityEditor;
using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    [CustomEditor(typeof(ObjectDefinitionSO), true)]
    public sealed class ObjectDefinitionSOEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (target is PlayerSO || target is EnemySO)
            {
                var source = (ObjectDefinitionSO)target;
                EditorGUILayout.LabelField(source.Data.displayName, EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Object ID", source.Data.objectId);
                EditorGUILayout.LabelField("체력", source.Data.core.maxHealth.ToString());
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("프리팹", source.GeneratedPrefab, typeof(GameObject), false);
                if (GUILayout.Button(target is PlayerSO ? "플레이어 설정 열기" : "적 설정 열기", GUILayout.Height(28)))
                    ActorSettingsMenu.Open(source);
                using (new EditorGUI.DisabledScope(!ObjectPrefabCatalog.InspectEditablePrefab(source.GeneratedPrefab).Supported))
                    if (GUILayout.Button("연결된 프리팹 편집", GUILayout.Height(28))) ObjectMakerWindow.Open(source.GeneratedPrefab);
                return;
            }
            serializedObject.Update();
            DrawDefaultInspector();
            bool changed = serializedObject.ApplyModifiedProperties();
            if (changed)
            {
                EditorUtility.SetDirty(target);
                AssetDatabase.SaveAssetIfDirty(target);
            }

            GUILayout.Space(8f);
            if (ActorSettingsMenu.CanOpen(target))
            {
                if (GUILayout.Button(ActorSettingsMenu.IsPlayer(target) ? "플레이어 설정 열기" : "적 설정 열기", GUILayout.Height(28f)))
                    ActorSettingsMenu.Open(target);
            }
            else if (GUILayout.Button("Open AllinOneEditor (Modify)", GUILayout.Height(28f)))
                ObjectMakerWindow.Open((ObjectDefinitionSO)target);

            if (GUILayout.Button("Modify Generated Prefab", GUILayout.Height(28f)))
            {
                var definition = (ObjectDefinitionSO)target;
                try
                {
                    ObjectMakerBuildResult result = ObjectMakerPrefabBuilder.Make(
                        definition.Data,
                        definition);
                    EditorGUIUtility.PingObject(result.Prefab);
                    Debug.Log("[2DObjectMaker] Modify 완료: " + result.PrefabPath);
                }
                catch (Exception exception)
                {
                    Debug.LogError("[2DObjectMaker] Modify 실패\n" + exception);
                }
            }
        }
    }
}
