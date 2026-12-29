using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    public readonly struct ObjectMakerBuildResult
    {
        public readonly ObjectDefinitionSO Definition;
        public readonly GameObject Prefab;
        public readonly AnimatorController AnimatorController;
        public readonly string DefinitionPath;
        public readonly string PrefabPath;
        public readonly string AnimatorControllerPath;

        public ObjectMakerBuildResult(
            ObjectDefinitionSO definition,
            GameObject prefab,
            AnimatorController animatorController,
            string definitionPath,
            string prefabPath,
            string animatorControllerPath)
        {
            Definition = definition;
            Prefab = prefab;
            AnimatorController = animatorController;
            DefinitionPath = definitionPath;
            PrefabPath = prefabPath;
            AnimatorControllerPath = animatorControllerPath;
        }
    }

    public static class ObjectMakerPrefabBuilder
    {
        private const string GeneratedAnimatorLabel = "AllinOneGeneratedAnimator";
        private const string AnimatorOwnerPrefix = "AllinOnePrefab_";

        /// <summary>Creates or updates one prefab. Settings are serialized on its actor component.</summary>
        public static ObjectMakerBuildResult MakePrefab(ObjectDefinitionData source, GameObject existingPrefab = null, EnemyActor2D.SpecialAttackSettings specialAttack = null, EnemyActor2D.InflictedAilment ailment = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.kind != ObjectKind.Player && source.kind != ObjectKind.Monster)
                throw new InvalidOperationException("Player 또는 Enemy 프리팹만 만들 수 있습니다.");
            string blocker = ObjectPrefabCatalog.ApplyPrefabBlocker(existingPrefab);
            if (!string.IsNullOrEmpty(blocker)) throw new InvalidOperationException(blocker);
            return SavePrefab(source, existingPrefab, specialAttack, ailment);
        }

        /// <summary>Explicit migration entry point; normal editor import never converts other prefabs.</summary>
        public static ObjectMakerBuildResult UpgradePrefab(GameObject existingPrefab)
        {
            if (!existingPrefab || !EditorUtility.IsPersistent(existingPrefab))
                throw new ArgumentException("저장된 프리팹이 필요합니다.", nameof(existingPrefab));
            var actor = existingPrefab.GetComponent<ObjectActor2D>();
            if (!actor || actor.Data == null)
                throw new InvalidOperationException("기존 ObjectActor2D 설정이 없는 프리팹입니다.");
            return SavePrefab(actor.Data, existingPrefab);
        }

        private static ObjectMakerBuildResult SavePrefab(ObjectDefinitionData source, GameObject existingPrefab, EnemyActor2D.SpecialAttackSettings specialAttack = null, EnemyActor2D.InflictedAilment ailment = null)
        {
            var data = source.Clone(); CopyLegacyVisualSettings(data); data.Sanitize();
            string folder = ObjectMakerPaths.EnsurePrefabFolder(data.kind);
            string safeName = ObjectMakerPaths.SafeFileName(data.displayName);
            string path = existingPrefab ? AssetDatabase.GetAssetPath(existingPrefab) :
                AssetDatabase.GenerateUniqueAssetPath(folder + "/" + safeName + ".prefab");
            bool created = !existingPrefab;
            GameObject root = null;
            string createdControllerPath = null;
            try
            {
                root = created ? new GameObject(data.displayName) : PrefabUtility.LoadPrefabContents(path);
                if (!root) throw new InvalidOperationException("프리팹을 열 수 없습니다: " + path);
                if (data.animatorController == null)
                {
                    createdControllerPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + safeName + ".controller");
                    var generated = AnimatorController.CreateAnimatorControllerAtPath(createdControllerPath);
                    data.UseCommonAnimatorLayout();
                    EnsureCommonAnimatorLayout(generated, data);
                    data.animatorController = generated;
                    AssetDatabase.SetLabels(generated, new[] { GeneratedAnimatorLabel });
                }
                else if (data.animatorController is AnimatorController editable &&
                    AssetDatabase.GetLabels(editable).Contains(GeneratedAnimatorLabel))
                {
                    string owner = AnimatorOwnerPrefix + AssetDatabase.AssetPathToGUID(path);
                    if (!AssetDatabase.GetLabels(editable).Contains(owner))
                    {
                        createdControllerPath = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + safeName + ".controller");
                        if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(editable), createdControllerPath))
                            throw new InvalidOperationException("프리팹 전용 Animator 복제에 실패했습니다.");
                        editable = AssetDatabase.LoadAssetAtPath<AnimatorController>(createdControllerPath);
                        data.animatorController = editable;
                    }
                    data.UseCommonAnimatorLayout();
                    EnsureCommonAnimatorLayout(editable, data);
                }
                ConfigurePrefabRoot(root, data);
                if (root.TryGetComponent<EnemyActor2D>(out var enemy))
                { if (specialAttack != null) enemy.specialAttack = specialAttack.Clone(); if (ailment != null) enemy.ailment = ailment.Clone(); }
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
                if (!prefab) throw new InvalidOperationException("프리팹을 저장할 수 없습니다: " + path);
                if (data.animatorController && AssetDatabase.GetLabels(data.animatorController).Contains(GeneratedAnimatorLabel))
                {
                    var labels = AssetDatabase.GetLabels(data.animatorController).Where(label => !label.StartsWith(AnimatorOwnerPrefix, StringComparison.Ordinal)).ToList();
                    labels.Add(AnimatorOwnerPrefix + AssetDatabase.AssetPathToGUID(path));
                    AssetDatabase.SetLabels(data.animatorController, labels.ToArray());
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                return new ObjectMakerBuildResult(null, prefab, data.animatorController as AnimatorController,
                    string.Empty, path, AssetDatabase.GetAssetPath(data.animatorController));
            }
            catch
            {
                if (created && AssetDatabase.LoadAssetAtPath<GameObject>(path)) AssetDatabase.DeleteAsset(path);
                if (createdControllerPath != null) AssetDatabase.DeleteAsset(createdControllerPath);
                throw;
            }
            finally
            {
                if (root)
                {
                    if (created) UnityEngine.Object.DestroyImmediate(root);
                    else PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        public static void CopyLegacyVisualSettings(ObjectDefinitionData data)
        {
            if (data?.player?.attacks == null) return;
            foreach (var attack in data.player.attacks)
            {
                if (attack == null || attack.visualFrames != null && attack.visualFrames.Length > 0 || !attack.effectPrefab) continue;
                var old = attack.effectPrefab.GetComponentInChildren<ObjectSkillVisual2D>(true);
                if (!old || old.frames == null || old.frames.Length == 0) continue;
                attack.visualFrames = (Sprite[])old.frames.Clone();
                attack.visualFramesPerSecond = Mathf.Max(1, old.framesPerSecond);
            }
        }

        private static void ConfigurePrefabRoot(GameObject root, ObjectDefinitionData data)
        {
            root.name = data.displayName;
            var previous = root.GetComponent<ObjectActor2D>();
            var renderer = FindPrimarySpriteRenderer(root, previous);
            var body = root.GetComponent<Rigidbody2D>();
            if (!body) body = root.AddComponent<Rigidbody2D>();
            var collider = root.GetComponent<Collider2D>();
            bool createdCollider = !collider;
            if (!collider) collider = root.AddComponent<CapsuleCollider2D>();
            body.bodyType = RigidbodyType2D.Dynamic;
            body.gravityScale = data.kind == ObjectKind.Player ? data.player.gravityScale : data.movement.groundWalker ? 1 : 0;
            body.freezeRotation = true;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            if (!renderer)
            {
                var visual = root.transform.Find("Visual");
                if (!visual) { visual = new GameObject("Visual").transform; visual.SetParent(root.transform, false); }
                renderer = visual.GetComponent<SpriteRenderer>();
                if (!renderer) renderer = visual.gameObject.AddComponent<SpriteRenderer>();
            }
            if (data.previewSprite) renderer.sprite = data.previewSprite;
            var animator = renderer.GetComponent<Animator>();
            if (!animator) animator = renderer.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = data.animatorController; animator.applyRootMotion = false;
            Vector2 size = renderer.sprite ? (Vector2)renderer.sprite.bounds.size : new Vector2(1, 1.8f);
            if (createdCollider && collider is CapsuleCollider2D capsule)
            { capsule.direction = CapsuleDirection2D.Vertical; capsule.size = size; }
            var probe = root.transform.Find("GroundProbe");
            if (!probe)
            { probe = new GameObject("GroundProbe").transform; probe.SetParent(root.transform, false); probe.localPosition = new Vector3(0, -size.y * .5f, 0); }
            // Old behaviour components are explicitly removed during migration. Native physics/rendering stay.
            foreach (var legacy in root.GetComponents<MonoBehaviour>())
                if (legacy is ObjectPlayerController2D || legacy is ObjectMonsterBrain2D ||
                    legacy is ObjectAudioController2D || legacy is ObjectFxController2D)
                    UnityEngine.Object.DestroyImmediate(legacy);
            bool correct = data.kind == ObjectKind.Player ? previous is PlayerActor2D : previous is EnemyActor2D;
            if (previous && !correct) UnityEngine.Object.DestroyImmediate(previous);
            var actor = root.GetComponent<ObjectActor2D>();
            if (!actor) actor = data.kind == ObjectKind.Player ? (ObjectActor2D)root.AddComponent<PlayerActor2D>() : root.AddComponent<EnemyActor2D>();
            actor.Configure(null, body, collider, renderer.transform, renderer, animator);
            actor.SetPrefabData(data);
            if (actor is PlayerActor2D player) player.ConfigureControls(probe);
            if (actor is EnemyActor2D enemy) enemy.ConfigureControls(probe);
        }

        public static ObjectMakerBuildResult Make(
            ObjectDefinitionData source,
            ObjectDefinitionSO existingDefinition = null)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            // A typed SO can be referenced directly by campaign assets. Changing its script
            // would break those references, and FixedKind would silently undo a kind change
            // after the animator had already been rewritten for the opposite role.
            if (existingDefinition is PlayerSO or EnemySO && existingDefinition.Data.kind != source.kind)
                throw new InvalidOperationException("PlayerSO와 EnemySO의 종류는 고정되어 있습니다. 다른 종류는 새로 만들어 주세요.");
            string applyBlocker = ObjectPrefabCatalog.ApplyBlocker(existingDefinition);
            if (!string.IsNullOrEmpty(applyBlocker)) throw new InvalidOperationException(applyBlocker);
            ObjectMakerPaths.EnsureStructure();
            ObjectMakerPaths.EnsureGeneratedStructure();
            ObjectDefinitionData data = source.Clone();
            data.Sanitize();
            data.previewSprite = null;
            data.UseCommonAnimatorLayout();

            bool createdDefinition = existingDefinition == null;
            ObjectDefinitionData previousDefinitionData = existingDefinition != null
                ? existingDefinition.Data.Clone()
                : null;
            string safeName = ObjectMakerPaths.SafeFileName(data.displayName);
            bool createdAnimatorController;
            string animatorControllerPath;
            AnimatorController animatorController = ResolveAnimatorController(
                existingDefinition,
                safeName,
                out animatorControllerPath,
                out createdAnimatorController);
            EnsureCommonAnimatorLayout(animatorController, data);
            data.animatorController = animatorController;

            string definitionPath;
            ObjectDefinitionSO definition = existingDefinition;
            if (createdDefinition)
            {
                definitionPath = AssetDatabase.GenerateUniqueAssetPath(
                    ObjectMakerPaths.GeneratedDefinitions + "/" + safeName + ".asset");
                // This legacy builder supports changing the role on the same definition,
                // prefab and controller. The single-component MakePrefab path has no SO.
                definition = ScriptableObject.CreateInstance<ObjectDefinitionSO>();
                definition.ReplaceData(data);
                AssetDatabase.CreateAsset(definition, definitionPath);
            }
            else
            {
                definitionPath = AssetDatabase.GetAssetPath(definition);
                if (string.IsNullOrEmpty(definitionPath))
                    throw new InvalidOperationException("선택한 ObjectDefinitionSO가 프로젝트 에셋이 아닙니다.");
                Undo.RecordObject(definition, "Update Object Definition");
                definition.ReplaceData(data);
                EditorUtility.SetDirty(definition);
            }

            string prefabPath = definition.GeneratedPrefab != null
                ? AssetDatabase.GetAssetPath(definition.GeneratedPrefab)
                : string.Empty;
            bool createdPrefab = string.IsNullOrEmpty(prefabPath);
            if (string.IsNullOrEmpty(prefabPath))
            {
                prefabPath = AssetDatabase.GenerateUniqueAssetPath(
                    (data.kind == ObjectKind.Player
                        ? ObjectMakerPaths.GeneratedPlayerPrefabs
                        : ObjectMakerPaths.GeneratedEnemyPrefabs) + "/" + safeName + ".prefab");
            }

            GameObject root = null;
            bool loadedPrefabContents = false;
            try
            {
                if (createdPrefab)
                {
                    root = new GameObject(data.displayName);
                }
                else
                {
                    root = PrefabUtility.LoadPrefabContents(prefabPath);
                    loadedPrefabContents = true;
                }

                if (root == null)
                    throw new InvalidOperationException(
                        "2DObjectMaker 프리팹을 수정용으로 열지 못했습니다: " + prefabPath);

                ConfigureRoot(root, definition);
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                if (prefab == null)
                    throw new InvalidOperationException("2DObjectMaker 프리팹 저장에 실패했습니다: " + prefabPath);

                definition.SetGeneratedPrefab(prefab);
                EditorUtility.SetDirty(definition);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(definitionPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(animatorControllerPath, ImportAssetOptions.ForceUpdate);
                return new ObjectMakerBuildResult(
                    definition,
                    prefab,
                    animatorController,
                    definitionPath,
                    prefabPath,
                    animatorControllerPath);
            }
            catch
            {
                if (!createdDefinition && previousDefinitionData != null && definition != null)
                {
                    definition.ReplaceData(previousDefinitionData);
                    EditorUtility.SetDirty(definition);
                }
                if (createdPrefab && !string.IsNullOrEmpty(prefabPath))
                    AssetDatabase.DeleteAsset(prefabPath);
                if (createdDefinition && !string.IsNullOrEmpty(definitionPath))
                    AssetDatabase.DeleteAsset(definitionPath);
                if (createdAnimatorController && !string.IsNullOrEmpty(animatorControllerPath))
                    AssetDatabase.DeleteAsset(animatorControllerPath);
                throw;
            }
            finally
            {
                if (root != null)
                {
                    if (loadedPrefabContents)
                        PrefabUtility.UnloadPrefabContents(root);
                    else
                        UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static AnimatorController ResolveAnimatorController(
            ObjectDefinitionSO existingDefinition,
            string safeName,
            out string controllerPath,
            out bool created)
        {
            AnimatorController controller = existingDefinition != null
                ? existingDefinition.Data.animatorController as AnimatorController
                : null;
            controllerPath = controller != null
                ? AssetDatabase.GetAssetPath(controller)
                : string.Empty;

            if (controller == null ||
                string.IsNullOrEmpty(controllerPath) ||
                !(controllerPath.Replace('\\', '/').StartsWith(
                    ObjectMakerPaths.GeneratedAnimators + "/",
                    StringComparison.Ordinal) ||
                  controllerPath.Replace('\\', '/').StartsWith(
                    "Assets/2DObjectMaker/",
                    StringComparison.Ordinal)))
            {
                controllerPath = AssetDatabase.GenerateUniqueAssetPath(
                    ObjectMakerPaths.GeneratedAnimators + "/" + safeName + ".controller");
                controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                if (controller == null)
                    throw new InvalidOperationException(
                        "2DObjectMaker 공용 Animator 생성에 실패했습니다: " + controllerPath);
                created = true;
                return controller;
            }

            created = false;
            return controller;
        }

        private static void EnsureCommonAnimatorLayout(
            AnimatorController controller,
            ObjectDefinitionData data)
        {
            if (controller.layers == null || controller.layers.Length == 0)
                controller.AddLayer("Base Layer");

            StateMotions preservedMotions = CaptureStateMotions(
                controller.layers[0].stateMachine);
            // Additional layers are authored by the user and are never regenerated.

            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
            ClearGeneratedGraph(controller, stateMachine);
            EnsureParameter(controller, ObjectAnimatorGraph2D.HitParameter,
                AnimatorControllerParameterType.Trigger);
            EnsureParameter(controller, ObjectAnimatorGraph2D.DeadParameter,
                AnimatorControllerParameterType.Trigger);

            AnimatorState idle = AddState(
                stateMachine,
                ObjectCommonAnimator.Idle,
                new Vector3(220f, 40f),
                preservedMotions);
            AnimatorState hit = AddState(
                stateMachine,
                ObjectCommonAnimator.Hit,
                new Vector3(440f, 140f),
                preservedMotions);
            AnimatorState dead = AddState(
                stateMachine,
                ObjectCommonAnimator.Dead,
                new Vector3(440f, 240f),
                preservedMotions);
            if (stateMachine.defaultState == null || IsGeneratedState(stateMachine.defaultState.name)) stateMachine.defaultState = idle;
            AddAnyTriggerTransition(
                stateMachine,
                dead,
                ObjectAnimatorGraph2D.DeadParameter,
                "Auto_Any_Dead");
            AddAnyTriggerTransition(
                stateMachine,
                hit,
                ObjectAnimatorGraph2D.HitParameter,
                "Auto_Any_Hit");
            AddExitTransition(
                hit,
                idle,
                "Auto_Hit_Idle");

            if (data.kind == ObjectKind.Player)
                BuildPlayerAnimatorLayout(
                    controller,
                    stateMachine,
                    idle,
                    data,
                    preservedMotions);
            else if (data.kind == ObjectKind.Monster)
                BuildEnemyAnimatorLayout(
                    controller,
                    stateMachine,
                    idle,
                    data.ai,
                    preservedMotions);

            RemoveUnusedGeneratedStates(controller, stateMachine, preservedMotions.Used);
            EditorUtility.SetDirty(stateMachine);
            EditorUtility.SetDirty(controller);
        }

        private static void BuildPlayerAnimatorLayout(
            AnimatorController controller,
            AnimatorStateMachine stateMachine,
            AnimatorState idle,
            ObjectDefinitionData data,
            StateMotions preservedMotions)
        {
            ObjectPlayerSettings settings = data.player;
            if (settings == null)
                return;

            bool hasMoveKey = data.core.moveSpeed > 0f &&
                              (settings.moveLeftKey != UnityEngine.InputSystem.Key.None ||
                               settings.moveRightKey != UnityEngine.InputSystem.Key.None);
            if (hasMoveKey)
            {
                EnsureParameter(controller, ObjectAnimatorGraph2D.SpeedParameter,
                    AnimatorControllerParameterType.Float);
                bool hasRunKey = settings.runKey != UnityEngine.InputSystem.Key.None;
                if (hasRunKey)
                {
                    EnsureParameter(controller, ObjectAnimatorGraph2D.RunningParameter,
                        AnimatorControllerParameterType.Bool);
                }

                AnimatorState walk = AddState(
                    stateMachine,
                    ObjectCommonAnimator.Walk,
                    new Vector3(220f, 140f),
                    preservedMotions,
                    ObjectCommonAnimator.Run);

                AnimatorStateTransition idleToWalk = AddTransition(
                    idle, walk, "Auto_Idle_Walk");
                idleToWalk.AddCondition(AnimatorConditionMode.Greater, 0.01f,
                    ObjectAnimatorGraph2D.SpeedParameter);
                if (hasRunKey)
                {
                    idleToWalk.AddCondition(AnimatorConditionMode.IfNot, 0f,
                        ObjectAnimatorGraph2D.RunningParameter);
                }
                AddFloatTransition(walk, idle, ObjectAnimatorGraph2D.SpeedParameter,
                    AnimatorConditionMode.Less, 0.01f, "Auto_Walk_Idle");

                if (hasRunKey)
                {
                    AnimatorState run = AddState(
                        stateMachine,
                        ObjectCommonAnimator.Run,
                        new Vector3(220f, 240f),
                        preservedMotions,
                        ObjectCommonAnimator.Walk);
                    AnimatorStateTransition idleToRun = AddTransition(
                        idle, run, "Auto_Idle_Run");
                    idleToRun.AddCondition(AnimatorConditionMode.Greater, 0.01f,
                        ObjectAnimatorGraph2D.SpeedParameter);
                    idleToRun.AddCondition(AnimatorConditionMode.If, 0f,
                        ObjectAnimatorGraph2D.RunningParameter);
                    AddFloatTransition(run, idle, ObjectAnimatorGraph2D.SpeedParameter,
                        AnimatorConditionMode.Less, 0.01f, "Auto_Run_Idle");
                    AddBoolTransition(walk, run, ObjectAnimatorGraph2D.RunningParameter,
                        true, "Auto_Walk_Run");
                    AddBoolTransition(run, walk, ObjectAnimatorGraph2D.RunningParameter,
                        false, "Auto_Run_Walk");
                }
            }

            bool hasJumpKey = settings.jumpKey != UnityEngine.InputSystem.Key.None &&
                              settings.jumpForce > 0f;
            if (hasJumpKey)
            {
                EnsureParameter(controller, ObjectAnimatorGraph2D.GroundedParameter,
                    AnimatorControllerParameterType.Bool);
                EnsureParameter(controller, ObjectAnimatorGraph2D.JumpParameter,
                    AnimatorControllerParameterType.Trigger);
                AnimatorState jump = AddState(
                    stateMachine,
                    ObjectCommonAnimator.Jump,
                    new Vector3(440f, 40f),
                    preservedMotions);
                AddAnyTriggerTransition(stateMachine, jump,
                    ObjectAnimatorGraph2D.JumpParameter, "Auto_Any_Jump");
                AddBoolTransition(jump, idle, ObjectAnimatorGraph2D.GroundedParameter,
                    true, "Auto_Jump_Idle");
            }

            bool hasMappedAttack = false;
            if (settings.attacks != null)
            {
                for (int i = 0; i < settings.attacks.Count; i++)
                {
                    ObjectPlayerAttack attack = settings.attacks[i];
                    if (attack != null && attack.key != UnityEngine.InputSystem.Key.None)
                    {
                        hasMappedAttack = true;
                        break;
                    }
                }
            }

            if (!hasMappedAttack)
                return;

            EnsureParameter(controller, ObjectAnimatorGraph2D.AttackingParameter,
                AnimatorControllerParameterType.Bool);
            EnsureParameter(controller, ObjectAnimatorGraph2D.PlayerAttackParameter,
                AnimatorControllerParameterType.Int);
            EnsureParameter(controller, ObjectAnimatorGraph2D.PlayerComboParameter,
                AnimatorControllerParameterType.Int);

            for (int attackIndex = 0; attackIndex < settings.attacks.Count; attackIndex++)
            {
                ObjectPlayerAttack attack = settings.attacks[attackIndex];
                if (attack == null || attack.key == UnityEngine.InputSystem.Key.None)
                    continue;

                AnimatorState previous = null;
                for (int comboIndex = 0; comboIndex < attack.comboSteps; comboIndex++)
                {
                    string stateName = ObjectAnimatorGraph2D.PlayerAttackState(
                        attackIndex, comboIndex);
                    AnimatorState state = AddState(
                        stateMachine,
                        stateName,
                        new Vector3(700f + comboIndex * 230f, 40f + attackIndex * 150f),
                        preservedMotions,
                        comboIndex == 0 ? ObjectCommonAnimator.Attack : null);
                    state.speed = attack.animationSpeed;

                    if (comboIndex == 0)
                    {
                        AnimatorStateTransition entry = AddAnyTransition(
                            stateMachine,
                            state,
                            "Auto_Any_" + stateName);
                        entry.AddCondition(AnimatorConditionMode.If, 0f,
                            ObjectAnimatorGraph2D.AttackingParameter);
                        entry.AddCondition(AnimatorConditionMode.Equals, attackIndex + 1,
                            ObjectAnimatorGraph2D.PlayerAttackParameter);
                        entry.AddCondition(AnimatorConditionMode.Equals, 1,
                            ObjectAnimatorGraph2D.PlayerComboParameter);
                    }
                    else
                    {
                        AnimatorStateTransition combo = AddTransition(
                            previous,
                            state,
                            "Auto_Combo_" + stateName);
                        combo.AddCondition(AnimatorConditionMode.If, 0f,
                            ObjectAnimatorGraph2D.AttackingParameter);
                        combo.AddCondition(AnimatorConditionMode.Equals, attackIndex + 1,
                            ObjectAnimatorGraph2D.PlayerAttackParameter);
                        combo.AddCondition(AnimatorConditionMode.Equals, comboIndex + 1,
                            ObjectAnimatorGraph2D.PlayerComboParameter);
                    }
                    AddBoolTransition(state, idle,
                        ObjectAnimatorGraph2D.AttackingParameter,
                        false,
                        "Auto_" + stateName + "_Idle");
                    previous = state;
                }
            }
        }

        private static void BuildEnemyAnimatorLayout(
            AnimatorController controller,
            AnimatorStateMachine stateMachine,
            AnimatorState idle,
            ObjectAIProgram program,
            StateMotions preservedMotions)
        {
            if (program == null || program.rules == null)
                return;

            bool hasRuleState = false;
            bool hasAttackRule = false;
            bool hasMovementRule = false;
            for (int i = 0; i < program.rules.Count; i++)
            {
                ObjectAIRule rule = program.rules[i];
                if (rule == null || !rule.enabled || rule.action == ObjectAIAction.None)
                    continue;
                hasRuleState = true;
                hasAttackRule |= ObjectBehaviorCatalog.IsAttackAction(rule.action);
                hasMovementRule |= ObjectBehaviorCatalog.IsMovementAction(rule.action);
            }

            if (!hasRuleState)
                return;
            EnsureParameter(controller, ObjectAnimatorGraph2D.EnemyRuleParameter,
                AnimatorControllerParameterType.Int);
            if (hasAttackRule)
            {
                EnsureParameter(controller, ObjectAnimatorGraph2D.EnemyAttackPhaseParameter,
                    AnimatorControllerParameterType.Int);
            }
            if (hasMovementRule)
            {
                EnsureParameter(controller, ObjectAnimatorGraph2D.SpeedParameter,
                    AnimatorControllerParameterType.Float);
            }

            for (int ruleIndex = 0; ruleIndex < program.rules.Count; ruleIndex++)
            {
                ObjectAIRule rule = program.rules[ruleIndex];
                if (rule == null || !rule.enabled || rule.action == ObjectAIAction.None)
                    continue;

                if (ObjectBehaviorCatalog.IsAttackAction(rule.action))
                {
                    AnimatorState prepare = AddState(
                        stateMachine,
                        ObjectAnimatorGraph2D.EnemyRuleAttackState(
                            ruleIndex, rule.action, ObjectMotionCondition.AttackPrepare),
                        new Vector3(700f, 40f + ruleIndex * 150f),
                        preservedMotions,
                        ObjectCommonAnimator.Attack);
                    AnimatorState active = AddState(
                        stateMachine,
                        ObjectAnimatorGraph2D.EnemyRuleAttackState(
                            ruleIndex, rule.action, ObjectMotionCondition.Attack),
                        new Vector3(930f, 40f + ruleIndex * 150f),
                        preservedMotions,
                        ObjectCommonAnimator.Attack);
                    AnimatorState recover = AddState(
                        stateMachine,
                        ObjectAnimatorGraph2D.EnemyRuleAttackState(
                            ruleIndex, rule.action, ObjectMotionCondition.AttackRecover),
                        new Vector3(1160f, 40f + ruleIndex * 150f),
                        preservedMotions,
                        ObjectCommonAnimator.Attack);

                    AnimatorStateTransition entry = AddAnyTransition(
                        stateMachine,
                        prepare,
                        "Auto_Any_Enemy_Rule_" + ruleIndex);
                    entry.AddCondition(AnimatorConditionMode.Equals, ruleIndex + 1,
                        ObjectAnimatorGraph2D.EnemyRuleParameter);
                    entry.AddCondition(AnimatorConditionMode.Equals,
                        (int)ObjectEnemyAnimatorPhase.Prepare,
                        ObjectAnimatorGraph2D.EnemyAttackPhaseParameter);

                    AnimatorStateTransition toActive = AddTransition(
                        prepare, active, "Auto_Enemy_Prepare_" + ruleIndex);
                    toActive.AddCondition(AnimatorConditionMode.Equals,
                        (int)ObjectEnemyAnimatorPhase.Active,
                        ObjectAnimatorGraph2D.EnemyAttackPhaseParameter);
                    AnimatorStateTransition toRecover = AddTransition(
                        active, recover, "Auto_Enemy_Active_" + ruleIndex);
                    toRecover.AddCondition(AnimatorConditionMode.Equals,
                        (int)ObjectEnemyAnimatorPhase.Recover,
                        ObjectAnimatorGraph2D.EnemyAttackPhaseParameter);
                    AddIntTransition(recover, idle,
                        ObjectAnimatorGraph2D.EnemyAttackPhaseParameter,
                        (int)ObjectEnemyAnimatorPhase.None,
                        "Auto_Enemy_Recover_" + ruleIndex);
                    AddIntTransition(prepare, idle,
                        ObjectAnimatorGraph2D.EnemyRuleParameter,
                        0,
                        "Auto_Enemy_Prepare_Cancel_" + ruleIndex);
                    AddIntTransition(active, idle,
                        ObjectAnimatorGraph2D.EnemyRuleParameter,
                        0,
                        "Auto_Enemy_Active_Cancel_" + ruleIndex);
                }
                else
                {
                    AnimatorState state = AddState(
                        stateMachine,
                        ObjectAnimatorGraph2D.EnemyRuleState(ruleIndex, rule.action),
                        new Vector3(700f, 40f + ruleIndex * 115f),
                        preservedMotions,
                        EnemyFallbackState(rule.action));
                    AnimatorStateTransition entry = AddAnyTransition(
                        stateMachine,
                        state,
                        "Auto_Any_Enemy_Rule_" + ruleIndex);
                    entry.AddCondition(AnimatorConditionMode.Equals, ruleIndex + 1,
                        ObjectAnimatorGraph2D.EnemyRuleParameter);
                    AddIntTransition(state, idle,
                        ObjectAnimatorGraph2D.EnemyRuleParameter,
                        0,
                        "Auto_Enemy_Rule_Idle_" + ruleIndex);
                }
            }
        }

        private static string EnemyFallbackState(ObjectAIAction action)
        {
            if (action == ObjectAIAction.Jump)
                return ObjectCommonAnimator.Jump;
            if (action == ObjectAIAction.FollowTarget ||
                action == ObjectAIAction.FollowDamageSource ||
                action == ObjectAIAction.KeepDistance ||
                action == ObjectAIAction.FleeTarget)
                return ObjectCommonAnimator.Run;
            if (ObjectBehaviorCatalog.IsMovementAction(action))
                return ObjectCommonAnimator.Walk;
            return ObjectCommonAnimator.Idle;
        }

        private static StateMotions CaptureStateMotions(
            AnimatorStateMachine stateMachine)
        {
            var motions = new StateMotions();
            ChildAnimatorState[] states = stateMachine.states;
            for (int i = 0; i < states.Length; i++)
            {
                AnimatorState state = states[i].state;
                if (state != null && state.motion != null && !motions.ContainsKey(state.name))
                    motions.Add(state.name, state.motion);
            }
            return motions;
        }

        private sealed class StateMotions : Dictionary<string, Motion>
        { public readonly HashSet<AnimatorState> Used = new HashSet<AnimatorState>(); }

        private static bool IsGeneratedState(string name) =>
            new[] { "Idle", "Walk", "Run", "Jump", "Attack", "Hit", "Dead" }.Contains(name) ||
            name.StartsWith("Enemy_Rule_", StringComparison.Ordinal) || name.StartsWith("Player_Attack_", StringComparison.Ordinal);

        private static IEnumerable<AnimatorStateMachine> Machines(AnimatorStateMachine machine)
        {
            yield return machine;
            foreach (var child in machine.stateMachines)
                foreach (var nested in Machines(child.stateMachine)) yield return nested;
        }
        private static IEnumerable<AnimatorStateTransition> UserTransitions(AnimatorController controller) =>
            controller.layers.SelectMany(l => Machines(l.stateMachine)).SelectMany(m =>
                m.anyStateTransitions.Concat(m.states.SelectMany(s => s.state.transitions)))
                .Where(t => !t.name.StartsWith("Auto_", StringComparison.Ordinal));

        private static void ClearGeneratedGraph(AnimatorController controller, AnimatorStateMachine stateMachine)
        {
            // Auto_* transitions and reserved parameters belong to the generator. Keep user graphs and references.
            foreach (var transition in stateMachine.anyStateTransitions.ToArray())
                if (transition.name.StartsWith("Auto_", StringComparison.Ordinal)) stateMachine.RemoveAnyStateTransition(transition);
            foreach (var state in stateMachine.states)
                foreach (var transition in state.state.transitions.ToArray())
                    if (transition.name.StartsWith("Auto_", StringComparison.Ordinal)) state.state.RemoveTransition(transition);
            var referenced = new HashSet<string>(UserTransitions(controller).SelectMany(t => t.conditions).Select(c => c.parameter));
            foreach (var machine in controller.layers.SelectMany(l => Machines(l.stateMachine)))
                foreach (var transition in machine.entryTransitions)
                    foreach (var condition in transition.conditions) referenced.Add(condition.parameter);
            var reserved = new HashSet<string> { "MoveSpeed", "IsRunning", "IsGrounded", "IsAttacking", "PlayerAttack", "PlayerCombo", "EnemyRule", "EnemyAttackPhase", "Jump", "Hit", "Dead" };
            for (int i = controller.parameters.Length - 1; i >= 0; i--)
                if (reserved.Contains(controller.parameters[i].name) && !referenced.Contains(controller.parameters[i].name)) controller.RemoveParameter(i);
        }
        private static void RemoveUnusedGeneratedStates(AnimatorController controller, AnimatorStateMachine machine, HashSet<AnimatorState> used)
        {
            var references = new HashSet<AnimatorState>(UserTransitions(controller).Select(t => t.destinationState).Where(s => s != null));
            foreach (var m in controller.layers.SelectMany(l => Machines(l.stateMachine)))
                foreach (var transition in m.entryTransitions) if (transition.destinationState != null) references.Add(transition.destinationState);
            foreach (var child in machine.states.ToArray())
            {
                var state = child.state;
                if (used.Contains(state) || !IsGeneratedState(state.name) || references.Contains(state) || state.behaviours.Length > 0 ||
                    state.transitions.Any(t => !t.name.StartsWith("Auto_", StringComparison.Ordinal))) continue;
                machine.RemoveState(state);
            }
        }

        private static AnimatorState AddState(
            AnimatorStateMachine stateMachine,
            string name,
            Vector3 position,
            StateMotions preservedMotions,
            string fallbackName = null)
        {
            AnimatorState state = stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == name) ?? stateMachine.AddState(name, position);
            preservedMotions.Used.Add(state);
            Motion motion;
            if (preservedMotions.TryGetValue(name, out motion) ||
                (!string.IsNullOrEmpty(fallbackName) &&
                 preservedMotions.TryGetValue(fallbackName, out motion)))
            {
                state.motion = motion;
            }
            return state;
        }

        private static void EnsureParameter(
            AnimatorController controller,
            string name,
            AnimatorControllerParameterType type)
        {
            AnimatorControllerParameter[] parameters = controller.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (!string.Equals(parameters[i].name, name, StringComparison.Ordinal))
                    continue;
                if (parameters[i].type == type)
                    return;
                controller.RemoveParameter(i);
                break;
            }
            controller.AddParameter(name, type);
        }

        private static AnimatorStateTransition AddAnyTransition(
            AnimatorStateMachine stateMachine,
            AnimatorState destination,
            string transitionName)
        {
            AnimatorStateTransition transition = stateMachine.AddAnyStateTransition(destination);
            ConfigureTransition(transition, destination, transitionName);
            return transition;
        }

        private static void AddAnyTriggerTransition(
            AnimatorStateMachine stateMachine,
            AnimatorState destination,
            string parameter,
            string transitionName)
        {
            AnimatorStateTransition transition = AddAnyTransition(
                stateMachine, destination, transitionName);
            transition.AddCondition(AnimatorConditionMode.If, 0f, parameter);
        }

        private static AnimatorStateTransition AddTransition(
            AnimatorState source,
            AnimatorState destination,
            string transitionName)
        {
            AnimatorStateTransition transition = source.AddTransition(destination);
            ConfigureTransition(transition, destination, transitionName);
            return transition;
        }

        private static void ConfigureTransition(
            AnimatorStateTransition transition,
            AnimatorState destination,
            string transitionName)
        {
            transition.name = transitionName;
            transition.destinationState = destination;
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = 0.05f;
            transition.canTransitionToSelf = false;
            transition.conditions = Array.Empty<AnimatorCondition>();
        }

        private static void AddExitTransition(
            AnimatorState source,
            AnimatorState destination,
            string transitionName)
        {
            AnimatorStateTransition transition = source.AddTransition(destination);
            transition.name = transitionName;
            transition.destinationState = destination;
            transition.hasExitTime = true;
            transition.exitTime = 1f;
            transition.hasFixedDuration = true;
            transition.duration = 0.05f;
            transition.conditions = Array.Empty<AnimatorCondition>();
        }

        private static void AddBoolTransition(
            AnimatorState source,
            AnimatorState destination,
            string parameter,
            bool expected,
            string transitionName)
        {
            AnimatorStateTransition transition = AddTransition(
                source, destination, transitionName);
            transition.AddCondition(
                expected ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot,
                0f,
                parameter);
        }

        private static void AddFloatTransition(
            AnimatorState source,
            AnimatorState destination,
            string parameter,
            AnimatorConditionMode mode,
            float threshold,
            string transitionName)
        {
            AnimatorStateTransition transition = AddTransition(
                source, destination, transitionName);
            transition.AddCondition(mode, threshold, parameter);
        }

        private static void AddIntTransition(
            AnimatorState source,
            AnimatorState destination,
            string parameter,
            int expected,
            string transitionName)
        {
            AnimatorStateTransition transition = AddTransition(
                source, destination, transitionName);
            transition.AddCondition(AnimatorConditionMode.Equals, expected, parameter);
        }

        private static void ConfigureRoot(GameObject root, ObjectDefinitionSO definition)
        {
            ObjectDefinitionData data = definition.Data;
            root.name = data.displayName;

            Rigidbody2D body = root.GetComponent<Rigidbody2D>();
            if (body == null)
                body = root.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Dynamic;
            body.gravityScale = data.kind == ObjectKind.Player || data.movement.groundWalker
                ? 1f
                : 0f;
            body.freezeRotation = true;
            body.interpolation = RigidbodyInterpolation2D.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

            Collider2D bodyCollider = root.GetComponent<Collider2D>();
            bool createdCollider = bodyCollider == null;
            if (createdCollider)
                bodyCollider = root.AddComponent<CapsuleCollider2D>();

            ObjectActor2D actor = root.GetComponent<ObjectActor2D>();
            if (actor == null)
                actor = root.AddComponent<ObjectActor2D>();

            ObjectAudioController2D audio = root.GetComponent<ObjectAudioController2D>();
            if (audio == null)
                audio = root.AddComponent<ObjectAudioController2D>();
            audio.Configure();

            SpriteRenderer spriteRenderer = FindPrimarySpriteRenderer(root, actor);
            if (spriteRenderer == null)
            {
                Transform visual = root.transform.Find("Visual");
                if (visual == null)
                {
                    var visualObject = new GameObject("Visual");
                    visualObject.transform.SetParent(root.transform, false);
                    visual = visualObject.transform;
                }
                spriteRenderer = visual.GetComponent<SpriteRenderer>();
                if (spriteRenderer == null)
                    spriteRenderer = visual.gameObject.AddComponent<SpriteRenderer>();
            }

            Animator animator = spriteRenderer.GetComponent<Animator>();
            bool createdAnimator = animator == null;
            if (animator == null)
                animator = spriteRenderer.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = data.animatorController;
            if (createdAnimator) animator.applyRootMotion = false;
            // Keep other Animator components: user scripts may still hold references to them.

            Vector2 visualSize = spriteRenderer.sprite != null
                ? spriteRenderer.sprite.bounds.size
                : new Vector2(1f, 1.8f);
            visualSize.x = Mathf.Max(0.1f, visualSize.x);
            visualSize.y = Mathf.Max(0.1f, visualSize.y);

            if (createdCollider)
            {
                var capsule = bodyCollider as CapsuleCollider2D;
                if (capsule != null)
                {
                    capsule.direction = CapsuleDirection2D.Vertical;
                    capsule.size = visualSize;
                }
            }

            Transform groundProbe = root.transform.Find("GroundProbe");
            if (groundProbe == null)
            {
                var groundProbeObject = new GameObject("GroundProbe");
                groundProbeObject.transform.SetParent(root.transform, false);
                groundProbeObject.transform.localPosition =
                    new Vector3(0f, -visualSize.y * 0.5f, 0f);
                groundProbe = groundProbeObject.transform;
            }

            actor.Configure(
                definition,
                body,
                bodyCollider,
                spriteRenderer.transform,
                spriteRenderer,
                animator);

            ObjectFxController2D effects = root.GetComponent<ObjectFxController2D>();
            if (effects == null)
                effects = root.AddComponent<ObjectFxController2D>();
            effects.Configure(actor, spriteRenderer);

            if (data.kind == ObjectKind.Monster)
            {
                ObjectPlayerController2D player = root.GetComponent<ObjectPlayerController2D>();
                if (player != null)
                    UnityEngine.Object.DestroyImmediate(player);
                ObjectMonsterBrain2D brain = root.GetComponent<ObjectMonsterBrain2D>();
                if (brain == null)
                    brain = root.AddComponent<ObjectMonsterBrain2D>();
                brain.Configure(actor, body, bodyCollider, groundProbe);
            }
            else if (data.kind == ObjectKind.Player)
            {
                ObjectMonsterBrain2D brain = root.GetComponent<ObjectMonsterBrain2D>();
                if (brain != null)
                    UnityEngine.Object.DestroyImmediate(brain);
                ObjectPlayerController2D player = root.GetComponent<ObjectPlayerController2D>();
                if (player == null)
                    player = root.AddComponent<ObjectPlayerController2D>();
                player.Configure(actor, body, bodyCollider, groundProbe);
            }
            else
            {
                ObjectMonsterBrain2D brain = root.GetComponent<ObjectMonsterBrain2D>();
                if (brain != null)
                    UnityEngine.Object.DestroyImmediate(brain);
                ObjectPlayerController2D player = root.GetComponent<ObjectPlayerController2D>();
                if (player != null)
                    UnityEngine.Object.DestroyImmediate(player);
            }
        }

        private static SpriteRenderer FindPrimarySpriteRenderer(
            GameObject root,
            ObjectActor2D actor)
        {
            SpriteRenderer configured = actor != null ? actor.SpriteRenderer : null;
            if (configured != null && configured.sprite != null)
                return configured;

            SpriteRenderer[] renderers = root.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].sprite != null)
                    return renderers[i];
            }

            if (configured != null)
                return configured;
            return renderers.Length > 0 ? renderers[0] : null;
        }
    }
}
