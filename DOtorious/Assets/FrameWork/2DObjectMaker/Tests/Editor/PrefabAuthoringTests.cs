using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JYW.Game.ObjectMaker.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class PrefabAuthoringTests
    {
        private readonly List<string> paths = new List<string>();
        private readonly List<Object> objects = new List<Object>();
        private string Name => "PrefabAuthoring_" + Guid.NewGuid().ToString("N");
        private ObjectDefinitionData Data(ObjectKind kind)
        { var data = ObjectDefinitionData.CreateSG001(); data.kind = kind; data.displayName = Name; return data; }
        private ObjectMakerBuildResult Build(ObjectKind kind)
        {
            var result = ObjectMakerPrefabBuilder.MakePrefab(Data(kind));
            paths.Add(result.PrefabPath); paths.Add(result.AnimatorControllerPath);
            return result;
        }
        [TearDown] public void Cleanup()
        {
            foreach (var obj in objects.Where(o => o != null)) Object.DestroyImmediate(obj);
            foreach (string path in paths.Where(p => !string.IsNullOrEmpty(p)).Distinct()) AssetDatabase.DeleteAsset(path);
            objects.Clear(); paths.Clear();
        }
        [TestCase(ObjectKind.Player, "Assets/Player/")]
        [TestCase(ObjectKind.Monster, "Assets/Enemies/")]
        public void NewPrefabOwnsItsDataAndExactlyOneBehaviour(ObjectKind kind, string folder)
        {
            int definitions = AssetDatabase.FindAssets("t:ObjectDefinitionSO").Length;
            var result = Build(kind);
            Assert.That(result.PrefabPath, Does.StartWith(folder));
            Assert.That(result.Definition, Is.Null);
            Assert.That(AssetDatabase.FindAssets("t:ObjectDefinitionSO").Length, Is.EqualTo(definitions));
            var entry = ObjectPrefabCatalog.InspectEditablePrefab(result.Prefab);
            Assert.That(entry.Supported, Is.True, entry.Problem);
            Assert.That(entry.Kind, Is.EqualTo(kind));
            Assert.That(entry.Actor.UsesPrefabData, Is.True);
            Assert.That(result.Prefab.GetComponentsInChildren<MonoBehaviour>(true).Length, Is.EqualTo(1));
            Assert.That(File.ReadAllText(result.PrefabPath), Does.Contain("embeddedData:"));
            Assert.That(File.ReadAllText(result.PrefabPath), Does.Contain("definition: {fileID: 0}"));
        }
        [Test] public void ApplyAndReimportKeepGuidAndValuesOnPrefab()
        {
            var original = Build(ObjectKind.Player);
            string guid = AssetDatabase.AssetPathToGUID(original.PrefabPath);
            var document = ObjectWorkspaceDocument.CreatePrefab(original.Prefab); objects.Add(document);
            document.Data.core.maxHealth = 47; document.Data.player.gravityScale = 2.75f;
            document.Apply();
            AssetDatabase.ImportAsset(original.PrefabPath, ImportAssetOptions.ForceUpdate);
            var reopened = ObjectWorkspaceDocument.CreatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(original.PrefabPath)); objects.Add(reopened);
            Assert.That(AssetDatabase.AssetPathToGUID(original.PrefabPath), Is.EqualTo(guid));
            Assert.That(reopened.Data.core.maxHealth, Is.EqualTo(47));
            Assert.That(reopened.Data.player.gravityScale, Is.EqualTo(2.75f));
            Assert.That(reopened.IsDirty, Is.False); Assert.That(reopened.HasConflict, Is.False);
            string yaml = File.ReadAllText(original.PrefabPath);
            Assert.That(yaml, Does.Contain("maxHealth: 47")); Assert.That(yaml, Does.Contain("gravityScale: 2.75"));
        }

        [TestCase(ObjectKind.Player)]
        [TestCase(ObjectKind.Monster)]
        public void RoleSwitchKeepsLegacyDefinitionAndPrefabReferences(ObjectKind initial)
        {
            var data = Data(initial);
            data.movement.groundWalker = false;
            var built = ObjectMakerPrefabBuilder.Make(data);
            paths.AddRange(new[] { built.PrefabPath, built.AnimatorControllerPath, built.DefinitionPath });
            string[] guids = paths.Select(AssetDatabase.AssetPathToGUID).ToArray();
            var original = built.Definition;
            var opposite = initial == ObjectKind.Player ? ObjectKind.Monster : ObjectKind.Player;
            foreach (var kind in new[] { opposite, initial })
            {
                var modified = original.Data.Clone();
                modified.kind = kind;
                built = ObjectMakerPrefabBuilder.Make(modified, original);
                Assert.AreSame(original, built.Definition);
                var next = new[] { built.PrefabPath, built.AnimatorControllerPath, built.DefinitionPath };
                CollectionAssert.AreEqual(guids, next.Select(AssetDatabase.AssetPathToGUID).ToArray());
                Assert.AreSame(built.Prefab, original.GeneratedPrefab);
                Assert.AreEqual(kind, original.Data.kind);
                Assert.AreSame(original, built.Prefab.GetComponent<ObjectActor2D>().Definition);
                Assert.AreSame(original, ActorSettingsMenu.ResolveTarget(built.Prefab));
                Assert.AreEqual(kind == ObjectKind.Player, ActorSettingsMenu.IsPlayer(original));
                Assert.AreEqual(kind == ObjectKind.Player, built.Prefab.GetComponent<ObjectPlayerController2D>() != null);
                Assert.AreEqual(kind == ObjectKind.Monster, built.Prefab.GetComponent<ObjectMonsterBrain2D>() != null);
                Assert.AreEqual(kind == ObjectKind.Player ? 1f : 0f, built.Prefab.GetComponent<Rigidbody2D>().gravityScale);
            }
        }

        [TestCase(ObjectKind.Player)]
        [TestCase(ObjectKind.Monster)]
        public void RoleSwitchOnExplicitTypedAssetLeavesAllLinkedAssetsIntact(ObjectKind kind)
        {
            ObjectMakerPaths.EnsureGeneratedStructure();
            var definition = ObjectDefinitionSO.CreateFor(kind);
            string path = ObjectMakerPaths.GeneratedDefinitions + "/" + Name + ".asset";
            AssetDatabase.CreateAsset(definition, path);
            paths.Add(path);
            var built = ObjectMakerPrefabBuilder.Make(Data(kind), definition);
            paths.AddRange(new[] { built.PrefabPath, built.AnimatorControllerPath });
            Assert.AreSame(definition, built.Definition);
            Assert.AreSame(definition, ActorSettingsMenu.ResolveTarget(built.Prefab));
            string prefabGuid = AssetDatabase.AssetPathToGUID(built.PrefabPath);
            var modified = definition.Data.Clone();
            modified.core.maxHealth += 8;
            // The successful rebuild forces a reimport and may replace Unity's managed wrapper.
            built = ObjectMakerPrefabBuilder.Make(modified, definition);
            Assert.AreEqual(prefabGuid, AssetDatabase.AssetPathToGUID(built.PrefabPath));
            Assert.AreSame(built.Prefab, definition.GeneratedPrefab);
            Assert.AreEqual(modified.core.maxHealth, definition.Data.core.maxHealth);
            var contents = paths.Select(File.ReadAllText).ToArray();
            modified.kind = kind == ObjectKind.Player ? ObjectKind.Monster : ObjectKind.Player;
            Assert.Throws<InvalidOperationException>(() => ObjectMakerPrefabBuilder.Make(modified, definition));
            Assert.AreEqual(kind, definition.Data.kind);
            Assert.AreSame(built.Prefab, definition.GeneratedPrefab);
            Assert.AreSame(definition, built.Prefab.GetComponent<ObjectActor2D>().Definition);
            CollectionAssert.AreEqual(contents, paths.Select(File.ReadAllText).ToArray());
        }

        [TestCase(ObjectKind.Player)]
        [TestCase(ObjectKind.Monster)]
        public void RoleSwitchOnSingleActorPrefabKeepsItsAssetAndOneMatchingActor(ObjectKind initial)
        {
            var built = Build(initial);
            var guid = AssetDatabase.AssetPathToGUID(built.PrefabPath);
            var opposite = initial == ObjectKind.Player ? ObjectKind.Monster : ObjectKind.Player;
            foreach (var kind in new[] { opposite, initial })
            {
                var modified = built.Prefab.GetComponent<ObjectActor2D>().Data.Clone();
                modified.kind = kind;
                built = ObjectMakerPrefabBuilder.MakePrefab(modified, built.Prefab);
                paths.Add(built.AnimatorControllerPath);
                Assert.IsNull(built.Definition);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(built.PrefabPath));
                Assert.AreEqual(1, built.Prefab.GetComponentsInChildren<MonoBehaviour>(true).Length);
                var actor = built.Prefab.GetComponent<ObjectActor2D>();
                Assert.AreEqual(kind, actor.Kind);
                Assert.AreEqual(kind == ObjectKind.Player, actor is PlayerActor2D);
                Assert.AreEqual(kind == ObjectKind.Monster, actor is EnemyActor2D);
                Assert.AreSame(actor, ActorSettingsMenu.ResolveTarget(built.Prefab));
            }
        }

        [Test] public void DuplicatedPrefabIsAnIndependentEditingTarget()
        {
            var source = Build(ObjectKind.Player);
            string duplicatePath = "Assets/Player/" + Name + ".prefab"; paths.Add(duplicatePath);
            Assert.That(AssetDatabase.CopyAsset(source.PrefabPath, duplicatePath), Is.True);
            var duplicate = AssetDatabase.LoadAssetAtPath<GameObject>(duplicatePath);
            var document = ObjectWorkspaceDocument.CreatePrefab(duplicate); objects.Add(document);
            int oldHealth = source.Prefab.GetComponent<PlayerActor2D>().Data.core.maxHealth;
            document.Data.core.maxHealth = oldHealth + 21; var applied = document.Apply(); paths.Add(applied.AnimatorControllerPath);
            Assert.That(applied.AnimatorController, Is.Not.EqualTo(source.AnimatorController));
            Assert.That(source.Prefab.GetComponent<PlayerActor2D>().Data.core.maxHealth, Is.EqualTo(oldHealth));
            Assert.That(AssetDatabase.LoadAssetAtPath<GameObject>(duplicatePath).GetComponent<PlayerActor2D>().Data.core.maxHealth, Is.EqualTo(oldHealth + 21));
        }
        [Test] public void ImportRejectsDefinitionsSceneObjectsAndUnrelatedPrefabs()
        {
            var definition = ScriptableObject.CreateInstance<PlayerSO>(); objects.Add(definition);
            var sceneObject = new GameObject(Name); objects.Add(sceneObject); sceneObject.AddComponent<PlayerActor2D>();
            Assert.That(ObjectPrefabCatalog.InspectEditablePrefab(definition).Supported, Is.False);
            Assert.That(ObjectPrefabCatalog.InspectEditablePrefab(sceneObject).Supported, Is.False);
            string path = "Assets/Enemies/" + Name + ".prefab"; ObjectMakerPaths.EnsurePrefabFolder(ObjectKind.Monster); paths.Add(path);
            var empty = new GameObject(Name); objects.Add(empty);
            var unrelated = PrefabUtility.SaveAsPrefabAsset(empty, path);
            Assert.That(ObjectPrefabCatalog.InspectEditablePrefab(unrelated).Supported, Is.False);
        }
        [Test] public void UndoSpecialAttackAfterSaveOnlyChangesTheDraft()
        {
            var built = Build(ObjectKind.Monster);
            var document = ObjectWorkspaceDocument.CreatePrefab(built.Prefab); objects.Add(document);
            string guid = document.SourceGuid;
            Assert.That(document.Content.hideFlags & HideFlags.NotEditable, Is.EqualTo(HideFlags.None), "SerializedProperty fields must remain editable.");
            document.Content.hideFlags |= HideFlags.NotEditable;
            document.UsePrefabAuthoring();
            Assert.That(document.Content.hideFlags & HideFlags.NotEditable, Is.EqualTo(HideFlags.None), "Existing drafts must normalize their flags after a domain reload.");
            float initial = document.SpecialAttack.interval;
            Undo.RecordObject(document.Content, "Edit special attack");
            document.SpecialAttack.interval = initial + 3; Undo.FlushUndoRecordObjects(); document.Apply();
            Undo.PerformUndo();
            Assert.That(document.SourceGuid, Is.EqualTo(guid)); Assert.That(document.Prefab, Is.EqualTo(built.Prefab));
            Assert.That(document.SpecialAttack.interval, Is.EqualTo(initial));
            Assert.That(built.Prefab.GetComponent<EnemyActor2D>().specialAttack.interval, Is.EqualTo(initial + 3));
            Assert.That(document.HasConflict, Is.False); Assert.That(document.IsDirty, Is.True);
            Undo.PerformRedo(); Assert.That(document.IsDirty, Is.False);
        }
        [Test] public void LegacySkillFramesAreStoredOnPrefabWithoutOverwritingAuthoredFrames()
        {
            ObjectMakerPaths.EnsurePrefabFolder(ObjectKind.Player);
            string imagePath = "Assets/Player/" + Name + ".asset"; paths.Add(imagePath);
            var texture = new Texture2D(4, 4); AssetDatabase.CreateAsset(texture, imagePath);
            var first = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.one * .5f); first.name = "Original";
            var second = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.one * .5f); second.name = "Authored";
            AssetDatabase.AddObjectToAsset(first, imagePath); AssetDatabase.AddObjectToAsset(second, imagePath); AssetDatabase.SaveAssets();
            var effect = new GameObject(Name); objects.Add(effect);
            var legacy = effect.AddComponent<ObjectSkillVisual2D>(); legacy.frames = new[] { first }; legacy.framesPerSecond = 18;
            string effectPath = "Assets/Player/" + Name + ".prefab"; paths.Add(effectPath);
            var effectPrefab = PrefabUtility.SaveAsPrefabAsset(effect, effectPath);
            var data = Data(ObjectKind.Player); data.player.attacks[0].effectPrefab = effectPrefab;
            var built = ObjectMakerPrefabBuilder.MakePrefab(data); paths.Add(built.PrefabPath); paths.Add(built.AnimatorControllerPath);
            var attack = built.Prefab.GetComponent<PlayerActor2D>().Data.player.attacks[0];
            Assert.That(attack.visualFrames, Is.EqualTo(new[] { first })); Assert.That(attack.visualFramesPerSecond, Is.EqualTo(18));
            var copy = built.Prefab.GetComponent<PlayerActor2D>().Data.Clone(); copy.player.attacks[0].visualFrames = new[] { second };
            ObjectMakerPrefabBuilder.MakePrefab(copy, built.Prefab);
            Assert.That(built.Prefab.GetComponent<PlayerActor2D>().Data.player.attacks[0].visualFrames, Is.EqualTo(new[] { second }));
        }
        [Test] public void RecoveryPreservesEnemySpecialAttackAssetReferencesAndAilment()
        {
            var first = Build(ObjectKind.Monster); var reinforcement = Build(ObjectKind.Monster);
            var document = ObjectWorkspaceDocument.CreatePrefab(first.Prefab); objects.Add(document);
            document.SpecialAttack.enabled = true; document.SpecialAttack.interval = 7.25f;
            document.SpecialAttack.reinforcement = reinforcement.Prefab;
            document.Ailment.effect = "중독"; document.Ailment.seconds = 2.5f;
            var record = ObjectWorkspaceRecovery.Capture(document);
            var restored = ObjectWorkspaceRecovery.Restore(record); objects.Add(restored);
            Assert.That(restored.Content.hideFlags & HideFlags.NotEditable, Is.EqualTo(HideFlags.None), "Recovered fields must remain editable after reopening.");
            Assert.That(restored.PrefabAuthoring, Is.True); Assert.That(restored.Prefab, Is.EqualTo(first.Prefab));
            Assert.That(restored.SpecialAttack.reinforcement, Is.EqualTo(reinforcement.Prefab));
            Assert.That(restored.SpecialAttack.interval, Is.EqualTo(7.25f));
            Assert.That(restored.Ailment.seconds, Is.EqualTo(2.5f)); Assert.That(restored.IsDirty, Is.True);
            restored.Apply();
            var saved = first.Prefab.GetComponent<EnemyActor2D>();
            Assert.That(saved.specialAttack.reinforcement, Is.EqualTo(reinforcement.Prefab));
            Assert.That(saved.ailment.effect, Is.EqualTo("중독"));
            Assert.That(restored.IsDirty, Is.False); Assert.That(restored.HasConflict, Is.False);
        }
    }
}
