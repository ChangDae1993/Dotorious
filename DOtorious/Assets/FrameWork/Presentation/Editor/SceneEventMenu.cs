using System;
using System.Collections.Generic;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker;
using JYW.Game.ObjectMaker.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Keep mouse-look, orbit and right-drag panning available. A release at the
// original point is a click. Selection and the Scene view pivot are irrelevant.
[InitializeOnLoad]
public static class SceneEventMenu
{
    private static SceneView pressedView;
    private static Vector2 press;
    private static bool dragged;

    static SceneEventMenu()
    {
        SceneView.beforeSceneGui += InspectPointer;
        SceneView.duringSceneGui += PositionMenu;
        EditorApplication.focusChanged += focused => applicationFocused = focused;
        EditorApplication.playModeStateChanged += _ => Dismiss();
        EditorSceneManager.activeSceneChangedInEditMode += (_, _) => Dismiss();
    }

    private static SceneView opening;
    private static GameObject hit;
    private static PointMenu activeMenu;
    private static SceneView activeView;
    private static Rect menuBounds;
    private static bool applicationFocused = true;
    private static int unfocusedTicks;

    // Docked views can briefly lose keyboard focus during a layout. Check the
    // settled window on editor updates, and only while a menu is on screen.
    private static void CheckMenuFocus()
    {
        // Unity may already have copied the current update's invocation list
        // when a right-click replaces an open menu. Do not clear its new press.
        if (activeMenu == null) return;
        if (!activeView || EventSceneTargetField.IsPicking) { Dismiss(); return; }
        var focused = EditorWindow.focusedWindow;
        if (applicationFocused && (!focused || focused == activeView)) unfocusedTicks = 0;
        else if (++unfocusedTicks >= 2) Dismiss();
    }

    private static void Dismiss()
    {
        EditorApplication.update -= CheckMenuFocus;
        if (activeView) activeView.Repaint();
        activeMenu = null;
        activeView = null;
        opening = pressedView = null;
        hit = null;
    }

    private static void InspectPointer(SceneView view)
    {
        var e = Event.current;
        if (e == null) return;
        if (activeMenu != null)
        {
            if (!activeView || EventSceneTargetField.IsPicking) Dismiss();
            else if (e.type == EventType.MouseDown && view != activeView) Dismiss();
            else if (view == activeView)
            {
                if ((e.type == EventType.MouseDown && (e.button != 0 || !menuBounds.Contains(e.mousePosition))) ||
                    e.type == EventType.ScrollWheel) Dismiss();
                else activeMenu.HandleInput(e);
            }
        }
        if (e.button != 1) return;
        if (e.rawType == EventType.MouseDown)
        {
            pressedView = e.type != EventType.MouseDown || e.alt || GUIUtility.hotControl != 0 ||
                EventSceneTargetField.IsPicking ? null : view;
            press = e.mousePosition;
            dragged = false;
            opening = null;
            hit = null;
            return;
        }
        // Some editor layouts dispatch ContextClick after MouseUp. Only claim
        // the context click at the point we have just handled.
        if (e.type == EventType.ContextClick && (opening == view || activeView == view) &&
            (press - e.mousePosition).sqrMagnitude <= 16)
        {
            e.Use();
            return;
        }
        if (view != pressedView) return;
        if (e.rawType == EventType.MouseDrag || e.rawType == EventType.MouseUp)
            dragged |= (press - e.mousePosition).sqrMagnitude > 16;
        if (e.rawType != EventType.MouseUp && e.type != EventType.ContextClick) return;
        pressedView = null;
        if (dragged || e.alt || e.type is EventType.Ignore or EventType.Used) return;
        // Let navigation release the mouse before activating a menu.
        opening = view;
        // MouseDown and MouseDrag must stay available to camera navigation.
        // A completed stationary click belongs to this overlay, not a second menu.
        if (GUIUtility.hotControl == 0) e.Use();
        view.Repaint();
    }

