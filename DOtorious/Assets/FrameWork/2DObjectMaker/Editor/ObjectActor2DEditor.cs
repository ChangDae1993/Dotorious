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
            var prefab = EditorUtility.IsPersistent(actor) ? actor.gameObject : PrefabUtility.GetCorrespondingObjectFromSource(actor.gameObject);
            using (new EditorGUI.DisabledScope(!ObjectPrefabCatalog.InspectEditablePrefab(prefab).Supported))
                if (GUILayout.Button("AllinOneEditor에서 프리팹 편집", GUILayout.Height(27))) ObjectMakerWindow.Open(prefab);
            DrawDefaultInspector();
        }
    }
}
