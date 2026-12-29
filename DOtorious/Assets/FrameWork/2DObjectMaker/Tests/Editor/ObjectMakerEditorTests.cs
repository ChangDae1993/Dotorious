using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using JYW.Game.ObjectMaker.Editor;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class ObjectMakerEditorTests
    {
        private Func<UnityEngine.Object, ObjectMakerWindow> workspaceOpener;

        // These tests exercise the original IMGUI controls and builder in isolation.
        // AllinOneEditorTests verifies the production router and multi-document workspace.
        private static ObjectMakerWindow OpenControls(UnityEngine.Object source = null)
        {
            // Open() routes to AllinOneEditor even before the workspace delegate is registered.
            // A fresh host avoids opening or editing the current workspace draft.
            Selection.activeObject = null;
            var window = EditorWindow.CreateWindow<ObjectMakerWindow>();
            window.Show();
            window.Focus();
            if (source) Selection.activeObject = source;
            return window;
        }

        [SetUp] public void IsolateSharedControls()
        { workspaceOpener = ObjectMakerWindow.WorkspaceOpener; ObjectMakerWindow.WorkspaceOpener = null; }
        [TearDown] public void RestoreWorkspaceRouter()
        { ObjectMakerWindow.WorkspaceOpener = workspaceOpener; }

        [Test]
        public void SG001DefaultMatchesDesignValues()
        {
            ObjectDefinitionData data = ObjectDefinitionData.CreateSG001();
            Assert.AreEqual("SG-001", data.displayName);
            Assert.AreEqual(1, data.core.maxHealth);
            Assert.AreEqual(0.5f, data.core.moveSpeed);
            Assert.AreEqual(5f, data.detection.frontDistance);
            Assert.AreEqual(1.5f, data.detection.rearDistance);
            Assert.AreEqual(2f, data.detection.verticalRange);
            Assert.AreEqual(8f, data.chase.maxDistanceFromSpawn);
            Assert.AreEqual(1.4f, data.chase.speedMultiplier);
            Assert.AreEqual(1.2f, data.attack.attackRange);
            Assert.AreEqual(1f, data.attack.targetInvulnerabilitySeconds);
            Assert.AreEqual(0.5f, data.attack.prepareSeconds);
            Assert.AreEqual(0.15f, data.attack.activeSeconds);
            Assert.AreEqual(0.7f, data.attack.recoverySeconds);
            Assert.AreEqual(0.8f, data.attack.cooldownSeconds);
            Assert.AreEqual(0.05f, data.hit.hitStopSeconds);
            Assert.AreEqual(6, data.ai.rules.Count);
            Assert.AreEqual(ObjectAICondition.HealthReached, data.ai.rules[0].when);
            Assert.AreEqual(0, data.ai.rules[0].condition.healthValue);
            Assert.AreEqual("HP 0 도달", data.ai.rules[0].label);
            Assert.AreEqual(ObjectAIAction.Attack, data.ai.rules[2].action);
            Assert.AreEqual(ObjectAIAction.FollowTarget, data.ai.rules[4].action);
            Assert.AreEqual(ObjectAIAction.Patrol, data.ai.rules[5].action);
            Assert.AreEqual(1, data.player.attacks.Count);
            Assert.AreEqual(1, data.player.attacks[0].comboSteps);
            Assert.GreaterOrEqual(ObjectBehaviorCatalog.ConditionCount, 20);
            Assert.GreaterOrEqual(ObjectBehaviorCatalog.ActionCount, 25);
        }

        [Test]
        public void SoundSettingsCloneDeeplyAndSanitizeValues()
        {
            AudioClip clip = AudioClip.Create("ObjectMakerAudioClone", 128, 1, 8000, false);
            try
            {
                ObjectDefinitionData source = ObjectDefinitionData.CreateSG001();
                source.player.walkSound.audioClip = clip;
                source.player.walkSound.volume = 2f;
                source.player.attacks[0].sound.audioClip = clip;
                source.ai.rules[0].conditionSound.audioClip = clip;
                source.ai.rules[0].actionSound.audioClip = clip;
                source.hit.sound.audioClip = clip;
                source.destruction.sound.audioClip = clip;
                source.Sanitize();

                ObjectDefinitionData clone = source.Clone();
                Assert.AreSame(clip, clone.player.walkSound.audioClip);
                Assert.AreEqual(1f, clone.player.walkSound.volume);
                Assert.AreNotSame(source.player.walkSound, clone.player.walkSound);
                Assert.AreNotSame(source.player.attacks[0].sound,
                    clone.player.attacks[0].sound);
                Assert.AreNotSame(source.ai.rules[0].conditionSound,
                    clone.ai.rules[0].conditionSound);
                Assert.AreNotSame(source.ai.rules[0].actionSound,
                    clone.ai.rules[0].actionSound);
                Assert.AreNotSame(source.hit.sound, clone.hit.sound);
                Assert.AreNotSame(source.destruction.sound, clone.destruction.sound);

                clone.player.walkSound.volume = 0.25f;
                Assert.AreEqual(1f, source.player.walkSound.volume,
                    "Modify draft의 Sound 변경이 원본 Definition에 먼저 반영됐습니다.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void BuilderCreatesLinkedDefinitionAndPrefab()
        {
            ObjectMakerBuildResult result = default;
            try
            {
                ObjectDefinitionData data = ObjectDefinitionData.CreateSG001();
                data.displayName = "ObjectMaker_EditorTest";
                result = ObjectMakerPrefabBuilder.Make(data);

                Assert.AreEqual("Assets/FrameWork/2DObjectMaker", ObjectMakerPaths.Root);
                Assert.AreEqual("Assets/Resources", ObjectMakerPaths.GeneratedRoot);
                Assert.IsNotNull(result.Definition);
                Assert.IsNotNull(result.Prefab);
                Assert.IsNotNull(result.AnimatorController);
                Assert.AreSame(result.Prefab, result.Definition.GeneratedPrefab);
                Assert.AreSame(result.AnimatorController, result.Definition.Data.animatorController);
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedDefinitions + "/", result.DefinitionPath);
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedEnemyPrefabs + "/", result.PrefabPath);
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedAnimators + "/",
                    result.AnimatorControllerPath);
                Assert.IsNotNull(result.Prefab.GetComponent<ObjectActor2D>());
                Assert.IsNotNull(result.Prefab.GetComponent<ObjectMonsterBrain2D>());
                Assert.IsNotNull(result.Prefab.GetComponent<ObjectFxController2D>());
                ObjectAudioController2D audio =
                    result.Prefab.GetComponent<ObjectAudioController2D>();
                Assert.IsNotNull(audio);
                Assert.IsNotNull(audio.OneShotSource);
                Assert.IsNotNull(audio.BehaviorLoopSource);
                Assert.GreaterOrEqual(result.Prefab.GetComponents<AudioSource>().Length, 2);
                Assert.IsNotNull(result.Prefab.GetComponent<Rigidbody2D>());
                Assert.IsNotNull(result.Prefab.GetComponent<Collider2D>());
                Animator prefabAnimator = result.Prefab.GetComponentInChildren<Animator>(true);
                Assert.IsNotNull(prefabAnimator);
                Assert.AreSame(result.AnimatorController, prefabAnimator.runtimeAnimatorController);
                Assert.IsNull(result.Definition.Data.previewSprite);
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Idle));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Walk));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Run));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Jump));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Attack));
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Hit));
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Dead));
                Assert.AreEqual(10, result.AnimatorController.layers[0].stateMachine.states.Length,
                    "Enemy 공용 그래프에 활성 AI 규칙과 무관한 State가 남아 있습니다.");
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleParameter,
                    AnimatorControllerParameterType.Int));
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyAttackPhaseParameter,
                    AnimatorControllerParameterType.Int));
                AssertAllMotionBindingsExist(result.Definition, result.AnimatorController);
                AnimatorState patrol = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleState(5, ObjectAIAction.Patrol));
                Assert.IsNotNull(patrol);
                Assert.IsTrue(HasAnyStateTransitionTo(result.AnimatorController, patrol));
                AnimatorState enemyPrepare = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleAttackState(
                        2,
                        ObjectAIAction.Attack,
                        ObjectMotionCondition.AttackPrepare));
                AnimatorState enemyActive = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleAttackState(
                        2,
                        ObjectAIAction.Attack,
                        ObjectMotionCondition.Attack));
                AnimatorState enemyRecover = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleAttackState(
                        2,
                        ObjectAIAction.Attack,
                        ObjectMotionCondition.AttackRecover));
                Assert.IsNotNull(enemyPrepare);
                Assert.IsNotNull(enemyActive);
                Assert.IsNotNull(enemyRecover);
                Assert.IsTrue(HasAnyStateTransitionTo(result.AnimatorController, enemyPrepare));
                Assert.IsTrue(HasTransitionTo(enemyPrepare, enemyActive));
                Assert.IsTrue(HasTransitionTo(enemyActive, enemyRecover));

                ObjectDefinitionData modified = result.Definition.Data.Clone();
                modified.ai.rules[5].enabled = false;
                result = ObjectMakerPrefabBuilder.Make(modified, result.Definition);
                Assert.IsNull(FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleState(5, ObjectAIAction.Patrol)),
                    "비활성화한 Enemy AI 규칙의 노드가 Modify 뒤 남아 있습니다.");
            }
            finally
            {
                if (!string.IsNullOrEmpty(result.PrefabPath))
                    AssetDatabase.DeleteAsset(result.PrefabPath);
                if (!string.IsNullOrEmpty(result.DefinitionPath))
                    AssetDatabase.DeleteAsset(result.DefinitionPath);
                if (!string.IsNullOrEmpty(result.AnimatorControllerPath))
                    AssetDatabase.DeleteAsset(result.AnimatorControllerPath);
            }
        }

        [Test]
        public void PlayerBuilderCreatesControllerAndAttackComboGraph()
        {
            ObjectMakerBuildResult result = default;
            try
            {
                ObjectDefinitionData data = ObjectDefinitionData.CreateSG001();
                data.displayName = "ObjectMaker_PlayerGraphTest";
                data.kind = ObjectKind.Player;
                data.movement.groundWalker = false;
                data.player.attacks = new List<ObjectPlayerAttack>
                {
                    new ObjectPlayerAttack
                    {
                        displayName = "Sword",
                        key = Key.J,
                        comboSteps = 3,
                        damage = 2
                    },
                    new ObjectPlayerAttack
                    {
                        displayName = "Skill",
                        key = Key.K,
                        comboSteps = 2,
                        damage = 5
                    }
                };

                result = ObjectMakerPrefabBuilder.Make(data);

                Assert.IsNotNull(result.Prefab.GetComponent<ObjectPlayerController2D>());
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedPlayerPrefabs + "/", result.PrefabPath);
                Assert.IsNull(result.Prefab.GetComponent<ObjectMonsterBrain2D>());
                Assert.AreEqual(1f, result.Prefab.GetComponent<Rigidbody2D>().gravityScale,
                    "Player는 이전 Enemy 지상 이동 설정과 관계없이 점프용 중력을 사용해야 합니다.");
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Walk));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Attack));
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Run));
                Assert.IsNotNull(FindState(result.AnimatorController, ObjectCommonAnimator.Jump));
                Assert.AreEqual(11, result.AnimatorController.layers[0].stateMachine.states.Length);
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.RunningParameter,
                    AnimatorControllerParameterType.Bool));
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.AttackingParameter,
                    AnimatorControllerParameterType.Bool));
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackParameter,
                    AnimatorControllerParameterType.Int));
                Assert.IsTrue(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerComboParameter,
                    AnimatorControllerParameterType.Int));
                AssertAllMotionBindingsExist(result.Definition, result.AnimatorController);
                for (int attack = 0; attack < 2; attack++)
                {
                    int steps = attack == 0 ? 3 : 2;
                    for (int combo = 0; combo < steps; combo++)
                    {
                        string stateName = ObjectAnimatorGraph2D.PlayerAttackState(attack, combo);
                        Assert.IsNotNull(FindState(result.AnimatorController, stateName));
                    }
                }

                AnimatorState first = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackState(0, 0));
                AnimatorState second = FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackState(0, 1));
                Assert.IsTrue(HasTransitionTo(first, second),
                    "첫 콤보 State에서 두 번째 콤보 State로 전이가 연결되지 않았습니다.");
                Assert.IsTrue(HasAnyStateTransitionTo(result.AnimatorController, first),
                    "Any State에서 첫 공격 State로 진입하는 전이가 없습니다.");
                Assert.IsFalse(HasParameter(
                    result.AnimatorController,
                    "Do_" + ObjectAnimatorGraph2D.PlayerAttackState(0, 0),
                    AnimatorControllerParameterType.Trigger),
                    "구형 공격별 Trigger가 남아 공용 변수 그래프와 중복됩니다.");
                string yaml = File.ReadAllText(Path.GetFullPath(result.DefinitionPath));
                StringAssert.Contains("player:", yaml);
                StringAssert.Contains("comboSteps: 3", yaml);
                StringAssert.Contains("runKey:", yaml);
                StringAssert.Contains("runSpeedMultiplier: 1.5", yaml);

                AnimatorState idle = FindState(
                    result.AnimatorController,
                    ObjectCommonAnimator.Idle);
                AnimatorState walk = FindState(
                    result.AnimatorController,
                    ObjectCommonAnimator.Walk);
                AnimatorState run = FindState(
                    result.AnimatorController,
                    ObjectCommonAnimator.Run);
                Assert.IsTrue(HasNamedTransition(idle, "Auto_Idle_Walk"));
                Assert.IsTrue(HasNamedTransition(idle, "Auto_Idle_Run"));
                Assert.IsTrue(HasNamedTransition(walk, "Auto_Walk_Run"));
                Assert.IsTrue(HasNamedTransition(run, "Auto_Run_Walk"));

                ObjectDefinitionData remapped = result.Definition.Data.Clone();
                remapped.player.moveLeftKey = Key.None;
                remapped.player.moveRightKey = Key.None;
                remapped.player.jumpKey = Key.None;
                remapped.player.attacks[1].key = Key.None;
                result = ObjectMakerPrefabBuilder.Make(remapped, result.Definition);
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Walk));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Run));
                Assert.IsNull(FindState(result.AnimatorController, ObjectCommonAnimator.Jump));
                Assert.IsNull(FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackState(1, 0)));
                Assert.IsNotNull(FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackState(0, 0)));
                Assert.IsFalse(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.SpeedParameter,
                    AnimatorControllerParameterType.Float));
                Assert.IsFalse(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.RunningParameter,
                    AnimatorControllerParameterType.Bool));
                Assert.IsFalse(HasParameter(result.AnimatorController,
                    ObjectAnimatorGraph2D.JumpParameter,
                    AnimatorControllerParameterType.Trigger));

                ObjectDefinitionData switched = result.Definition.Data.Clone();
                switched.kind = ObjectKind.Monster;
                result = ObjectMakerPrefabBuilder.Make(switched, result.Definition);
                Assert.IsNull(result.Prefab.GetComponent<ObjectPlayerController2D>());
                Assert.IsNotNull(result.Prefab.GetComponent<ObjectMonsterBrain2D>());
                Assert.AreEqual(0f, result.Prefab.GetComponent<Rigidbody2D>().gravityScale);
                Assert.IsNull(FindState(
                    result.AnimatorController,
                    ObjectAnimatorGraph2D.PlayerAttackState(0, 0)));
                Assert.IsFalse(HasNamedTransition(
                    FindState(result.AnimatorController, ObjectCommonAnimator.Idle),
                    "Auto_Idle_Walk"),
                    "Player에서 Enemy로 바꾼 뒤 Player 이동 전이가 남아 있습니다.");
            }
            finally
            {
                if (!string.IsNullOrEmpty(result.PrefabPath))
                    AssetDatabase.DeleteAsset(result.PrefabPath);
                if (!string.IsNullOrEmpty(result.DefinitionPath))
                    AssetDatabase.DeleteAsset(result.DefinitionPath);
                if (!string.IsNullOrEmpty(result.AnimatorControllerPath))
                    AssetDatabase.DeleteAsset(result.AnimatorControllerPath);
            }
        }

        [Test]
        public void UpdateKeepsPrefabSpriteAndAnimatorStateMotions()
        {
            ObjectMakerBuildResult created = default;
            ObjectMakerBuildResult updated = default;
            string spritePath = string.Empty;
            string clipPath = string.Empty;
            Texture2D texture = null;
            GameObject contents = null;
            try
            {
                ObjectDefinitionData data = ObjectDefinitionData.CreateSG001();
                data.displayName = "ObjectMaker_PreservedVisualTest";
                created = ObjectMakerPrefabBuilder.Make(data);

                spritePath = AssetDatabase.GenerateUniqueAssetPath(
                    ObjectMakerPaths.GeneratedRoot + "/PreservedSprite.png");
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                texture.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                texture.Apply();
                File.WriteAllBytes(Path.GetFullPath(spritePath), texture.EncodeToPNG());
                AssetDatabase.ImportAsset(spritePath, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(spritePath);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.SaveAndReimport();
                AssetDatabase.ImportAsset(
                    spritePath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                Sprite assignedSprite = null;
                UnityEngine.Object[] importedAssets = AssetDatabase.LoadAllAssetsAtPath(spritePath);
                for (int i = 0; i < importedAssets.Length; i++)
                {
                    assignedSprite = importedAssets[i] as Sprite;
                    if (assignedSprite != null)
                        break;
                }
                Assert.IsNotNull(assignedSprite);

                contents = PrefabUtility.LoadPrefabContents(created.PrefabPath);
                var replacementVisual = new GameObject("UserReplacementVisual");
                replacementVisual.transform.SetParent(contents.transform, false);
                replacementVisual.AddComponent<SpriteRenderer>().sprite = assignedSprite;
                replacementVisual.AddComponent<Animator>();
                PrefabUtility.SaveAsPrefabAsset(contents, created.PrefabPath);
                PrefabUtility.UnloadPrefabContents(contents);
                contents = null;

                clipPath = AssetDatabase.GenerateUniqueAssetPath(
                    ObjectMakerPaths.GeneratedAnimators + "/PreservedAttack.anim");
                var clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, clipPath);
                AnimatorState attackState = FindState(
                    created.AnimatorController,
                    ObjectAnimatorGraph2D.EnemyRuleAttackState(
                        2,
                        ObjectAIAction.Attack,
                        ObjectMotionCondition.Attack));
                attackState.motion = clip;
                EditorUtility.SetDirty(attackState);
                AssetDatabase.SaveAssets();

                updated = ObjectMakerPrefabBuilder.Make(
                    created.Definition.Data.Clone(),
                    created.Definition);

                Assert.AreEqual(created.AnimatorControllerPath, updated.AnimatorControllerPath);
                Assert.AreSame(clip,
                    FindState(
                        updated.AnimatorController,
                        ObjectAnimatorGraph2D.EnemyRuleAttackState(
                            2,
                            ObjectAIAction.Attack,
                            ObjectMotionCondition.Attack)).motion);
                Transform savedVisual = updated.Prefab.transform.Find("UserReplacementVisual");
                Assert.IsNotNull(savedVisual,
                    "Modify가 사용자가 Prefab에 추가한 표시용 자식 오브젝트를 삭제했습니다.");
                SpriteRenderer savedRenderer = savedVisual.GetComponent<SpriteRenderer>();
                Assert.AreSame(assignedSprite, savedRenderer.sprite);
                ObjectActor2D savedActor = updated.Prefab.GetComponent<ObjectActor2D>();
                Assert.AreSame(updated.Definition, savedActor.Definition);
                Assert.AreSame(savedRenderer, savedActor.SpriteRenderer,
                    "Modify 뒤 ObjectActor2D가 실제 표시용 SpriteRenderer를 사용하지 않습니다.");
                Assert.AreSame(updated.AnimatorController,
                    savedVisual.GetComponent<Animator>().runtimeAnimatorController,
                    "교체한 표시용 오브젝트에 공용 Animator가 연결되지 않았습니다.");
                Assert.IsNull(updated.Definition.Data.previewSprite,
                    "Prefab에서 바꾼 이미지는 Definition 입력값으로 되돌아가면 안 됩니다.");
            }
            finally
            {
                if (contents != null)
                    PrefabUtility.UnloadPrefabContents(contents);
                if (texture != null)
                    UnityEngine.Object.DestroyImmediate(texture);
                if (!string.IsNullOrEmpty(created.PrefabPath))
                    AssetDatabase.DeleteAsset(created.PrefabPath);
                if (!string.IsNullOrEmpty(created.DefinitionPath))
                    AssetDatabase.DeleteAsset(created.DefinitionPath);
                if (!string.IsNullOrEmpty(created.AnimatorControllerPath))
                    AssetDatabase.DeleteAsset(created.AnimatorControllerPath);
                if (!string.IsNullOrEmpty(clipPath))
                    AssetDatabase.DeleteAsset(clipPath);
                if (!string.IsNullOrEmpty(spritePath))
                    AssetDatabase.DeleteAsset(spritePath);
            }
        }

        [Test]
        public void ModifyPreservesLegacyAnimatorAfterOutputFolderChange()
        {
            ObjectMakerBuildResult result = default;
            string legacyController = null;
            bool createdLegacyRoot = !AssetDatabase.IsValidFolder("Assets/2DObjectMaker");
            try
            {
                var data = ObjectDefinitionData.CreateSG001();
                data.displayName = "ObjectMaker_LegacyFolderTest";
                result = ObjectMakerPrefabBuilder.Make(data);
                if (createdLegacyRoot) AssetDatabase.CreateFolder("Assets", "2DObjectMaker");
                legacyController = AssetDatabase.GenerateUniqueAssetPath(
                    "Assets/2DObjectMaker/ObjectMaker_LegacyFolderTest.controller");
                string guid = AssetDatabase.AssetPathToGUID(result.AnimatorControllerPath);
                Assert.IsEmpty(AssetDatabase.MoveAsset(result.AnimatorControllerPath, legacyController));
                var modified = ObjectMakerPrefabBuilder.Make(result.Definition.Data, result.Definition);
                Assert.AreEqual(legacyController, modified.AnimatorControllerPath);
                Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(modified.AnimatorControllerPath));
                Assert.AreEqual(result.PrefabPath, modified.PrefabPath);
                Assert.AreEqual(result.DefinitionPath, modified.DefinitionPath);
            }
            finally
            {
                if (!string.IsNullOrEmpty(result.PrefabPath)) AssetDatabase.DeleteAsset(result.PrefabPath);
                if (!string.IsNullOrEmpty(result.DefinitionPath)) AssetDatabase.DeleteAsset(result.DefinitionPath);
                if (!string.IsNullOrEmpty(legacyController)) AssetDatabase.DeleteAsset(legacyController);
                if (!string.IsNullOrEmpty(result.AnimatorControllerPath)) AssetDatabase.DeleteAsset(result.AnimatorControllerPath);
                if (createdLegacyRoot && Directory.Exists("Assets/2DObjectMaker") &&
                    Directory.GetFileSystemEntries("Assets/2DObjectMaker").Length == 0)
                    AssetDatabase.DeleteAsset("Assets/2DObjectMaker");
            }
        }

        [Test]
        public void GeneratedPrefabResolvesItsDefinitionForModify()
        {
            ObjectMakerBuildResult result = default;
            try
            {
                ObjectDefinitionData data = ObjectDefinitionData.CreateSG001();
                data.displayName = "ObjectMaker_ModifySourceTest";
                result = ObjectMakerPrefabBuilder.Make(data);

                ObjectActor2D actor = result.Prefab.GetComponent<ObjectActor2D>();
                Assert.IsNotNull(actor);
                Assert.AreSame(result.Definition, actor.Definition,
                    "생성 Prefab이 자신을 만든 Object Definition SO를 가지고 있지 않습니다.");
                Assert.AreSame(result.Definition,
                    ObjectMakerWindow.ResolveDefinition(result.Prefab),
                    "생성 Prefab을 2DObjectMaker에 넣었을 때 Definition을 찾지 못합니다.");
            }
            finally
            {
                if (!string.IsNullOrEmpty(result.PrefabPath))
                    AssetDatabase.DeleteAsset(result.PrefabPath);
                if (!string.IsNullOrEmpty(result.DefinitionPath))
                    AssetDatabase.DeleteAsset(result.DefinitionPath);
                if (!string.IsNullOrEmpty(result.AnimatorControllerPath))
                    AssetDatabase.DeleteAsset(result.AnimatorControllerPath);
            }
        }

        [UnityTest]
        public IEnumerator WindowAcceptsTextInputAndMakeSoClick()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("EditorWindow 입력 검증은 그래픽 장치가 있는 Editor에서 실행합니다.");

            ObjectMakerWindow window = null;
            ObjectDefinitionSO generated = null;
            string prefabPath = string.Empty;
            string definitionPath = string.Empty;
            string animatorControllerPath = string.Empty;
            const string typedSuffix = "_UI";

            try
            {
                window = OpenControls();
                window.position = new Rect(100f, 100f, 900f, 760f);

                var windowData = new SerializedObject(window);
                string[] foldouts =
                {
                    "showCore", "showRules", "showContactDamage", "showMovement", "showDetection",
                    "showChase", "showAttack", "showHit", "showDestruction", "showMotions",
                    "showSceneSpawns"
                };
                for (int i = 0; i < foldouts.Length; i++)
                    windowData.FindProperty(foldouts[i]).boolValue = false;
                windowData.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                windowData.ApplyModifiedPropertiesWithoutUndo();

                window.Repaint();
                yield return null;
                yield return null;
                StringAssert.StartsWith("Make", ObjectMakerWindow.LastBuildButtonLabelForTests);

                Assert.Greater(ObjectMakerWindow.LastDisplayNameRectForTests.width, 0f);
                window.Focus();
                Click(window, ObjectMakerWindow.LastDisplayNameRectForTests.center);
                yield return null;
                SendKey(window, KeyCode.End);
                for (int i = 0; i < typedSuffix.Length; i++)
                    SendCharacter(window, typedSuffix[i]);
                yield return null;

                windowData.Update();
                string typedName = windowData.FindProperty("draft")
                    .FindPropertyRelative("displayName").stringValue;
                Assert.IsTrue(typedName.EndsWith(typedSuffix, StringComparison.Ordinal),
                    "2DObjectMaker 텍스트 필드가 실제 키 입력을 받지 못했습니다: " + typedName);

                Assert.Greater(ObjectMakerWindow.LastMakeButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastMakeButtonRectForTests.center);
                yield return null;
                yield return null;

                generated = window.CurrentDefinitionForTests;
                Assert.IsNotNull(generated, "Make SO 실제 클릭으로 Definition이 생성되지 않았습니다.");
                Assert.AreEqual(typedName, generated.Data.displayName);
                Assert.IsNotNull(generated.GeneratedPrefab);
                Assert.IsInstanceOf<AnimatorController>(generated.Data.animatorController);
                Assert.IsNull(generated.Data.previewSprite);
                Assert.IsFalse(generated.Data.ai.useLegacyTuning);
                Assert.AreEqual(6, generated.Data.ai.rules.Count);
                StringAssert.StartsWith("Modify", ObjectMakerWindow.LastBuildButtonLabelForTests,
                    "생성 뒤 버튼이 Modify 모드로 바뀌지 않았습니다.");

                definitionPath = AssetDatabase.GetAssetPath(generated);
                prefabPath = AssetDatabase.GetAssetPath(generated.GeneratedPrefab);
                animatorControllerPath = AssetDatabase.GetAssetPath(
                    generated.Data.animatorController);
                Assert.IsTrue(File.Exists(Path.GetFullPath(definitionPath)));
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedEnemyPrefabs + "/", prefabPath);
                var actor = generated.GeneratedPrefab.GetComponent<ObjectActor2D>();
                Assert.IsNotNull(actor);
                Assert.AreSame(generated, actor.Definition);
                Assert.IsNotNull(generated.GeneratedPrefab.GetComponent<ObjectMonsterBrain2D>());
                StringAssert.StartsWith(ObjectMakerPaths.GeneratedAnimators + "/",
                    animatorControllerPath);
                StringAssert.Contains(typedSuffix, File.ReadAllText(Path.GetFullPath(definitionPath)));

                window.Close();
                window = null;
                yield return null;

                window = OpenControls();
                window.position = new Rect(100f, 100f, 900f, 760f);
                windowData = new SerializedObject(window);
                windowData.FindProperty("followSelection").boolValue = false;
                string[] modifyFoldouts =
                {
                    "showCore", "showRules", "showContactDamage", "showMovement",
                    "showDetection", "showChase", "showAttack", "showHit",
                    "showDestruction", "showMotions", "showSceneSpawns"
                };
                for (int i = 0; i < modifyFoldouts.Length; i++)
                    windowData.FindProperty(modifyFoldouts[i]).boolValue = false;
                windowData.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                windowData.ApplyModifiedPropertiesWithoutUndo();
                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastDefinitionDropRectForTests.width, 0f);

                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences =
                    new UnityEngine.Object[] { generated.GeneratedPrefab };
                window.SendEvent(new Event
                {
                    type = EventType.DragUpdated,
                    mousePosition = ObjectMakerWindow.LastDefinitionDropRectForTests.center
                });
                window.SendEvent(new Event
                {
                    type = EventType.DragPerform,
                    mousePosition = ObjectMakerWindow.LastDefinitionDropRectForTests.center
                });
                yield return null;
                yield return null;
                Assert.AreSame(generated, window.CurrentDefinitionForTests,
                    "생성 Prefab을 드롭했을 때 Prefab이 가진 Definition을 읽지 못했습니다.");
                StringAssert.StartsWith("Modify", ObjectMakerWindow.LastBuildButtonLabelForTests);

                windowData.Update();
                windowData.FindProperty("draft")
                    .FindPropertyRelative("core")
                    .FindPropertyRelative("maxHealth").intValue = 9;
                windowData.ApplyModifiedPropertiesWithoutUndo();
                Click(window, ObjectMakerWindow.LastMakeButtonRectForTests.center);
                yield return null;
                yield return null;
                Assert.AreSame(generated, window.CurrentDefinitionForTests);
                Assert.AreEqual(9, generated.Data.core.maxHealth,
                    "Modify 실제 클릭이 기존 Definition을 재정의하지 못했습니다.");
                Assert.AreEqual(definitionPath, AssetDatabase.GetAssetPath(generated));
                Assert.AreEqual(prefabPath, AssetDatabase.GetAssetPath(generated.GeneratedPrefab));
                Assert.AreEqual(animatorControllerPath,
                    AssetDatabase.GetAssetPath(generated.Data.animatorController));
                StringAssert.Contains("maxHealth: 9",
                    File.ReadAllText(Path.GetFullPath(definitionPath)));

                window.Close();
                window = null;
                yield return null;
                window = OpenControls(generated.GeneratedPrefab);
                yield return null;
                Assert.AreSame(generated, window.CurrentDefinitionForTests,
                    "Modify 뒤 Prefab으로 창을 다시 열었을 때 Definition이 유지되지 않았습니다.");
                Assert.AreEqual(typedName, window.CurrentDefinitionForTests.Data.displayName);
            }
            finally
            {
                if (window != null)
                    window.Close();
                Selection.activeObject = null;
                if (!string.IsNullOrEmpty(prefabPath))
                    AssetDatabase.DeleteAsset(prefabPath);
                if (!string.IsNullOrEmpty(definitionPath))
                    AssetDatabase.DeleteAsset(definitionPath);
                if (!string.IsNullOrEmpty(animatorControllerPath))
                    AssetDatabase.DeleteAsset(animatorControllerPath);
            }
        }

        [UnityTest]
        public IEnumerator RuleListAddButtonCreatesReusableRuleCard()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("EditorWindow 입력 검증은 그래픽 장치가 있는 Editor에서 실행합니다.");

            ObjectMakerWindow window = null;
            try
            {
                window = OpenControls();
                window.position = new Rect(120f, 120f, 900f, 760f);
                var serialized = new SerializedObject(window);
                string[] closedFoldouts =
                {
                    "showCore", "showContactDamage", "showHit", "showDestruction",
                    "showMotions", "showSceneSpawns"
                };
                for (int i = 0; i < closedFoldouts.Length; i++)
                    serialized.FindProperty(closedFoldouts[i]).boolValue = false;
                serialized.FindProperty("showRules").boolValue = true;
                SerializedProperty rules = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules");
                rules.arraySize = 0;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastAddRuleButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastAddRuleButtonRectForTests.center);
                yield return null;

                serialized.Update();
                rules = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules");
                Assert.AreEqual(1, rules.arraySize,
                    "실제 '+ ~할 때 규칙 추가' 클릭으로 규칙 카드가 생성되지 않았습니다.");
                SerializedProperty added = rules.GetArrayElementAtIndex(0);
                Assert.AreEqual((int)ObjectAICondition.NoTarget,
                    added.FindPropertyRelative("when").enumValueIndex);
                Assert.AreEqual((int)ObjectAIAction.Stop,
                    added.FindPropertyRelative("action").enumValueIndex);
            }
            finally
            {
                if (window != null)
                    window.Close();
                Selection.activeObject = null;
            }
        }

        [UnityTest]
        public IEnumerator RuleDropdownsAcceptActualOptionClicks()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("EditorWindow 입력 검증은 그래픽 장치가 있는 Editor에서 실행합니다.");

            ObjectMakerWindow window = null;
            try
            {
                window = OpenControls();
                window.position = new Rect(140f, 140f, 900f, 760f);
                var serialized = new SerializedObject(window);
                string[] closedFoldouts =
                {
                    "showCore", "showContactDamage", "showHit", "showDestruction",
                    "showMotions", "showSceneSpawns"
                };
                for (int i = 0; i < closedFoldouts.Length; i++)
                    serialized.FindProperty(closedFoldouts[i]).boolValue = false;
                serialized.FindProperty("showRules").boolValue = true;
                SerializedProperty rules = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules");
                rules.arraySize = 1;
                SerializedProperty first = rules.GetArrayElementAtIndex(0);
                first.FindPropertyRelative("when").enumValueIndex = (int)ObjectAICondition.NoTarget;
                first.FindPropertyRelative("action").enumValueIndex = (int)ObjectAIAction.Stop;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastConditionPopupRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastConditionPopupRectForTests.center);
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastConditionChoiceRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastConditionChoiceRectForTests.center);
                yield return null;

                serialized.Update();
                first = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules")
                    .GetArrayElementAtIndex(0);
                Assert.AreEqual((int)ObjectAICondition.HasTarget,
                    first.FindPropertyRelative("when").enumValueIndex,
                    "~할 때 드롭다운의 실제 항목 클릭이 반영되지 않았습니다.");

                Click(window, ObjectMakerWindow.LastActionPopupRectForTests.center);
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastActionChoiceRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastActionChoiceRectForTests.center);
                yield return null;
                serialized.Update();
                first = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules")
                    .GetArrayElementAtIndex(0);
                Assert.AreEqual((int)ObjectAIAction.Wait,
                    first.FindPropertyRelative("action").enumValueIndex,
                    "공용 AI 행동 드롭다운의 실제 항목 클릭이 반영되지 않았습니다.");
            }
            finally
            {
                if (window != null)
                    window.Close();
                Selection.activeObject = null;
            }
        }

        [UnityTest]
        public IEnumerator HealthReachedConditionAndValuePersistThroughMakeAndReopen()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("EditorWindow 입력 검증은 그래픽 장치가 있는 Editor에서 실행합니다.");

            ObjectMakerWindow window = null;
            string definitionPath = null;
            string prefabPath = null;
            string animatorControllerPath = null;
            try
            {
                window = OpenControls();
                window.position = new Rect(150f, 150f, 900f, 820f);
                var serialized = new SerializedObject(window);
                string[] closedFoldouts =
                {
                    "showCore", "showContactDamage", "showHit", "showDestruction",
                    "showMotions", "showSceneSpawns"
                };
                for (int i = 0; i < closedFoldouts.Length; i++)
                    serialized.FindProperty(closedFoldouts[i]).boolValue = false;
                serialized.FindProperty("showRules").boolValue = true;
                SerializedProperty draft = serialized.FindProperty("draft");
                draft.FindPropertyRelative("objectId").stringValue = "ObjectMaker_HpReachedUiTest";
                draft.FindPropertyRelative("displayName").stringValue = "ObjectMaker_HpReachedUiTest";
                SerializedProperty rules = draft
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules");
                rules.arraySize = 1;
                SerializedProperty first = rules.GetArrayElementAtIndex(0);
                first.FindPropertyRelative("label").stringValue = "파괴될 때";
                first.FindPropertyRelative("when").enumValueIndex =
                    (int)ObjectAICondition.NoTarget;
                first.FindPropertyRelative("action").enumValueIndex =
                    (int)ObjectAIAction.DestroySelf;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                window.Repaint();
                yield return null;
                yield return null;
                Click(window, ObjectMakerWindow.LastConditionPopupRectForTests.center);
                yield return null;
                Assert.Greater(
                    ObjectMakerWindow.LastHealthReachedConditionChoiceRectForTests.width,
                    0f,
                    "~할 때 목록에 '특정 HP에 도달했을 때'가 없습니다.");
                Click(window,
                    ObjectMakerWindow.LastHealthReachedConditionChoiceRectForTests.center);
                yield return null;

                serialized.Update();
                first = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules")
                    .GetArrayElementAtIndex(0);
                Assert.AreEqual((int)ObjectAICondition.HealthReached,
                    first.FindPropertyRelative("when").enumValueIndex);

                window.Repaint();
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastHealthReachedValueRectForTests.width, 0f,
                    "HP 도달 조건을 골라도 특정 HP 입력칸이 열리지 않았습니다.");
                Click(window, ObjectMakerWindow.LastHealthReachedValueRectForTests.center);
                yield return null;
                SendSelectAll(window);
                SendCharacter(window, '3');
                SendKey(window, KeyCode.Return);
                yield return null;

                serialized.Update();
                first = serialized.FindProperty("draft")
                    .FindPropertyRelative("ai")
                    .FindPropertyRelative("rules")
                    .GetArrayElementAtIndex(0);
                Assert.AreEqual(3,
                    first.FindPropertyRelative("condition")
                        .FindPropertyRelative("healthValue").intValue,
                    "특정 HP 입력값이 실제 규칙에 반영되지 않았습니다.");
                Assert.AreEqual("HP 도달", first.FindPropertyRelative("label").stringValue,
                    "기존 '파괴될 때' 명칭이 HP 도달 명칭으로 바뀌지 않았습니다.");

                serialized.FindProperty("showRules").boolValue = false;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastMakeButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastMakeButtonRectForTests.center);
                yield return null;
                yield return null;

                ObjectDefinitionSO generated = window.CurrentDefinitionForTests;
                Assert.IsNotNull(generated,
                    "HP 도달 규칙을 넣은 뒤 Make 실제 클릭으로 Definition이 생성되지 않았습니다.");
                Assert.AreEqual(ObjectAICondition.HealthReached,
                    generated.Data.ai.rules[0].when);
                Assert.AreEqual(3, generated.Data.ai.rules[0].condition.healthValue);
                definitionPath = AssetDatabase.GetAssetPath(generated);
                prefabPath = AssetDatabase.GetAssetPath(generated.GeneratedPrefab);
                animatorControllerPath = AssetDatabase.GetAssetPath(
                    generated.Data.animatorController);
                string yaml = File.ReadAllText(Path.GetFullPath(definitionPath));
                StringAssert.Contains("when: 18", yaml,
                    "기존 enum 직렬화 번호를 보존하지 못했습니다.");
                StringAssert.Contains("healthValue: 3", yaml);

                window.Close();
                window = null;
                yield return null;
                window = OpenControls(generated.GeneratedPrefab);
                yield return null;
                Assert.AreSame(generated, window.CurrentDefinitionForTests);
                Assert.AreEqual(3,
                    window.CurrentDefinitionForTests.Data.ai.rules[0].condition.healthValue,
                    "창을 닫고 Prefab으로 다시 열자 특정 HP 설정이 사라졌습니다.");
            }
            finally
            {
                if (window != null)
                    window.Close();
                Selection.activeObject = null;
                if (!string.IsNullOrEmpty(prefabPath))
                    AssetDatabase.DeleteAsset(prefabPath);
                if (!string.IsNullOrEmpty(definitionPath))
                    AssetDatabase.DeleteAsset(definitionPath);
                if (!string.IsNullOrEmpty(animatorControllerPath))
                    AssetDatabase.DeleteAsset(animatorControllerPath);
            }
        }

        [UnityTest]
        public IEnumerator PlayerTargetAndAddAttackButtonsChangeActualDraft()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("EditorWindow 입력 검증은 그래픽 장치가 있는 Editor에서 실행합니다.");

            ObjectMakerWindow window = null;
            string definitionPath = null;
            string prefabPath = null;
            string animatorControllerPath = null;
            try
            {
                window = OpenControls();
                window.position = new Rect(160f, 160f, 900f, 820f);
                var serialized = new SerializedObject(window);
                serialized.FindProperty("showCore").boolValue = false;
                serialized.FindProperty("showPlayerControls").boolValue = true;
                serialized.FindProperty("showPlayerAttacks").boolValue = false;
                serialized.FindProperty("showHit").boolValue = false;
                serialized.FindProperty("showDestruction").boolValue = false;
                serialized.FindProperty("showSceneSpawns").boolValue = false;
                serialized.FindProperty("draft")
                    .FindPropertyRelative("player")
                    .FindPropertyRelative("attacks").arraySize = 0;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastPlayerTargetButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastPlayerTargetButtonRectForTests.center);
                yield return null;

                serialized.Update();
                Assert.AreEqual(
                    (int)ObjectKind.Player,
                    serialized.FindProperty("draft")
                        .FindPropertyRelative("kind").enumValueIndex,
                    "실제 Player 버튼 클릭이 제작 대상에 반영되지 않았습니다.");

                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastRunKeyRectForTests.width, 0f,
                    "Player 설정 화면에 달리기 키 드롭다운이 없습니다.");
                Assert.Greater(ObjectMakerWindow.LastRunSpeedRectForTests.width, 0f,
                    "Player 설정 화면에 달리기 속도 칸이 없습니다.");
                serialized.Update();
                SerializedProperty playerSettings = serialized.FindProperty("draft")
                    .FindPropertyRelative("player");
                Assert.AreEqual((int)Key.LeftShift,
                    playerSettings.FindPropertyRelative("runKey").intValue);

                Click(window, ObjectMakerWindow.LastRunSpeedRectForTests.center);
                yield return null;
                SendSelectAll(window);
                SendCharacter(window, '2');
                SendCharacter(window, '.');
                SendCharacter(window, '2');
                SendCharacter(window, '5');
                SendKey(window, KeyCode.Return);
                yield return null;
                serialized.Update();
                Assert.AreEqual(2.25f,
                    serialized.FindProperty("draft")
                        .FindPropertyRelative("player")
                        .FindPropertyRelative("runSpeedMultiplier").floatValue,
                    0.001f,
                    "달리기 속도 칸이 실제 키 입력을 저장하지 못했습니다.");

                serialized.FindProperty("showPlayerControls").boolValue = false;
                serialized.FindProperty("showPlayerAttacks").boolValue = true;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastAddPlayerAttackButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastAddPlayerAttackButtonRectForTests.center);
                yield return null;

                serialized.Update();
                SerializedProperty attacks = serialized.FindProperty("draft")
                    .FindPropertyRelative("player")
                    .FindPropertyRelative("attacks");
                Assert.AreEqual(1, attacks.arraySize,
                    "실제 '+ 공격 추가' 클릭으로 공격 카드가 생성되지 않았습니다.");
                Assert.AreEqual(1,
                    attacks.GetArrayElementAtIndex(0)
                        .FindPropertyRelative("comboSteps").intValue);

                serialized.FindProperty("showPlayerAttacks").boolValue = false;
                serialized.FindProperty("scrollPosition").vector2Value = Vector2.zero;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                window.Repaint();
                yield return null;
                yield return null;
                Assert.Greater(ObjectMakerWindow.LastMakeButtonRectForTests.width, 0f);
                Click(window, ObjectMakerWindow.LastMakeButtonRectForTests.center);
                yield return null;
                yield return null;

                ObjectDefinitionSO generated = window.CurrentDefinitionForTests;
                Assert.IsNotNull(generated,
                    "Player Make 실제 클릭으로 Definition이 생성되지 않았습니다.");
                Assert.AreEqual(Key.LeftShift, generated.Data.player.runKey);
                Assert.AreEqual(2.25f, generated.Data.player.runSpeedMultiplier, 0.001f);
                Assert.IsNotNull(FindState(
                    (AnimatorController)generated.Data.animatorController,
                    ObjectCommonAnimator.Walk));
                Assert.IsNotNull(FindState(
                    (AnimatorController)generated.Data.animatorController,
                    ObjectCommonAnimator.Run));

                definitionPath = AssetDatabase.GetAssetPath(generated);
                prefabPath = AssetDatabase.GetAssetPath(generated.GeneratedPrefab);
                animatorControllerPath = AssetDatabase.GetAssetPath(
                    generated.Data.animatorController);
                string yaml = File.ReadAllText(Path.GetFullPath(definitionPath));
                StringAssert.Contains("runKey:", yaml);
                StringAssert.Contains("runSpeedMultiplier: 2.25", yaml);

                window.Close();
                window = null;
                yield return null;
                window = OpenControls(generated.GeneratedPrefab);
                yield return null;
                Assert.AreSame(generated, window.CurrentDefinitionForTests);
                Assert.AreEqual(Key.LeftShift,
                    window.CurrentDefinitionForTests.Data.player.runKey);
                Assert.AreEqual(2.25f,
                    window.CurrentDefinitionForTests.Data.player.runSpeedMultiplier,
                    0.001f,
                    "창을 닫고 Prefab으로 다시 열자 달리기 설정이 사라졌습니다.");
            }
            finally
            {
                if (window != null)
                    window.Close();
                Selection.activeObject = null;
                if (!string.IsNullOrEmpty(prefabPath))
                    AssetDatabase.DeleteAsset(prefabPath);
                if (!string.IsNullOrEmpty(definitionPath))
                    AssetDatabase.DeleteAsset(definitionPath);
                if (!string.IsNullOrEmpty(animatorControllerPath))
                    AssetDatabase.DeleteAsset(animatorControllerPath);
            }
        }

        private static void Click(EditorWindow window, Vector2 position)
        {
            window.SendEvent(new Event
            {
                type = EventType.MouseDown,
                button = 0,
                mousePosition = position
            });
            window.SendEvent(new Event
            {
                type = EventType.MouseUp,
                button = 0,
                mousePosition = position
            });
        }

        private static AnimatorState FindState(AnimatorController controller, string name)
        {
            ChildAnimatorState[] states = controller.layers[0].stateMachine.states;
            for (int i = 0; i < states.Length; i++)
            {
                AnimatorState state = states[i].state;
                if (state != null && string.Equals(state.name, name, StringComparison.Ordinal))
                    return state;
            }
            return null;
        }

        private static bool HasParameter(
            AnimatorController controller,
            string name,
            AnimatorControllerParameterType type)
        {
            AnimatorControllerParameter[] parameters = controller.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == type &&
                    string.Equals(parameters[i].name, name, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static void AssertAllMotionBindingsExist(
            ObjectDefinitionSO definition,
            AnimatorController controller)
        {
            Assert.IsNotNull(definition.Data.motions);
            for (int i = 0; i < definition.Data.motions.Count; i++)
            {
                ObjectMotionBinding binding = definition.Data.motions[i];
                if (binding == null || string.IsNullOrWhiteSpace(binding.animatorState))
                    continue;
                Assert.IsNotNull(FindState(controller, binding.animatorState),
                    binding.condition + " Motion 변수가 없는 Animator State를 내보냈습니다: " +
                    binding.animatorState);
            }
        }

        private static bool HasTransitionTo(AnimatorState source, AnimatorState destination)
        {
            AnimatorStateTransition[] transitions = source.transitions;
            for (int i = 0; i < transitions.Length; i++)
            {
                if (transitions[i] != null && transitions[i].destinationState == destination)
                    return true;
            }
            return false;
        }

        private static bool HasNamedTransition(AnimatorState source, string transitionName)
        {
            AnimatorStateTransition[] transitions = source.transitions;
            for (int i = 0; i < transitions.Length; i++)
            {
                if (transitions[i] != null && string.Equals(
                        transitions[i].name,
                        transitionName,
                        StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool HasAnyStateTransitionTo(
            AnimatorController controller,
            AnimatorState destination)
        {
            AnimatorStateTransition[] transitions =
                controller.layers[0].stateMachine.anyStateTransitions;
            for (int i = 0; i < transitions.Length; i++)
            {
                if (transitions[i] != null && transitions[i].destinationState == destination)
                    return true;
            }
            return false;
        }

        private static void SendKey(EditorWindow window, KeyCode keyCode)
        {
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = keyCode });
            window.SendEvent(new Event { type = EventType.KeyUp, keyCode = keyCode });
        }

        private static void SendCharacter(EditorWindow window, char character)
        {
            window.SendEvent(new Event
            {
                type = EventType.KeyDown,
                character = character,
                keyCode = KeyCode.None
            });
            window.SendEvent(new Event
            {
                type = EventType.KeyUp,
                character = character,
                keyCode = KeyCode.None
            });
        }

        private static void SendSelectAll(EditorWindow window)
        {
            window.SendEvent(new Event
            {
                type = EventType.KeyDown,
                keyCode = KeyCode.A,
                control = true
            });
            window.SendEvent(new Event
            {
                type = EventType.KeyUp,
                keyCode = KeyCode.A,
                control = true
            });
        }
    }
}