    private static void PositionMenu(SceneView view)
    {
        var e = Event.current;
        if (e.rawType == EventType.MouseDown && view == pressedView && e.button == 1)
        {
            // Picking performs a render pass. A layout nested inside a repaint
            // cannot own that pass, even when Event.type says Layout.
            hit = HandleUtility.PickGameObject(press, false);
            return;
        }
        if (activeMenu != null && activeView == view)
        {
            if (e.type == EventType.Repaint)
            {
                PositionBounds(view);
                activeMenu.Draw();
            }
            return;
        }
        if (opening != view || e.type != EventType.Layout) return;
        opening = null;
        var target = hit;
        hit = null;
        var ray = HandleUtility.GUIPointToWorldRay(press);
        var plane = new Plane(Vector3.forward, Vector3.zero);
        if (!plane.Raycast(ray, out float distance)) return;
        var point = ray.GetPoint(distance);
        point.z = 0;
        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        var scene = stage != null ? stage.scene : target ? target.scene : SceneManager.GetActiveScene();
        if (!ActorSettingsMenu.CanOpen(target))
            target = ObjectAtPoint(scene, point, target);
        activeMenu = new PointMenu(target, scene, point);
        PositionBounds(view);
        activeView = view;
        // This pointer event belongs to the active view. A previous loss of
        // application focus must not cancel a new gesture.
        applicationFocused = true;
        unfocusedTicks = 0;
        EditorApplication.update -= CheckMenuFocus;
        EditorApplication.update += CheckMenuFocus;
        view.Repaint();
    }

    private static void PositionBounds(SceneView view)
    {
        var size = activeMenu.Size;
        var viewport = view.camera.pixelRect.size / EditorGUIUtility.pixelsPerPoint;
        menuBounds = new Rect(Mathf.Clamp(press.x, 0, Mathf.Max(0, viewport.x - size.x)),
            Mathf.Clamp(press.y, 0, Mathf.Max(0, viewport.y - size.y)), size.x, size.y);
    }

