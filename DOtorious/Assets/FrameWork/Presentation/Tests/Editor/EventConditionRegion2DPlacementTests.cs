using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace JYW.Game.EventPlay.Tests
{
    public sealed class EventConditionRegion2DPlacementTests
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        string folder;
        Scene scene, previous;
        bool replacedUntitledScene;
        NewSceneSetup previousUntitledSetup;
        EventSO asset;
        EditorWindow window;
        string recoveryBackupDirectory;
        string temporaryRegionPrefab;
        readonly Dictionary<string, string> recoveryBackups = new Dictionary<string, string>();
        static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
        static EventConditionRegion2D Place(string name, params object[] args) => (EventConditionRegion2D)Find("EventConditionRegion2DPlacement").GetMethod(name, All).Invoke(null, args);
        static void Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, All).Invoke(target, args);
        GameObject New(string name)
        {
            var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, scene); return go;
        }

        [SetUp] public void SetUp()
        {
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
                Assert.Ignore("Close Prefab Mode before starting scene placement tests.");

            previous = SceneManager.GetActiveScene();
            bool hasUntitled = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(index => SceneManager.GetSceneAt(index))
                .Any(candidate => candidate.isLoaded && string.IsNullOrEmpty(candidate.path));

            if (hasUntitled)
            {
                if (SceneManager.sceneCount != 1 || !previous.IsValid() || !previous.isLoaded ||
                    previous.isDirty || !string.IsNullOrEmpty(previous.path) ||
                    !TryReadUntitledTemplate(previous, out previousUntitledSetup))
                    Assert.Ignore("Save the current scene setup before starting scene placement tests.");
            }

            folder = "Assets/__EventPlacementTests_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try
            {
                if (hasUntitled)
                {
                    // Unity cannot create anything additively while an untitled
                    // scene is open. Preserve a copy before replacing a clean stock scene.
                    string backupPath = folder + "/UntitledSceneBackup.unity";
                    Assert.IsTrue(EditorSceneManager.SaveScene(previous, backupPath, true),
                        "Could not save a copy of the untitled startup scene at " + backupPath);
                    Assert.IsTrue(File.Exists(backupPath), "Untitled scene backup was not written at " + backupPath);
                    scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    replacedUntitledScene = true;
                }
                else
                    scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

                Assert.IsTrue(scene.IsValid() && scene.isLoaded, "Unity did not create a loaded placement test scene.");
                if (SceneManager.GetActiveScene() != scene)
                    SceneManager.SetActiveScene(scene);
                Assert.AreEqual(scene, SceneManager.GetActiveScene(), "Could not activate the placement test scene.");

                string testScenePath = folder + "/TestScene.unity";
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, testScenePath),
                    "Could not save the placement test scene to " + testScenePath);
                asset = ScriptableObject.CreateInstance<EventSO>();
                asset.UseCondition = true;
                AssetDatabase.CreateAsset(asset, folder + "/Existing.asset");
            }
            catch
            {
                RestoreScenesAndDeleteAssets();
                throw;
            }
        }

        private static bool TryReadUntitledTemplate(Scene candidate, out NewSceneSetup template)
        {
            template = NewSceneSetup.EmptyScene;
            GameObject[] roots = candidate.GetRootGameObjects();
            if (roots.Length == 0) return true;

            // The untouched, default startup scene can also contain a camera
            // and a directional light. Do not replace a custom unnamed scene.
            if (roots.Any(root => root.transform.childCount != 0) ||
                roots.Count(root => root.name == "Main Camera" && root.GetComponent<Camera>() != null) != 1 ||
                roots.Count(root => root.name == "Directional Light" &&
                    root.TryGetComponent(out Light light) && light.type == LightType.Directional) != roots.Length - 1 ||
                roots.Length > 2)
                return false;

            template = NewSceneSetup.DefaultGameObjects;
            return true;
        }

        [TearDown] public void TearDown()
        {
            try
            {
                if (window != null) window.Close();
            }
            finally
            {
                window = null;
                try { RestoreRecoveryFiles(); }
                finally
                {
                    if (!string.IsNullOrEmpty(temporaryRegionPrefab)) AssetDatabase.DeleteAsset(temporaryRegionPrefab);
                    temporaryRegionPrefab = null;
                    RestoreScenesAndDeleteAssets();
                }
            }
        }

        private void RestoreScenesAndDeleteAssets()
        {
            if (replacedUntitledScene)
            {
                // Retain the saved original in the test folder if clean restoration fails.
                if (scene.IsValid() && scene.isLoaded && scene.isDirty)
                {
                    string teardownPath = folder + "/TemporaryTeardown.unity";
                    Assert.IsTrue(EditorSceneManager.SaveScene(scene, teardownPath),
                        "Could not save the dirty test scene before restoring the untitled startup scene: " + teardownPath);
                }
                var restored = EditorSceneManager.NewScene(previousUntitledSetup, NewSceneMode.Single);
                Assert.IsTrue(restored.IsValid() && restored.isLoaded, "Could not restore the untitled startup scene.");
            }
            else
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }

            if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            folder = null;
            scene = default;
            previous = default;
            replacedUntitledScene = false;
        }

        [Test] public void AssignAuthorsNativeConditionPreservesOtherChecksAndSupportsUndoRedo()
        {
            var parent = New("World");
            var player = New("Actor").AddComponent<BoxCollider2D>(); player.transform.SetParent(parent.transform);
            var region = New("Start").AddComponent<BoxCollider2D>(); region.transform.SetParent(parent.transform);
            region.size = new Vector2(7, 4); region.offset = Vector2.one;
            asset.UseCondition = false;
            asset.Conditions = new[] { new EventSO.ConditionGroupData { Checks = EventSO.ConditionChecks.InputKey } };
            asset.ConditionSteps = new[] { new EventSO.EventStep { Flags = new EventSO.EventStepFlags { IsWait = true }, Wait = new EventSO.WaitData { WaitTime = 1.234f } } };
            string before = EditorJsonUtility.ToJson(asset);
            var binding = Place("Assign", asset, region, player, 0);
            Assert.AreSame(asset, binding.Event); Assert.AreSame(player, binding.Actor);
            Assert.IsTrue(asset.UseCondition); Assert.IsTrue(region.isTrigger);
            Assert.AreEqual("World/Actor", asset.Conditions[0].CollisionObjectA);
            Assert.AreEqual("World/Start", asset.Conditions[0].CollisionObjectB);
            Assert.AreEqual(EventSO.CollisionCheckMode.CurrentContact2D, asset.Conditions[0].CollisionMode);
            Assert.IsTrue((asset.Conditions[0].Checks & EventSO.ConditionChecks.InputKey) != 0);
            Assert.AreEqual(1.234f, asset.ConditionSteps[0].Wait.WaitTime);
            Assert.AreEqual(new Vector2(7, 4), region.size); Assert.AreEqual(Vector2.one, region.offset);
            Undo.FlushUndoRecordObjects(); Undo.PerformUndo();
            Assert.IsNull(region.GetComponent<EventConditionRegion2D>()); Assert.IsFalse(region.isTrigger);
            Assert.AreEqual(before, EditorJsonUtility.ToJson(asset));
            Undo.PerformRedo();
            Assert.AreSame(asset, region.GetComponent<EventConditionRegion2D>().Event);
            Assert.IsTrue(region.isTrigger);
            Place("Assign", asset, region, player, 0);
            Assert.AreEqual(1, region.GetComponents<EventConditionRegion2D>().Length);
        }

        [Test] public void SavedSceneAndAssetRetainTheExactNativeConditionAndReferences()
        {
            var actor = New("Actor").AddComponent<BoxCollider2D>();
            var binding = Place("Create", asset, actor, new Vector3(5, 6, 0), new Vector2(2, 3), 0);
            temporaryRegionPrefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(binding);
            Assert.AreEqual(new Vector3(5, 6, 0), binding.transform.position);
            AssetDatabase.SaveAssets();
            string path = folder + "/Placement.unity"; Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
            var preview = EditorSceneManager.OpenPreviewScene(path);
            try
            {
                var saved = preview.GetRootGameObjects().Select(g => g.GetComponent<EventConditionRegion2D>()).Single(t => t != null);
                Assert.AreSame(asset, saved.Event); Assert.IsNotNull(saved.Actor);
                Assert.AreEqual(preview, saved.Actor.gameObject.scene);
                Assert.AreEqual(saved.name, asset.Conditions[0].CollisionObjectB);
                Assert.AreEqual(saved.Actor.name, asset.Conditions[0].CollisionObjectA);
                Assert.IsTrue(saved.GetComponent<BoxCollider2D>().isTrigger);
                Assert.AreEqual(0, saved.ConditionIndex);
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
            Undo.FlushUndoRecordObjects(); Undo.PerformUndo(); Assert.IsTrue(binding == null);
            Undo.PerformRedo(); Assert.AreEqual(1, scene.GetRootGameObjects().Count(g => g.GetComponent<EventConditionRegion2D>() != null));
        }

        [Test] public void RightClickUsesExactPointAndNativeConditionWithoutChangingTheSelectedEvent()
        {
            var player = New("Hero").AddComponent<BoxCollider2D>();
            player.tag = "Player";
            var manager = New("Presentation").AddComponent<AllinOneManager>();
            var menu = Find("SceneEventMenu");
            Assert.AreSame(player, menu.GetMethod("FindPlayer", All).Invoke(null, new object[] { scene, null }));
            var point = new Vector3(14.375f, -1.25f, 0);
            var source = EditorJsonUtility.ToJson(asset);
            var zone = (EventConditionRegion2D)menu.GetMethod("CreateContact", All)
                .Invoke(null, new object[] { player, point, folder });
            Assert.AreEqual(point, zone.transform.position);
            Assert.AreEqual(scene, zone.gameObject.scene);
            Assert.AreSame(player, zone.Actor);
            Assert.IsTrue(zone.GetComponent<BoxCollider2D>().isTrigger);
            Assert.IsTrue(zone.Event.UseCondition);
            Assert.AreEqual(1, zone.Event.Conditions.Length);
            var condition = zone.Event.Conditions[0];
            Assert.AreEqual(EventSO.ConditionChecks.CollisionAB, condition.Checks);
            Assert.AreEqual(EventSO.CollisionCheckMode.CurrentContact2D, condition.CollisionMode);
            Assert.AreEqual(player.name, condition.CollisionObjectA);
            Assert.AreEqual(zone.name, condition.CollisionObjectB);
            var registered = new SerializedObject(manager).FindProperty("authoredEvents");
            Assert.AreEqual(1, registered.arraySize);
            var documents = registered.GetArrayElementAtIndex(0).FindPropertyRelative("events");
            Assert.AreSame(zone.Event, documents.GetArrayElementAtIndex(0).objectReferenceValue);
            var choose = menu.GetMethod("SetEvent", All);
            Assert.Throws<TargetInvocationException>(() => choose.Invoke(null, new object[] { zone, zone.Event }));
            Undo.IncrementCurrentGroup();
            choose.Invoke(null, new object[] { zone, asset });
            Assert.AreSame(asset, zone.Event.Conditions[0].ContactEvent);
            Assert.AreEqual(source, EditorJsonUtility.ToJson(asset));
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.IsNull(zone.Event.Conditions[0].ContactEvent);
            Undo.PerformRedo();
            Assert.AreSame(asset, zone.Event.Conditions[0].ContactEvent);
            AssetDatabase.SaveAssetIfDirty(zone.Event);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            var preview = EditorSceneManager.OpenPreviewScene(scene.path);
            try
            {
                var stored = preview.GetRootGameObjects().Single(o => o.name == zone.name).GetComponent<EventConditionRegion2D>();
                Assert.AreEqual(point, stored.transform.position);
                Assert.AreEqual(preview, stored.Actor.gameObject.scene);
                Assert.AreSame(asset, stored.Event.Conditions[0].ContactEvent);
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
            Undo.PerformUndo();
            Undo.PerformUndo();
            Assert.IsTrue(zone == null);
            Assert.IsTrue(player);
            Undo.PerformRedo();
            var restored = scene.GetRootGameObjects().Select(o => o.GetComponent<EventConditionRegion2D>()).Single(item => item);
            Assert.IsTrue(restored.GetComponent<BoxCollider2D>().isTrigger);
            Assert.AreSame(player, restored.Actor);
            Assert.AreEqual(point, restored.transform.position);
            Assert.AreEqual(source, EditorJsonUtility.ToJson(asset));
        }

        [Test] public void ActorHitAreaWinsOverBackgroundAndAnOverlappingEventRegion()
        {
            var background = New("Snow");
            var hero = New("Hero");
            var body = hero.AddComponent<BoxCollider2D>();
            hero.AddComponent(Find("JYW.Game.ObjectMaker.PlayerActor2D"));
            var trigger = New("Gate");
            trigger.AddComponent<BoxCollider2D>().size = new Vector2(4, 3);
            trigger.AddComponent<EventConditionRegion2D>();
            var point = new Vector3(2.5f, 1.375f, 0);
            hero.transform.position = trigger.transform.position = point;
            Physics2D.SyncTransforms();

            var picker = Find("SceneEventMenu").GetMethod("ObjectAtPoint", All);
            GameObject Pick(Vector3 p) => (GameObject)picker.Invoke(null, new object[] { scene, p, background });
            Assert.AreSame(hero, Pick(point));
            Assert.AreSame(trigger, Pick(point + Vector3.right * 1.6f));
            Assert.AreSame(background, Pick(point + Vector3.right * 3));
            Assert.IsTrue(body);
            hero.SetActive(false);
            Assert.AreSame(trigger, Pick(point));
        }

        [Test] public void RightClickFindsAnUntaggedSharedPlayerDefinitionFromTerrainOrAnEnemy()
        {
            var hero = New("LegacyHero");
            var player = hero.AddComponent<BoxCollider2D>();
            var actorType = Find("JYW.Game.ObjectMaker.ObjectActor2D");
            var actor = hero.AddComponent(actorType);
            var definition = ScriptableObject.CreateInstance(Find("JYW.Game.ObjectMaker.PlayerSO"));
            AssetDatabase.CreateAsset(definition, folder + "/Hero.asset");
            var serialized = new SerializedObject(actor);
            serialized.FindProperty("definition").objectReferenceValue = definition;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var sprite = New("Visual");
            sprite.transform.SetParent(hero.transform);
            var enemy = New("Opponent");
            enemy.AddComponent<BoxCollider2D>();
            enemy.AddComponent(Find("JYW.Game.ObjectMaker.EnemyActor2D"));
            var resolve = Find("SceneEventMenu").GetMethod("FindPlayer", All);
            Collider2D Pick(GameObject target) => (Collider2D)resolve.Invoke(null, new object[] { scene, target });
            Assert.IsTrue(hero.CompareTag("Untagged"));
            Assert.AreSame(player, Pick(null));
            Assert.AreSame(player, Pick(enemy));
            var other = New("SecondHero");
            other.AddComponent<BoxCollider2D>();
            other.AddComponent(Find("JYW.Game.ObjectMaker.PlayerActor2D"));
            Assert.IsNull(Pick(null));
            Assert.AreSame(player, Pick(sprite));
        }

        [Test] public void RightClickRejectsAmbiguityAndRollsBackInvalidPositions()
        {
            var one = New("First").AddComponent<BoxCollider2D>();
            var two = New("Second").AddComponent<BoxCollider2D>();
            one.tag = two.tag = "Player";
            var menu = Find("SceneEventMenu");
            Assert.IsNull(menu.GetMethod("FindPlayer", All).Invoke(null, new object[] { scene, null }));
            int count = scene.rootCount;
            var create = menu.GetMethod("CreateContact", All);
            Assert.Throws<TargetInvocationException>(() =>
                create.Invoke(null, new object[] { one, new Vector3(float.NaN, 2, 0), folder }));
            one.name = "Duplicate";
            two.name = "Duplicate";
            Assert.Throws<TargetInvocationException>(() => create.Invoke(null, new object[] { one, Vector3.zero, folder }));
            Assert.AreEqual(count, scene.rootCount);
            Assert.AreEqual(1, AssetDatabase.FindAssets("t:EventSO", new[] { folder }).Length);
        }

        [Test] public void InvalidOrAmbiguousTargetsNeverMutateAssetOrScene()
        {
            var actor = New("Actor").AddComponent<BoxCollider2D>();
            var region = New("Start").AddComponent<BoxCollider2D>();
            int count = scene.rootCount; string before = EditorJsonUtility.ToJson(asset);
            Assert.Throws<TargetInvocationException>(() => Place("Assign", asset, region, actor, 9));
            Assert.Throws<TargetInvocationException>(() => Place("Create", asset, actor, Vector3.zero, Vector2.zero, 0));
            Assert.Throws<TargetInvocationException>(() => Place("Create", asset, actor, Vector3.zero, new Vector2(float.NaN, 2), 0));
            Assert.AreEqual(count, scene.rootCount);
            var child = New("Duplicate collider"); child.transform.SetParent(region.transform); child.AddComponent<BoxCollider2D>();
            Assert.Throws<TargetInvocationException>(() => Place("Assign", asset, region, actor, 0));
            Object.DestroyImmediate(child);
            New("Start");
            Assert.Throws<TargetInvocationException>(() => Place("Assign", asset, region, actor, 0));
            Assert.AreEqual(before, EditorJsonUtility.ToJson(asset));
            Assert.IsNull(region.GetComponent<EventConditionRegion2D>()); Assert.IsFalse(region.isTrigger);
        }
        private void PreserveRecoveryFiles(IEnumerable<string> roots)
        {
            string[] paths = roots.SelectMany(root => new[] { root, root + ".bak", root + ".tmp" }).Distinct().ToArray();
            recoveryBackupDirectory = Path.Combine(Path.GetTempPath(), "DotoriousEventPlacement_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(recoveryBackupDirectory);
            var verifiedCopies = new Dictionary<string, string>();
            using (var manifest = new StreamWriter(Path.Combine(recoveryBackupDirectory, "restore-manifest.txt")))
            {
                foreach (string original in paths)
                {
                    string copy = null;
                    if (File.Exists(original))
                    {
                        copy = Path.Combine(recoveryBackupDirectory, Path.GetFileName(original) + "." + verifiedCopies.Count);
                        File.Copy(original, copy);
                    }
                    verifiedCopies.Add(original, copy);
                    manifest.WriteLine((copy ?? "(original absent)") + " -> " + original);
                }
            }

            // The originals are touched only after every copy and the recovery
            // manifest are safely closed on disk. A crash leaves those copies intact.
            foreach (var entry in verifiedCopies)
                recoveryBackups.Add(entry.Key, entry.Value);
            foreach (var entry in recoveryBackups)
                if (entry.Value != null) File.Delete(entry.Key);
        }

        private void RestoreRecoveryFiles()
        {
            foreach (var entry in recoveryBackups)
            {
                if (entry.Value == null)
                {
                    if (File.Exists(entry.Key)) File.Delete(entry.Key);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(entry.Key));
                    File.Copy(entry.Value, entry.Key, true);
                }
            }

            // If restoration above throws, leave the disk copies and manifest for recovery.
            recoveryBackups.Clear();
            if (recoveryBackupDirectory == null) return;
            foreach (string file in Directory.GetFiles(recoveryBackupDirectory)) File.Delete(file);
            Directory.Delete(recoveryBackupDirectory);
            recoveryBackupDirectory = null;
        }

        private IEnumerator OpenEventWorkspace()
        {
            var type = Find("AllinOneEditor");
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("A graphics-enabled editor is required for real UI input.");
            if (Resources.FindObjectsOfTypeAll<EditorWindow>().Any(w => w.GetType() == type))
                Assert.Ignore("Existing user AllinOneEditor windows are never closed by this test.");
            string recovery = (string)type.GetProperty("MapRecoveryPath", All).GetValue(null);
            PreserveRecoveryFiles(new[] { recovery, Path.GetFullPath(ObjectWorkspaceRecovery.FilePath) });
            window = (EditorWindow)ScriptableObject.CreateInstance(type);
            window.position = new Rect(80, 80, 1200, 850); window.Show();
            if (window.rootVisualElement.Q("event-node-editor") == null) Call(window, "CreateGUI");
            Call(window, "SetTarget", asset); Call(window, "SetDetailed", false);
            window.Focus();
            for (int i = 0; i < 8; i++) { window.Repaint(); yield return null; }
        }

        [UnityTest] public IEnumerator CollisionNamesStayLiveAndSaveOnFieldExit()
        {
            asset.Conditions = new[] { new EventSO.ConditionGroupData {
                Checks = EventSO.ConditionChecks.CollisionAB,
                CollisionMode = EventSO.CollisionCheckMode.CurrentContact2D,
                CollisionObjectB = "Start_Dotorious_SB002"
            } };
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            yield return OpenEventWorkspace();
            string path = AssetDatabase.GetAssetPath(asset);
            var root = window.rootVisualElement;
            TextField Target(string side) => root.Q("event-node-start").Q("graph-field-CollisionObject" + side).Q<TextField>();
            void Click(Vector2 point)
            {
                window.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point, clickCount = 1 });
                window.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point, clickCount = 1 });
            }
            void ClickText(TextField input)
            {
                var bounds = input.worldBound;
                // The field also contains a label on the left.
                Click(new Vector2(bounds.xMax - 28, bounds.center.y));
                var focus = root.focusController.focusedElement as VisualElement;
                Assert.IsTrue(focus == input || (focus != null && input.Contains(focus)),
                    $"Expected focus on {input.label} at {bounds}, got {focus}.");
            }
            var a = Target("A");
            var b = Target("B");
            ClickText(a);
            yield return null;
            var before = File.ReadAllBytes(path);
            const string name = "Player";
            Undo.IncrementCurrentGroup();
            for (int i = 0; i < name.Length; ++i)
            {
                window.SendEvent(new Event { type = EventType.KeyDown, character = name[i] });
                window.SendEvent(new Event { type = EventType.KeyUp, character = name[i] });
                yield return null;
                Assert.AreSame(a, Target("A"));
                var focus = root.focusController.focusedElement as VisualElement;
                Assert.IsTrue(focus == a || (focus != null && a.Contains(focus)));
                Assert.AreEqual(name.Substring(0, i + 1), a.text);
                Assert.AreEqual(a.text, asset.Conditions[0].CollisionObjectA);
                Assert.IsTrue(before.SequenceEqual(File.ReadAllBytes(path)), "Saved a partial name.");
                if (i == 3)
                {
                    // Pause on "Play" longer than the former 750 ms idle save.
                    double resume = EditorApplication.timeSinceStartup + 1.2;
                    while (EditorApplication.timeSinceStartup < resume) yield return null;
                    Assert.IsTrue(before.SequenceEqual(File.ReadAllBytes(path)), "Saved while the input was still focused.");
                }
            }

            ClickText(b);
            yield return null;
            Assert.IsFalse(EditorUtility.IsDirty(asset), "Moving to the second input should save the first.");
            var firstSave = File.ReadAllBytes(path);
            Assert.IsFalse(firstSave.SequenceEqual(before));
            Undo.IncrementCurrentGroup();
            b.value = "Start_Well";
            Assert.IsTrue(EditorUtility.IsDirty(asset));
            Assert.AreEqual("Start_Well", asset.Conditions[0].CollisionObjectB);
            ClickText(b);
            yield return null;
            Assert.IsTrue(firstSave.SequenceEqual(File.ReadAllBytes(path)), "Repositioning the caret saved the field.");
            var canvas = root.Q("event-wires").worldBound;
            Click(new Vector2(canvas.xMax - 55, canvas.yMax - 55));
            yield return null;
            Assert.IsFalse(EditorUtility.IsDirty(asset), "Clicking the empty canvas should save the second name.");
            var savedBytes = File.ReadAllBytes(path);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.AreEqual("Start_Dotorious_SB002", asset.Conditions[0].CollisionObjectB);
            Undo.PerformRedo();
            Assert.AreEqual("Start_Well", asset.Conditions[0].CollisionObjectB);

            // Use a new GUID to read the saved data independently of Unity's live object.
            string copy = folder + "/Snapshot.asset";
            File.WriteAllBytes(copy, savedBytes);
            AssetDatabase.ImportAsset(copy, ImportAssetOptions.ForceSynchronousImport);
            var saved = AssetDatabase.LoadAssetAtPath<EventSO>(copy).Conditions[0];
            Assert.AreEqual(name, saved.CollisionObjectA);
            Assert.AreEqual("Start_Well", saved.CollisionObjectB);
            Assert.AreEqual(EventSO.CollisionCheckMode.CurrentContact2D, saved.CollisionMode);
        }

        [UnityTest] public IEnumerator ActualEventWorkspaceAssignButtonBindsChosenRegionAndPlayer()
        {
            yield return OpenEventWorkspace();
            var region = New("GUI region").AddComponent<BoxCollider2D>(); var player = New("GUI player").AddComponent<BoxCollider2D>();
            window.rootVisualElement.Q<ObjectField>("condition-start-region").value = region;
            window.rootVisualElement.Q<ObjectField>("condition-start-actor").value = player;
            var button = window.rootVisualElement.Q<Button>("condition-start-assign"); Assert.NotNull(button);
            window.rootVisualElement.Q<ScrollView>("simple-page").ScrollTo(button);
            for (int i = 0; i < 8; i++) { window.Repaint(); yield return null; }
            window.SendEvent(new Event { type = EventType.MouseDown, mousePosition = button.worldBound.center, button = 0, clickCount = 1 });
            window.SendEvent(new Event { type = EventType.MouseUp, mousePosition = button.worldBound.center, button = 0, clickCount = 1 });
            yield return null;
            var trigger = region.GetComponent<EventConditionRegion2D>(); Assert.NotNull(trigger);
            Assert.AreSame(asset, trigger.Event); Assert.AreSame(player, trigger.Actor);
            Assert.IsFalse(window.rootVisualElement.Q<Label>("condition-start-notice").ClassListContains("is-error"));
        }
    }
}
