using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace JYW.Game.ObjectMaker.Editor
{
    public static class ActorSettingsMenu
    {
        private const string HierarchyPath = "GameObject/AllinOne/캐릭터 설정 열기";
        private const string ProjectPath = "Assets/AllinOne/캐릭터 설정 열기";
        private const string ActorPath = "CONTEXT/ObjectActor2D/캐릭터 설정 열기";
        private const string DefinitionPath = "CONTEXT/ObjectDefinitionSO/캐릭터 설정 열기";

        [InitializeOnLoadMethod]
        private static void RegisterReferenceMenu()
        {
            EditorApplication.contextualPropertyMenu -= ReferenceMenu;
            EditorApplication.contextualPropertyMenu += ReferenceMenu;
        }

        private static void ReferenceMenu(GenericMenu menu, SerializedProperty property)
        {
            if (property != null && property.propertyType == SerializedPropertyType.ObjectReference && !property.hasMultipleDifferentValues)
                AddToMenu(menu, property.objectReferenceValue);
        }

        // Resolve the clicked visual, including inactive children. Never use a name, Object ID
        // or prefab path to identify an instance. Two scene copies can have different overrides.
        public static Object ResolveTarget(Object clicked)
        {
            if (!clicked) return null;
            if (clicked is ObjectDefinitionSO definition)
                return definition.Data.kind is ObjectKind.Player or ObjectKind.Monster ? definition : null;
            var go = clicked as GameObject ?? (clicked as Component)?.gameObject;
            if (!go) return null;
            var actor = go.GetComponentInParent<ObjectActor2D>(true);
            if (actor is EnemyActor2D or PlayerActor2D) return actor;
            // Older scene actors can reference a shared definition. The modern components
            // expose a transient SO facade, which must never become an editor target.
            return actor && !actor.UsesPrefabData ? ResolveTarget(actor.Definition) : null;
        }

        public static bool CanOpen(Object clicked) => ResolveTarget(clicked);

        public static bool IsPlayer(Object target) => target is PlayerActor2D ||
            target is ObjectDefinitionSO definition && definition.Data.kind == ObjectKind.Player;

        public static bool AddToMenu(GenericMenu menu, Object clicked)
        {
            var target = ResolveTarget(clicked);
            if (!target || menu == null) return false;
            string label = IsPlayer(target) ? "플레이어 설정 열기" : "적 설정 열기";
            menu.AddItem(new GUIContent(label), false, () => Open(target));
            return true;
        }

        public static bool Open(Object clicked)
        {
            var target = ResolveTarget(clicked);
            if (!target) return false;
            // The prefab workspace owns edits to standalone prefab roots only. In particular,
            // opening a scene instance must not silently redirect to the shared prefab.
            if (target is ObjectActor2D actor && EditorUtility.IsPersistent(actor))
            {
                var entry = ObjectPrefabCatalog.InspectEditablePrefab(actor.gameObject);
                if (entry.Supported && entry.Actor == actor) return ObjectMakerWindow.Open(entry.Prefab);
            }
            return ActorSettingsWindow.OpenTarget(target);
        }

        private static Object Context(MenuCommand command) => command?.context ?? Selection.activeObject;

        [MenuItem(HierarchyPath, true)]
        [MenuItem(ProjectPath, true)]
        [MenuItem(ActorPath, true)]
        [MenuItem(DefinitionPath, true)]
        private static bool Validate(MenuCommand command) => CanOpen(Context(command));

        // Unity propagates the GameObject creation group to the Hierarchy context menu.
        [MenuItem(HierarchyPath, false, 10)]
        [MenuItem(ProjectPath, false, 49)]
        [MenuItem(ActorPath, false, 49)]
        [MenuItem(DefinitionPath, false, 49)]
        private static void OpenContext(MenuCommand command) => Open(Context(command));
    }
}