    // Full-screen art or a transparent part of a large sprite can win Unity's
    // GPU pick. In that case prefer a visible actor's hit area in the 2D plane.
    // A trigger can also be picked by its wireframe area without a renderer.
    private static GameObject ObjectAtPoint(Scene scene, Vector3 point, GameObject fallback)
    {
        if (!scene.IsValid() || !scene.isLoaded) return fallback;
        var visibility = SceneVisibilityManager.instance;
        float closest = float.PositiveInfinity;
        GameObject actor = null, region = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var item in root.GetComponentsInChildren<ObjectActor2D>())
            {
                if (!ActorSettingsMenu.CanOpen(item) || visibility.IsHidden(item.gameObject) ||
                    visibility.IsPickingDisabled(item.gameObject)) continue;
                // The prelude hides the visual until New Game. Its actor and
                // body already exist and are editable from the collider.
                if (item.TryGetComponent<Collider2D>(out var collider) && collider.OverlapPoint(point))
                {
                    float distance = ((Vector2)collider.bounds.center - (Vector2)point).sqrMagnitude;
                    if (distance < closest)
                    {
                        actor = item.gameObject;
                        closest = distance;
                    }
                }
                foreach (var renderer in item.GetComponentsInChildren<SpriteRenderer>())
                {
                    if (!renderer.enabled || !renderer.sprite || visibility.IsHidden(renderer.gameObject) ||
                        visibility.IsPickingDisabled(renderer.gameObject)) continue;
                    var bounds = renderer.bounds;
                    var local = new Vector3(point.x, point.y, bounds.center.z);
                    if (!bounds.Contains(local)) continue;
                    float distance = (bounds.center - local).sqrMagnitude;
                    if (distance >= closest) continue;
                    actor = item.gameObject;
                    closest = distance;
                }
            }
            foreach (var binding in root.GetComponentsInChildren<EventConditionRegion2D>())
            {
                if (visibility.IsHidden(binding.gameObject) || visibility.IsPickingDisabled(binding.gameObject)) continue;
                if (binding.TryGetComponent<Collider2D>(out var zone) && zone.OverlapPoint(point))
                    region = binding.gameObject;
            }
        }
        return actor ? actor : region ? region : fallback;
    }

    private sealed class PointMenu
    {
        private const int Header = 27, Row = 28;
        private readonly string coordinates;
        private readonly List<(GUIContent caption, Action action)> actions = new();
        private int focus;
        public int Count => actions.Count;

        internal PointMenu(GameObject clicked, Scene scene, Vector3 point)
        {
            coordinates = $"X  {point.x:0.##}     Y  {point.y:0.##}";
            var actor = ActorSettingsMenu.ResolveTarget(clicked);
            if (actor)
            {
                string name = ActorSettingsMenu.IsPlayer(actor) ? "플레이어 설정 열기" : "적 설정 열기";
                actions.Add((new GUIContent(name, EditorGUIUtility.ObjectContent(actor, actor.GetType()).image, actor.name),
                    () => ActorSettingsMenu.Open(actor)));
            }
            var binding = clicked ? clicked.GetComponentInParent<EventConditionRegion2D>(true) : null;
            if (binding)
                actions.Add((new GUIContent("접촉 이벤트 설정 열기", EditorGUIUtility.IconContent("ScriptableObject Icon").image),
                    () => EventContactWindow.Edit(binding)));
            // The ground under the sprite remains a valid destination. This is
            // intentionally a separate action, never an else branch of actor editing.
            bool canPlace = scene.IsValid() && scene.isLoaded && !EditorSceneManager.IsPreviewScene(scene)
                && !EditorApplication.isPlayingOrWillChangePlaymode && !PrefabStageUtility.GetCurrentPrefabStage();
            void PlaceAtPointer()
            {
                var body = FindPlayer(scene, clicked);
                if (body) EventContactWindow.Place(body, point);
                else EventContactWindow.ChoosePlayer(scene, point);
            }
            var trigger = new GUIContent("이벤트 콜라이더 생성", EditorGUIUtility.IconContent("BoxCollider2D Icon").image,
                canPlace ? "클릭한 지점에 플레이어 접촉 트리거와 EventSO를 만듭니다. 캐릭터를 따라가지 않습니다."
                         : "일반 씬의 편집 모드에서 생성할 수 있습니다.");
            actions.Add((trigger, canPlace ? (Action)PlaceAtPointer : null));
        }

        public Vector2 Size => new(224, Header + Row * Count + 5);

        private Rect RowRect(int index) => new(menuBounds.x + 3, menuBounds.y + Header + index * Row,
            menuBounds.width - 6, Row);

        public void HandleInput(Event e)
        {
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Escape) { e.Use(); Dismiss(); return; }
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Choose(focus); return; }
                if (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow)
                {
                    focus = (focus + Count + (e.keyCode == KeyCode.DownArrow ? 1 : -1)) % Count;
                    e.Use();
                    activeView.Repaint();
                }
                return;
            }
            if (!menuBounds.Contains(e.mousePosition)) return;
            if (e.type != EventType.MouseMove && e.type != EventType.MouseDown) return;
            for (int i = 0; i < Count; ++i)
            {
                if (!RowRect(i).Contains(e.mousePosition)) continue;
                if (e.type == EventType.MouseDown) { Choose(i); return; }
                if (focus != i) { focus = i; activeView.Repaint(); }
                return;
            }
            if (e.type == EventType.MouseDown) e.Use();
        }

        // The menu belongs to this SceneView. A native popup can lose focus to
        // its parent before the first repaint, dropping the entire click.
        public void Draw()
        {
            Handles.BeginGUI();
            try
            {
                var rect = menuBounds;
                bool dark = EditorGUIUtility.isProSkin;
                EditorGUI.DrawRect(rect, dark ? new Color(.1f,.1f,.1f) : new Color(.5f,.5f,.5f));
                EditorGUI.DrawRect(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
                    dark ? new Color(.22f,.22f,.22f) : new Color(.91f,.91f,.91f));
                GUI.Label(new Rect(rect.x + 11, rect.y + 4, rect.width - 22, 20), coordinates, EditorStyles.miniLabel);
                for (int i = 0; i < Count; ++i)
                {
                    var row = RowRect(i);
                    bool enabled = actions[i].action != null;
                    if (focus == i && enabled)
                        EditorGUI.DrawRect(row, dark ? new Color(.19f,.35f,.52f) : new Color(.65f,.82f,1));
                    using (new EditorGUI.DisabledScope(!enabled))
                        GUI.Label(new Rect(row.x + 7, row.y + 2, row.width - 14, row.height - 4), actions[i].caption, EditorStyles.label);
                }
            }
            finally { Handles.EndGUI(); }
        }

        private void Choose(int index)
        {
            Event.current.Use();
            Action action = actions[index].action;
            if (action == null) return;
            Dismiss();
            EditorApplication.delayCall += () => action();
        }
    }

    public static Collider2D FindPlayer(Scene scene, GameObject clicked)
    {
        if (!scene.IsValid() || !scene.isLoaded) return null;
        // Use the same role resolution as the settings row. A legacy PlayerSO
        // can live on an untagged ObjectActor2D without a PlayerActor2D component.
        Collider2D PlayerBody(ObjectActor2D actor)
        {
            if (!actor || actor.gameObject.scene != scene ||
                !ActorSettingsMenu.IsPlayer(ActorSettingsMenu.ResolveTarget(actor))) return null;
            return actor.BodyCollider ? actor.BodyCollider : actor.GetComponent<Collider2D>();
        }
        var direct = PlayerBody(clicked ? clicked.GetComponentInParent<ObjectActor2D>(true) : null);
        if (direct) return direct;
        var players = new List<Collider2D>();
        var tagged = new List<Collider2D>();
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var actor in root.GetComponentsInChildren<ObjectActor2D>(true))
            {
                var body = PlayerBody(actor);
                if (body) players.Add(body);
            }
            foreach (var collider in root.GetComponentsInChildren<Collider2D>(true))
                if (collider.CompareTag("Player")) tagged.Add(collider);
        }
        if (players.Count == 1) return players[0];
        return tagged.Count == 1 ? tagged[0] : null;
    }

    // Only the wrapper is new. The chosen action document, its conditions,
    // and other scene bindings that use the same action remain unchanged.
    public static EventConditionRegion2D CreateContact(Collider2D actor, Vector3 point, string folder)
    {
        if (!actor || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new ArgumentException("씬의 플레이어 Collider2D를 선택하세요.");
        var scene = actor.gameObject.scene;
        if (!scene.IsValid() || !scene.isLoaded || PrefabStageUtility.GetCurrentPrefabStage() ||
            EditorSceneManager.IsPreviewScene(scene))
            throw new ArgumentException("일반 씬에 있는 플레이어를 선택하세요.");
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
            throw new ArgumentException("클릭 위치를 확인하세요.");
        if (!AssetDatabase.IsValidFolder(folder)) throw new ArgumentException("EventSO 폴더가 없습니다.");
        string prefix = (string.IsNullOrEmpty(scene.name) ? "Scene" : scene.name) + "_Contact";
        string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + prefix + ".asset");
        const string label = "이벤트 콜라이더 생성";
        Undo.IncrementCurrentGroup();
        int undo = Undo.GetCurrentGroup();
        var asset = ScriptableObject.CreateInstance<EventSO>();
        try
        {
            asset.UseCondition = true;
            asset.ConditionSteps = new[] { new EventSO.EventStep() };
            AssetDatabase.CreateAsset(asset, path);
            var go = new GameObject(GameObjectUtility.GetUniqueNameForSibling(null, "Start_" + asset.name));
            SceneManager.MoveGameObjectToScene(go, scene);
            Undo.RegisterCreatedObjectUndo(go, label);
            Undo.RegisterCompleteObjectUndo(go.transform, label);
            go.transform.position = point;
            var zone = Undo.AddComponent<BoxCollider2D>(go);
            Undo.RegisterCompleteObjectUndo(zone, label);
            zone.size = new Vector2(2, 3);
            var result = EventConditionRegion2DPlacement.Assign(asset, zone, actor);
            AssetDatabase.SaveAssetIfDirty(asset);
            Undo.SetCurrentGroupName(label);
            Undo.CollapseUndoOperations(undo);
            return result;
        }
        catch
        {
            Undo.RevertAllDownToGroup(undo);
            if (asset && AssetDatabase.Contains(asset)) AssetDatabase.DeleteAsset(path);
            else if (asset) UnityEngine.Object.DestroyImmediate(asset);
            throw;
        }
    }

    public static EventSO.ConditionGroupData Contact(EventConditionRegion2D zone)
    {
        if (!zone || !zone.Event || zone.Event.Conditions == null ||
            zone.ConditionIndex < 0 || zone.ConditionIndex >= zone.Event.Conditions.Length) return null;
        var condition = zone.Event.Conditions[zone.ConditionIndex];
        return condition != null && (condition.Checks & EventSO.ConditionChecks.CollisionAB) != 0 &&
               condition.CollisionMode == EventSO.CollisionCheckMode.CurrentContact2D ? condition : null;
    }

    public static void SetEvent(EventConditionRegion2D zone, EventSO action)
    {
        var condition = Contact(zone) ?? throw new ArgumentException("접촉 조건을 먼저 연결하세요.");
        if (action == zone.Event) throw new ArgumentException("시작 조건 자신을 실행 이벤트로 지정할 수 없습니다.");
        if (action && !AssetDatabase.Contains(action)) throw new ArgumentException("저장된 EventSO를 선택하세요.");
        if (condition.ContactEvent == action) return;
        Undo.RecordObject(zone.Event, "접촉 실행 이벤트 변경");
        condition.ContactEvent = action;
        EditorUtility.SetDirty(zone.Event);
        AssetDatabase.SaveAssetIfDirty(zone.Event);
    }
}
