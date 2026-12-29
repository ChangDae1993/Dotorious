using UnityEditor;
using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    [CustomEditor(typeof(ObjectActor2D), true)]
    public sealed class ObjectActor2DEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var actor = (ObjectActor2D)target;
            if ((!EditorUtility.IsPersistent(actor) || !actor.UsesPrefabData) && ActorSettingsMenu.CanOpen(actor))
            {
                string label = actor.UsesPrefabData ? "이 개체의 설정 열기" : "연결된 설정 원본 열기";
                if (GUILayout.Button(label, GUILayout.Height(27))) ActorSettingsMenu.Open(actor);
            }
            var prefab = EditorUtility.IsPersistent(actor) ? actor.gameObject : PrefabUtility.GetCorrespondingObjectFromSource(actor.gameObject);
            using (new EditorGUI.DisabledScope(!ObjectPrefabCatalog.InspectEditablePrefab(prefab).Supported))
                if (GUILayout.Button("AllinOneEditor에서 프리팹 편집", GUILayout.Height(27))) ObjectMakerWindow.Open(prefab);
            DrawDefaultInspector();
        }
    }
}
