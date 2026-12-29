using System.Linq;
using JYW.Game.ObjectMaker.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class ActorSettingsMenuTests
    {
        private Scene scene;
        private Object[] selection;
        private string folder;
        private ActorSettingsWindow window;
        private GameObject prefab;

        [SetUp]
        public void SetUp()
        {
            selection = Selection.objects;
            scene = EditorSceneManager.NewPreviewScene();
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "ActorSettingsTest_" + System.Guid.NewGuid().ToString("N")));
        }

        [TearDown]
        public void TearDown()
        {
            if (window) window.Close();
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            if (!string.IsNullOrEmpty(folder)) AssetDatabase.DeleteAsset(folder);
            Selection.objects = selection;
        }

        private GameObject CopyPrefab(bool player)
        {
            string path = player ? "Assets/Player/AcornPlayer.prefab" : "Assets/Enemies/오일 수확 기계.prefab";
            Assert.IsTrue(AssetDatabase.CopyAsset(path, folder + "/Copy.prefab"));
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Copy.prefab");
            return prefab;
        }

        private ActorSettingsWindow Open(Object clicked)
        {
            Assert.IsTrue(ActorSettingsMenu.Open(clicked));
            window = Resources.FindObjectsOfTypeAll<ActorSettingsWindow>().Single();
            return window;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProjectAssetRoutesTheExactPrefabToTheExistingWorkspace(bool player)
        {
            var copy = CopyPrefab(player);
            var actor = copy.GetComponent<ObjectActor2D>();
            var original = ObjectMakerWindow.WorkspaceOpener;
            var editor = ScriptableObject.CreateInstance<ObjectMakerWindow>();
            try
            {
                Object bound = null;
                ObjectMakerWindow.WorkspaceOpener = source => { bound = source; return editor; };
                Assert.IsTrue(ActorSettingsMenu.Open(actor.SpriteRenderer));
                Assert.AreSame(copy, bound);
                Assert.AreSame(actor, ActorSettingsMenu.ResolveTarget(copy));
                Assert.IsFalse(EditorUtility.IsDirty(actor));
            }
            finally
            {
                ObjectMakerWindow.WorkspaceOpener = original;
                Object.DestroyImmediate(editor);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RightClickBindsTheClickedCopyAndUndoPreservesItsPriorOverride(bool player)
        {
            CopyPrefab(player);
            var original = prefab.GetComponent<ObjectActor2D>();
            int baseline = original.Data.core.maxHealth;
            var first = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var second = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var actor = second.GetComponent<ObjectActor2D>();
            actor.SpriteRenderer.gameObject.SetActive(false);
            var preview = actor.SpriteRenderer.sprite;
            Assert.IsTrue(preview);
            using (var props = new SerializedObject(actor))
            {
                props.FindProperty("embeddedData.core.maxHealth").intValue = baseline + 7;
                props.FindProperty("embeddedData.previewSprite").objectReferenceValue = preview;
                props.ApplyModifiedProperties();
            }
            Selection.activeGameObject = first;
            var menu = new GenericMenu();
            Assert.IsTrue(ActorSettingsMenu.AddToMenu(menu, actor.SpriteRenderer.gameObject));
            Assert.AreEqual(1, menu.GetItemCount());
            var panel = Open(actor.SpriteRenderer);
            Assert.AreSame(actor, panel.Target);
            Assert.AreEqual(baseline + 7, panel.Settings.FindPropertyRelative("core.maxHealth").intValue);
            Assert.AreSame(preview, panel.Settings.FindPropertyRelative("previewSprite").objectReferenceValue);
            Assert.IsNotNull(player ? panel.Settings.FindPropertyRelative("player.attacks") :
                panel.Settings.serializedObject.FindProperty("specialAttack"));
            Undo.IncrementCurrentGroup();
            var stats = panel.Settings.FindPropertyRelative("core.maxHealth");
            stats.intValue += 9;
            Assert.IsTrue(stats.serializedObject.ApplyModifiedProperties());
            Undo.FlushUndoRecordObjects();
            Assert.AreEqual(baseline + 16, actor.Data.core.maxHealth);
            Assert.IsTrue(stats.prefabOverride);
            Assert.AreEqual(baseline, first.GetComponent<ObjectActor2D>().Data.core.maxHealth);
            Assert.AreEqual(baseline, original.Data.core.maxHealth);
            Undo.PerformUndo();
            Assert.AreEqual(baseline + 7, panel.Settings.FindPropertyRelative("core.maxHealth").intValue);
            Assert.AreSame(preview, actor.Data.previewSprite);
            Undo.PerformRedo();
            Assert.AreEqual(baseline + 16, actor.Data.core.maxHealth);
            Assert.AreSame(first.GetComponent<ObjectActor2D>(), Open(first).Target);
            Assert.AreEqual(baseline, window.Settings.FindPropertyRelative("core.maxHealth").intValue);
            Assert.IsFalse(ActorSettingsMenu.Open(null));
            var unrelated = new GameObject("Unrelated");
            SceneManager.MoveGameObjectToScene(unrelated, scene);
            Assert.IsFalse(ActorSettingsMenu.AddToMenu(menu, unrelated));
            Assert.AreEqual(1, menu.GetItemCount());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PrefabContentsBindToTheEditingStageAndDoNotWriteTheSourceUntilSaved(bool player)
        {
            var asset = CopyPrefab(player);
            int baseline = asset.GetComponent<ObjectActor2D>().Data.core.maxHealth;
            var root = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(asset));
            try
            {
                var actor = root.GetComponent<ObjectActor2D>();
                Assert.AreSame(actor, Open(actor.SpriteRenderer).Target);
                var health = window.Settings.FindPropertyRelative("core.maxHealth");
                health.intValue += 3;
                Assert.IsTrue(health.serializedObject.ApplyModifiedProperties());
                Assert.AreEqual(baseline + 3, actor.Data.core.maxHealth);
                Assert.AreEqual(baseline, asset.GetComponent<ObjectActor2D>().Data.core.maxHealth);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            Assert.IsNull(window.Settings);
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(true, false)]
        public void LegacyDefinitionKeepsItsPrefabAndSharedReference(bool player, bool typed)
        {
            CopyPrefab(player);
            var definition = typed ? ObjectDefinitionSO.CreateFor(player ? ObjectKind.Player : ObjectKind.Monster) :
                ScriptableObject.CreateInstance<ObjectDefinitionSO>();
            definition.ReplaceData(prefab.GetComponent<ObjectActor2D>().Data);
            definition.SetGeneratedPrefab(prefab);
            AssetDatabase.CreateAsset(definition, folder + "/Legacy.asset");
            var go = new GameObject("Old actor", typeof(Rigidbody2D), typeof(BoxCollider2D));
            SceneManager.MoveGameObjectToScene(go, scene);
            var actor = go.AddComponent<ObjectActor2D>();
            actor.UseDefinition(definition);
            Assert.AreSame(definition, Open(go).Target);
            Assert.AreEqual(player ? "플레이어 설정" : "적 설정", window.titleContent.text);
            Assert.AreSame(definition, Open(definition).Target);
            var name = window.Settings.FindPropertyRelative("displayName");
            name.stringValue = "새 이름";
            Assert.IsTrue(name.serializedObject.ApplyModifiedProperties());
            Assert.AreEqual("새 이름", actor.Data.displayName);
            Assert.AreSame(definition, actor.Definition);
            Assert.AreSame(prefab, definition.GeneratedPrefab);
            Assert.AreNotEqual(actor.Data.displayName, prefab.GetComponent<ObjectActor2D>().Data.displayName);
        }
    }
}
