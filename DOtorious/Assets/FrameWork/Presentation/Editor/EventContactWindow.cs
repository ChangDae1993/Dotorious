using System;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class EventContactWindow : EditorWindow
{
    [SerializeField] private EventConditionRegion2D binding;
    [SerializeField] private Vector3 location;
    private Scene scene;
    private string error;

    private void OnEnable() => Undo.undoRedoPerformed += Repaint;
    private void OnDisable() => Undo.undoRedoPerformed -= Repaint;

    private static EventContactWindow ShowPanel(Scene scene, Vector3 point, EventConditionRegion2D target)
    {
        var panel = GetWindow<EventContactWindow>(true, "접촉 이벤트", true);
        panel.minSize = new Vector2(396, 242);
        panel.binding = target;
        panel.location = point;
        panel.scene = scene;
        panel.error = null;
        panel.Show();
        panel.Repaint();
        return panel;
    }

    public static void Edit(EventConditionRegion2D target)
    {
        if (!target) return;
        Selection.activeGameObject = target.gameObject;
        ShowPanel(target.gameObject.scene, target.transform.position, target);
    }

    public static void ChoosePlayer(Scene scene, Vector3 point) => ShowPanel(scene, point, null);

    public static void Place(Collider2D actor, Vector3 point)
    {
        try
        {
            if (!AssetDatabase.IsValidFolder("Assets/Events")) AssetDatabase.CreateFolder("Assets", "Events");
            if (!AssetDatabase.IsValidFolder("Assets/Events/EventSO")) AssetDatabase.CreateFolder("Assets/Events", "EventSO");
            Edit(SceneEventMenu.CreateContact(actor, point, "Assets/Events/EventSO"));
        }
        catch (Exception ex)
        {
            if (actor) ShowPanel(actor.gameObject.scene, point, null).error = ex.Message;
            else Debug.LogWarning(ex.Message);
        }
    }

    private void OnGUI()
    {
        using var margin = new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins);
        GUILayout.Space(10);
        EditorGUILayout.LabelField("플레이어가 구역에 닿을 때", EditorStyles.boldLabel);
        using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
        if (!binding)
        {
            EditorGUILayout.LabelField($"생성 위치   X {location.x:0.00}    Y {location.y:0.00}", EditorStyles.miniLabel);
            EditorGUILayout.HelpBox(error ?? "플레이어를 하나로 특정할 수 없습니다. 이 씬에서 접촉할 대상을 지정하세요.", MessageType.Info);
            var actor = (Collider2D)EditorGUILayout.ObjectField("플레이어", null, typeof(Collider2D), true);
            if (actor)
            {
                if (actor.gameObject.scene != scene) error = "클릭한 위치와 같은 씬의 플레이어를 선택하세요.";
                else Place(actor, location);
            }
            return;
        }
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.ObjectField("플레이어", binding.Actor, typeof(Collider2D), true);
            EditorGUILayout.ObjectField("시작 구역", binding.GetComponent<BoxCollider2D>(), typeof(BoxCollider2D), true);
        }
        var contact = SceneEventMenu.Contact(binding);
        if (contact == null)
        {
            EditorGUILayout.HelpBox("접촉 조건이 변경되었습니다. 올인원에서 연결을 확인하세요.", MessageType.Warning);
            if (binding.Event && GUILayout.Button("조건 열기")) AllinOneEditor.OpenDocument(binding.Event);
            return;
        }

        GUILayout.Space(10);
        DrawAction(binding, contact, ref error);
        bool managed = false;
        foreach (var root in binding.gameObject.scene.GetRootGameObjects())
            if (root.GetComponentInChildren<AllinOneManager>(true)) { managed = true; break; }
        if (!managed) EditorGUILayout.HelpBox("이 씬에 자동 실행을 등록할 AllinOneManager가 없습니다.", MessageType.Warning);
        else EditorGUILayout.LabelField("씬을 저장하면 연결이 유지됩니다. 한 번 접촉하면 실행됩니다.", EditorStyles.wordWrappedMiniLabel);
    }

    internal static void DrawAction(EventConditionRegion2D zone, EventSO.ConditionGroupData condition, ref string error)
    {
        EditorGUI.BeginChangeCheck();
        var selected = (EventSO)EditorGUILayout.ObjectField("실행 이벤트", condition.ContactEvent, typeof(EventSO), false);
        if (EditorGUI.EndChangeCheck())
        {
            try { SceneEventMenu.SetEvent(zone, selected); error = null; }
            catch (Exception ex) { error = ex.Message; }
        }
        if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Warning);
        EditorGUILayout.LabelField(condition.ContactEvent
            ? "선택한 EventSO의 조건과 동작을 그대로 사용합니다."
            : "EventSO를 고르거나 올인원에서 이 구역의 동작을 작성하세요.", EditorStyles.wordWrappedMiniLabel);
        GUILayout.Space(6);
        using (new EditorGUILayout.HorizontalScope())
        {
            if (condition.ContactEvent && GUILayout.Button("실행 이벤트 열기", GUILayout.Height(26)))
                AllinOneEditor.OpenDocument(condition.ContactEvent);
            if (GUILayout.Button(condition.ContactEvent ? "접촉 조건 열기" : "올인원에서 동작 작성", GUILayout.Height(26)))
            {
                if (condition.ContactEvent) AllinOneEditor.OpenContact(zone);
                else AllinOneEditor.OpenDocument(zone.Event);
            }
        }
        GUILayout.Space(6);
    }
}

[CustomEditor(typeof(EventConditionRegion2D))]
internal sealed class EventConditionRegionInspector : Editor
{
    private string error;
    public override void OnInspectorGUI()
    {
        var zone = (EventConditionRegion2D)target;
        var condition = SceneEventMenu.Contact(zone);
        if (condition != null)
        {
            using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
            EventContactWindow.DrawAction(zone, condition, ref error);
        }
        DrawDefaultInspector();
    }

    [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected | GizmoType.Pickable)]
    private static void DrawZone(EventConditionRegion2D zone, GizmoType flags)
    {
        var box = zone.GetComponent<BoxCollider2D>();
        if (!box || !box.enabled) return;
        var oldMatrix = Gizmos.matrix;
        var oldColor = Gizmos.color;
        Gizmos.matrix = box.transform.localToWorldMatrix;
        Gizmos.color = new Color(.32f, .94f, .78f, (flags & GizmoType.Selected) != 0 ? .17f : .055f);
        Gizmos.DrawCube(box.offset, box.size);
        Gizmos.color = new Color(.32f, .94f, .78f, .78f);
        Gizmos.DrawWireCube(box.offset, box.size);
        Gizmos.color = oldColor;
        Gizmos.matrix = oldMatrix;
    }
}
