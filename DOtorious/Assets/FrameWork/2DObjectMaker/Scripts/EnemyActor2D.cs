using System;
using Random = UnityEngine.Random;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using JYW.FrameWork;

namespace JYW.Game.ObjectMaker
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed partial class EnemyActor2D : ObjectActor2D
    {
        public Action<string, GameObject> GameSignal { get; set; }
        public Vector2? TravelBounds { get; set; }
        public float DeathBelow { get; set; } = float.NegativeInfinity;
        public TellMotor Tell { get; private set; }
        private void EnsureTell()
        {
            if (Tell != null || !tellPrefab) return;
            var instance = Instantiate(tellPrefab, transform);
            var line = instance.GetComponent<LineRenderer>();
            if (line) Tell = new TellMotor(this, line, (signal, source) => GameSignal?.Invoke(signal, source));
            else Destroy(instance);
        }
        private void LateUpdate()
        {
            if (boss) UpdateCombatPose();
            EnsureTell();
            if (Tell != null && Tell.Alive) Tell.Draw();
            field?.Draw();
        }

        public SpecialMotor Special { get; private set; }
        public void ConfigureSpecial(Func<ObjectActor2D> target, Func<bool> allowed,
            Func<Vector2> bounds, Func<GameObject, Vector2, ObjectActor2D> spawn,
            Action<string, GameObject> signal)
        {
            Special?.Dispose();
            Special = new SpecialMotor(this, specialAttack, target, allowed, bounds, spawn, signal);
        }
        private void EnsureSpecial()
        {
            if (Special != null || !specialAttack.enabled) return;
            ConfigureSpecial(() => ObjectMakerRegistry.FindClosestPlayer(transform.position, Data.detection.targetMask),
                () => BrainEnabled && Time.timeScale > 0, null,
                (prefab, point) => prefab ? Instantiate(prefab, point, Quaternion.identity).GetComponent<ObjectActor2D>() : null,
                (signal, source) => GameSignal?.Invoke(signal, source));
        }

        private ObjectActor2D actor => this;
        protected override ObjectKind? PrefabKind => ObjectKind.Monster;
        private Rigidbody2D body => Body;
        private Collider2D bodyCollider => BodyCollider;
        [SerializeField] private Transform groundProbe;
        private ActorEffects effectEngine;
        private ActorEffects effects => effectEngine ??= new ActorEffects(this);
        private ActorAudio audioController => Playback;

        private ObjectBrainState state;
        private ObjectActor2D target;
        private ObjectActor2D detectionLockedTarget;
        private ObjectActor2D lastDamageSource;
        private Vector2 spawnPosition;
        private Vector2 lastSeenPosition;
        private float stateTimer;
        private float windupDuration;
        private float actionStartedAt;
        private float lastDetectedAt = float.NegativeInfinity;
        private float lastTeleportAt = float.NegativeInfinity;
        private float hitStopRemaining;
        private float moveDirection = 1f;
        private float nextDirectionDecisionAt;
        private float blockedSeconds;
        private bool attackApplied;
        private bool patrolMoving;
        private bool wasDetected;
        private bool onSpawnPending;
        private bool enteredDetectionPending;
        private bool targetLostPending;
        private bool targetLostQueued;
        private bool damagedPending;
        private bool actionFinishedPending;
        private bool allyAlertPending;
        private bool targetDeadPending;
        private bool actionHoldsAfterCondition;
        private bool attackLocksRules;
        private bool searchReturning;
        private bool resumeActionSoundPending;
        private int resumeActionSoundRuleIndex = -1;
        private float contactUntil;
        private readonly HashSet<ObjectActor2D> contactTargetsThisStep = new HashSet<ObjectActor2D>();
        private int activeRuleIndex = -1;
        private float[] nextIntervalAt = new float[0];
        private float[] nextRandomDecisionAt = new float[0];
        private bool[] consumedRules = new bool[0];
        private bool[] playedHealthReachedEffects = new bool[0];
        private ObjectAIActionParameters activeSettings;
        private ObjectAttackPattern activeAttackPattern;
        private const float ComboHitInterval = 0.06f;
        private sealed class PendingCombo
        {
            public ObjectAIActionParameters settings;
            public float untilNextHit = ComboHitInterval;
            public int remaining = 2;
        }

        private List<PendingCombo> pendingCombos;

        public ObjectBrainState State => state;
        public ObjectActor2D Target => target;
        public Vector2 SpawnPosition => spawnPosition;
        public int ActiveRuleIndex => activeRuleIndex;
        public ObjectAIRule ActiveRule => GetRule(activeRuleIndex);
        public ObjectAIAction ActiveAction => ActiveRule != null ? ActiveRule.action : ObjectAIAction.None;

        private ObjectAIProgram Program => Data != null ? Data.ai : null;
        private bool brainEnabled = true;
        public bool BrainEnabled
        {
            get => brainEnabled;
            set
            {
                if (brainEnabled == value) return;
                brainEnabled = value;
                if (!value)
                {
                    StopHorizontalMovement();
                    pendingCombos?.Clear();
                    audioController.StopBehavior();
                }
            }
        }

        protected override void Awake()
        {
            base.Awake();
            if (!FrameWorkFeatureGate.IsEnabled(FrameWorkModule.ObjectMaker))
            {
                enabled = false;
                return;
            }
            ResolveReferences();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            ResolveReferences();
            if (actor != null)
            {
                actor.Damaged -= OnActorDamaged;
                actor.Damaged += OnActorDamaged;
                actor.Died -= OnActorDied;
                actor.Died += OnActorDied;
            }

            ObjectAIRule activeRule = ActiveRule;
            resumeActionSoundPending = actor != null && !actor.IsDead &&
                                       audioController != null && activeRule != null &&
                                       activeRule.actionSound != null &&
                                       activeRule.actionSound.isLoop;
            resumeActionSoundRuleIndex = resumeActionSoundPending
                ? activeRuleIndex
                : -1;
        }

        private void Start()
        {
            if (actor == null || Data == null || actor.Kind != ObjectKind.Monster)
            {
                enabled = false;
                return;
            }

            Data.Sanitize();
            spawnPosition = body != null ? body.position : (Vector2)transform.position;
            lastSeenPosition = spawnPosition;
            moveDirection = Data.facesRightByDefault ? 1f : -1f;
            onSpawnPending = true;
            EnsureRuleRuntimeState();
            actor.SetEnemyRuleAnimation(-1, ObjectEnemyAnimatorPhase.None);
            BeginState(ObjectBrainState.Idle, 0f);
        }

        protected override void OnDisable()
        {
            RestoreCombatPose();
            Tell?.Hide();
            field?.Hide();
            Special?.Dispose();
            Special = null;
            base.OnDisable();
            if (actor != null)
            {
                actor.Damaged -= OnActorDamaged;
                actor.Died -= OnActorDied;
                if (actor.Animator != null)
                    actor.Animator.speed = 1f;
            }
            pendingCombos?.Clear();
            resumeActionSoundPending = false;
            resumeActionSoundRuleIndex = -1;
            audioController?.StopBehavior();
        }

        private void Update()
        {
            TickManagedBlink();
            if (BrainEnabled && !IsDead && Body && Body.simulated && Time.timeScale > 0 && Body.position.y < DeathBelow)
                ForceDeath();
            Tick();
            EnsureSpecial();
            if (BrainEnabled) Special?.Tick();
        }

        internal void Tick()
        {
            if (!BrainEnabled || actor == null || Data == null || actor.IsDead || state == ObjectBrainState.Dead || Time.timeScale <= 0f)
                return;

            if (actor.ManagedWorld != null) TickPendingCombos();
            if (campaignCombat && TickReaction()) return;

            if (hitStopRemaining > 0f)
            {
                hitStopRemaining -= Time.unscaledDeltaTime;
                if (actor.Animator != null)
                    actor.Animator.speed = 0f;
                StopHorizontalMovement();
                if (hitStopRemaining > 0f)
                    return;
                if (actor.Animator != null)
                    actor.Animator.speed = 1f;
            }

            if (Special?.OwnsAction == true) return;
            EnsureRuleRuntimeState();
            UpdateTargetContext();
            stateTimer -= Time.deltaTime;
            RefreshConsumedRules();

            int nextRule = FindMatchingRule();
            if (attackLocksRules && (!damagedPending || campaignCombat))
            {
                nextRule = activeRuleIndex;
            }
            else if (actionHoldsAfterCondition && nextRule < 0)
            {
                nextRule = activeRuleIndex;
            }

            if (nextRule != activeRuleIndex)
                EnterRule(nextRule);

            TickActiveAction();
            ClearTransientConditions();

            if (resumeActionSoundPending)
            {
                // Resume only when condition evaluation kept the same rule. EnterRule
                // already starts the correct sound when the rule changed while disabled.
                resumeActionSoundPending = false;
                int expectedRuleIndex = resumeActionSoundRuleIndex;
                resumeActionSoundRuleIndex = -1;
                ObjectAIRule activeRule = ActiveRule;
                if (activeRuleIndex == expectedRuleIndex && activeRule != null &&
                    activeRule.actionSound != null && activeRule.actionSound.isLoop)
                    audioController?.PlayBehavior(activeRule.actionSound);
            }
        }

        private void FixedUpdate()
        {
            RefreshActorBodyCollisions();
            contactTargetsThisStep.Clear();
            PollPlayerBodyContact();
            PhysicsTick();
            if (BrainEnabled && !Reacting && !phaseRetreat && (!PhasePending || Special?.OwnsAction == true))
                Special?.PhysicsTick();
            if (BrainEnabled && !IsDead) EnforceTravelLimits();
        }

        private void EnforceTravelLimits()
        {
            // Limit only the outside edges of a campaign map. Leave pits and scripted escapes alone.
            if (!TravelBounds.HasValue || !body || !body.simulated || state == ObjectBrainState.Flee) return;
            Vector2 limits = TravelBounds.Value;
            Vector2 position = body.position;
            float x = Mathf.Clamp(position.x, limits.x, limits.y);
            if (x != position.x) body.position = new Vector2(x, position.y);

            // Clip the upcoming step as well, so even a fast dash never spends a frame off stage.
            Vector2 velocity = body.linearVelocity;
            float vx = Mathf.Clamp(velocity.x, (limits.x - x) / Time.fixedDeltaTime,
                (limits.y - x) / Time.fixedDeltaTime);
            if (vx != velocity.x) body.linearVelocity = new Vector2(vx, velocity.y);
        }

        internal void PhysicsTick()
        {
            if (!BrainEnabled || actor == null || Data == null || actor.IsDead || body == null || Time.timeScale <= 0f)
                return;
            if (Special?.OwnsAction == true) return;
            if (campaignCombat && GiveGroundOnRecovery()) return;
            if (Reacting)
            {
                if (!launched) StopHorizontalMovement();
                return;
            }
            if (hitStopRemaining > 0f) { StopHorizontalMovement(); return; }
            if (campaignCombat && MoveDuringAttack()) return;

            ObjectAIRule rule = ActiveRule;
            if (rule == null || activeSettings == null)
            {
                StopHorizontalMovement();
                return;
            }

            float direction;
            float speed;
            float verticalVelocity;
            if (!TryGetMovement(rule.action, activeSettings, out direction, out speed, out verticalVelocity))
            {
                StopHorizontalMovement();
                return;
            }
            if (campaignCombat && !searchReturning && rule.action is ObjectAIAction.FollowTarget or ObjectAIAction.FollowDamageSource)
                SpaceApproach(ref direction, ref speed);

            if (Mathf.Abs(direction) < 0.001f || speed <= 0f)
            {
                StopHorizontalMovement();
                if (!Mathf.Approximately(verticalVelocity, 0f))
                    body.linearVelocity = new Vector2(body.linearVelocity.x, verticalVelocity);
                return;
            }

            moveDirection = direction;
            actor.SetFacing(direction);
            ObjectMoveBlockReason block = ProbeMoveBlock(direction, activeSettings, true);
            if (block != ObjectMoveBlockReason.None && !HandleMoveBlocked(block, activeSettings))
            {
                StopHorizontalMovement();
                return;
            }

            blockedSeconds = 0f;
            body.linearVelocity = new Vector2(direction * speed,
                Mathf.Approximately(verticalVelocity, 0f) ? body.linearVelocity.y : verticalVelocity);
            actor.SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, Mathf.Abs(speed));
        }

        public void ConfigureControls(Transform sourceGroundProbe)
        {
            groundProbe = sourceGroundProbe;
            ResolveReferences();
        }

        public void ForceTarget(ObjectActor2D nextTarget)
        {
            target = nextTarget;
            if (target == null)
                return;
            lastSeenPosition = target.transform.position;
            lastDetectedAt = Time.time;
            enteredDetectionPending = true;
            wasDetected = true;
        }

        public void ReceiveAllyAlert(ObjectActor2D sharedTarget)
        {
            if (sharedTarget == null || sharedTarget.IsDead)
                return;
            target = sharedTarget;
            lastSeenPosition = sharedTarget.transform.position;
            lastDetectedAt = Time.time;
            allyAlertPending = true;
        }

        private void ResolveReferences()
        {
            ResolveActorReferences();
            if (!groundProbe) groundProbe = transform.Find("GroundProbe") ?? transform;
        }

        private void EnsureRuleRuntimeState()
        {
            int count = Program != null && Program.rules != null ? Program.rules.Count : 0;
            if (nextIntervalAt.Length == count && playedHealthReachedEffects.Length == count)
                return;

            nextIntervalAt = new float[count];
            nextRandomDecisionAt = new float[count];
            consumedRules = new bool[count];
            playedHealthReachedEffects = new bool[count];
            for (int i = 0; i < count; i++)
            {
                ObjectAIRule rule = GetRule(i);
                Vector2 interval = rule != null ? rule.condition.intervalSeconds : Vector2.one;
                nextIntervalAt[i] = Time.time + RandomRange(interval);
                nextRandomDecisionAt[i] = Time.time;
            }
            if (activeRuleIndex >= count)
                activeRuleIndex = -1;
        }

        private ObjectAIRule GetRule(int index)
        {
            if (Program == null || Program.rules == null || index < 0 || index >= Program.rules.Count)
                return null;
            return Program.rules[index];
        }

        private void UpdateTargetContext()
        {
            if (targetLostQueued)
            {
                targetLostPending = true;
                targetLostQueued = false;
            }

            if (target != null && target.IsDead)
                targetDeadPending = true;

            ObjectActor2D candidate = target;
            if (candidate == null || candidate.IsDead || !candidate.isActiveAndEnabled)
                candidate = ObjectMakerRegistry.FindClosestPlayer(transform.position, ~0);

            bool detected;
            if (candidate != null && candidate == detectionLockedTarget)
            {
                bool stillInside = IsDetectedByProgram(candidate, true);
                if (!stillInside)
                    detectionLockedTarget = null;
                detected = false;
            }
            else
            {
                detected = candidate != null && IsDetectedByProgram(candidate);
            }
            if (target == null && detected)
                target = candidate;

            if (target != null && target != candidate && !target.IsDead)
                detected = IsDetectedByProgram(target);

            if (detected && target != null)
            {
                lastDetectedAt = Time.time;
                lastSeenPosition = target.transform.position;
            }

            enteredDetectionPending = !wasDetected && detected;
            targetLostPending |= wasDetected && !detected;
            wasDetected = detected;
        }

        private bool IsDetectedByProgram(ObjectActor2D candidate, bool ignoreDetectionLock = false)
        {
            bool foundDetectionRule = false;
            if (Program != null && Program.rules != null)
            {
                for (int i = 0; i < Program.rules.Count; i++)
                {
                    ObjectAIRule rule = Program.rules[i];
                    if (rule == null || !rule.enabled ||
                        (rule.when != ObjectAICondition.TargetDetected &&
                         rule.when != ObjectAICondition.TargetEnteredDetection))
                        continue;
                    foundDetectionRule = true;
                    if (IsDetected(candidate, ResolveCondition(rule), ignoreDetectionLock))
                        return true;
                }
            }

            if (foundDetectionRule)
                return false;

            var fallback = new ObjectAIConditionParameters
            {
                frontDistance = Data.detection.frontDistance,
                rearDistance = Data.detection.rearDistance,
                verticalRange = Data.detection.verticalRange,
                targetMask = Data.detection.targetMask,
                requireLineOfSight = Data.detection.requireLineOfSight,
                sightBlockingMask = Data.detection.sightBlockingMask
            };
            return IsDetected(candidate, fallback, ignoreDetectionLock);
        }

        private bool IsDetected(
            ObjectActor2D candidate,
            ObjectAIConditionParameters condition,
            bool ignoreDetectionLock = false)
        {
            if (candidate == null || candidate.IsDead || condition == null ||
                (!ignoreDetectionLock && candidate == detectionLockedTarget) ||
                (condition.targetMask.value & (1 << candidate.gameObject.layer)) == 0)
                return false;

            Vector2 delta = candidate.transform.position - transform.position;
            if (SeesRangedAttacker(candidate)) return true;
            float facing = actor.IsFacingRight ? 1f : -1f;
            float forward = delta.x * facing;
            bool inside;

            switch (condition.detectionShape)
            {
                case ObjectAIDetectionShape.Omnidirectional:
                    inside = Mathf.Abs(delta.x) <= condition.frontDistance &&
                             Mathf.Abs(delta.y) <= condition.verticalRange;
                    break;
                case ObjectAIDetectionShape.FrontOnly:
                    inside = forward >= 0f && forward <= condition.frontDistance &&
                             Mathf.Abs(delta.y) <= condition.verticalRange;
                    break;
                case ObjectAIDetectionShape.ProximityCircle:
                    inside = delta.magnitude <= condition.frontDistance;
                    break;
                case ObjectAIDetectionShape.PeriodicScanner:
                    float period = Mathf.Max(0.2f, condition.intervalSeconds.y);
                    float window = Mathf.Max(0.05f, condition.intervalSeconds.x);
                    inside = Mathf.Repeat(Time.time, period) <= window &&
                             Mathf.Abs(delta.x) <= condition.frontDistance &&
                             Mathf.Abs(delta.y) <= condition.verticalRange;
                    break;
                case ObjectAIDetectionShape.MotionSensor:
                    inside = candidate.Body != null && candidate.Body.linearVelocity.sqrMagnitude > 0.01f &&
                             Mathf.Abs(delta.x) <= condition.frontDistance &&
                             Mathf.Abs(delta.y) <= condition.verticalRange;
                    break;
                case ObjectAIDetectionShape.DamageSourceOnly:
                    inside = candidate == lastDamageSource;
                    break;
                case ObjectAIDetectionShape.AllyTargetOnly:
                    inside = allyAlertPending && candidate == target;
                    break;
                case ObjectAIDetectionShape.AmbushRange:
                    inside = delta.magnitude <= Mathf.Max(0.05f, condition.distance);
                    break;
                default:
                    float allowed = forward >= 0f ? condition.frontDistance : condition.rearDistance;
                    inside = Mathf.Abs(delta.x) <= allowed &&
                             Mathf.Abs(delta.y) <= condition.verticalRange;
                    break;
            }

            if (!inside)
                return false;
            bool lineOfSight = condition.requireLineOfSight ||
                               condition.detectionShape == ObjectAIDetectionShape.LineOfSight;
            return !lineOfSight || HasLineOfSight(candidate, condition.sightBlockingMask);
        }

        private bool HasLineOfSight(ObjectActor2D candidate, LayerMask blockingMask)
        {
            Vector2 origin = bodyCollider != null ? bodyCollider.bounds.center : transform.position;
            Vector2 destination = candidate.BodyCollider != null
                ? candidate.BodyCollider.bounds.center
                : candidate.transform.position;
            Vector2 delta = destination - origin;
            if (delta.sqrMagnitude < 0.0001f)
                return true;

            RaycastHit2D[] hits = Physics2D.RaycastAll(origin, delta.normalized, delta.magnitude, blockingMask);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D hit = hits[i].collider;
                if (hit == null || hit.transform.IsChildOf(transform))
                    continue;
                if (hit.transform.IsChildOf(candidate.transform))
                    return true;
                return false;
            }
            return true;
        }

        private void RefreshConsumedRules()
        {
            for (int i = 0; i < consumedRules.Length; i++)
            {
                ObjectAIRule rule = GetRule(i);
                if (rule != null && rule.when == ObjectAICondition.HealthReached &&
                    actor.CurrentHealth > Mathf.Max(0, rule.condition.healthValue))
                    playedHealthReachedEffects[i] = false;

                if (!consumedRules[i])
                    continue;
                if (rule == null || !ConditionMatches(rule, i, true))
                    consumedRules[i] = false;
            }
        }

        private int FindMatchingRule()
        {
            if (Program == null || Program.rules == null)
                return -1;

            for (int i = 0; i < Program.rules.Count; i++)
            {
                ObjectAIRule rule = Program.rules[i];
                if (rule == null || !rule.enabled || consumedRules[i])
                    continue;
                if (ConditionMatches(rule, i, false))
                    return i;
            }
            return -1;
        }

        private bool ConditionMatches(ObjectAIRule rule, int index, bool rawCheck)
        {
            ObjectAIConditionParameters condition = ResolveCondition(rule);
            float targetDistance = target != null
                ? Vector2.Distance(body != null ? body.position : (Vector2)transform.position,
                    target.transform.position)
                : float.PositiveInfinity;
            switch (rule.when)
            {
                case ObjectAICondition.OnSpawn:
                    return onSpawnPending;
                case ObjectAICondition.Always:
                    return true;
                case ObjectAICondition.NoTarget:
                    return target == null || target.IsDead;
                case ObjectAICondition.HasTarget:
                    return target != null && !target.IsDead;
                case ObjectAICondition.TargetDetected:
                    return target != null && IsDetected(target, condition);
                case ObjectAICondition.TargetEnteredDetection:
                    return enteredDetectionPending && target != null && IsDetected(target, condition);
                case ObjectAICondition.TargetLost:
                    return targetLostPending;
                case ObjectAICondition.TargetWithinDistance:
                    return target != null && targetDistance <= condition.distance;
                case ObjectAICondition.TargetOutsideDistance:
                    return target != null && targetDistance >= condition.distance;
                case ObjectAICondition.TargetWithinAttackRange:
                    if (campaignCombat && !rawCheck && rule.action == ObjectAIAction.Attack)
                        return CanCommit(rule, condition.distance);
                    return target != null && Mathf.Abs(target.transform.position.x - transform.position.x) <=
                           condition.distance && Mathf.Abs(target.transform.position.y - transform.position.y) <=
                           Mathf.Max(0.01f, rule.settings.hitboxHeight) * 0.5f;
                case ObjectAICondition.Damaged:
                    return damagedPending;
                case ObjectAICondition.LowHealth:
                    return actor.CurrentHealthRatio <= condition.healthRatio &&
                        (!campaignCombat || rawCheck || rule.action != ObjectAIAction.Attack || CanUsePhaseAttack(rule));
                case ObjectAICondition.HealthReached:
                    return actor.CurrentHealth <= condition.healthValue;
                case ObjectAICondition.EveryInterval:
                    return index >= 0 && index < nextIntervalAt.Length && Time.time >= nextIntervalAt[index];
                case ObjectAICondition.AtSpawn:
                    return Vector2.Distance(body.position, spawnPosition) <= condition.distance;
                case ObjectAICondition.FarFromSpawn:
                    return Vector2.Distance(body.position, spawnPosition) >= condition.distance;
                case ObjectAICondition.ObstacleAhead:
                    return ProbeMoveBlock(moveDirection, rule.settings, false) == ObjectMoveBlockReason.Obstacle;
                case ObjectAICondition.CliffAhead:
                    return ProbeMoveBlock(moveDirection, rule.settings, false) == ObjectMoveBlockReason.Cliff;
                case ObjectAICondition.ActionFinished:
                    return actionFinishedPending;
                case ObjectAICondition.TargetDead:
                    return targetDeadPending || (target != null && target.IsDead);
                case ObjectAICondition.AllyAlertReceived:
                    return allyAlertPending;
                case ObjectAICondition.ContactingPlayer:
                    return Time.time <= contactUntil;
                case ObjectAICondition.RandomChance:
                    if (rawCheck || index < 0 || index >= nextRandomDecisionAt.Length)
                        return false;
                    if (Time.time < nextRandomDecisionAt[index])
                        return false;
                    nextRandomDecisionAt[index] = Time.time + Mathf.Max(0.05f,
                        condition.intervalSeconds.x);
                    return Random.value <= condition.chance;
                default:
                    return false;
            }
        }

        private ObjectAIConditionParameters ResolveCondition(ObjectAIRule rule)
        {
            ObjectAIConditionParameters source = rule != null && rule.condition != null
                ? rule.condition
                : new ObjectAIConditionParameters();
            if (Program == null || !Program.useLegacyTuning || Data == null)
                return source;

            ObjectAIConditionParameters resolved = source.Clone();
            if (rule.when == ObjectAICondition.TargetDetected ||
                rule.when == ObjectAICondition.TargetEnteredDetection)
            {
                resolved.frontDistance = Data.detection.frontDistance;
                resolved.rearDistance = Data.detection.rearDistance;
                resolved.verticalRange = Data.detection.verticalRange;
                resolved.targetMask = Data.detection.targetMask;
                resolved.requireLineOfSight = Data.detection.requireLineOfSight;
                resolved.sightBlockingMask = Data.detection.sightBlockingMask;
            }
            else if (rule.when == ObjectAICondition.TargetWithinAttackRange)
            {
                resolved.distance = Data.attack.attackRange;
            }
            return resolved;
        }

        private void ApplyLegacyTuning(ObjectAIAction action, ObjectAIActionParameters settings)
        {
            if (Program == null || !Program.useLegacyTuning || Data == null || settings == null)
                return;

            bool movementAction = ObjectBehaviorCatalog.IsMovementAction(action) ||
                                  action == ObjectAIAction.Patrol ||
                                  action == ObjectAIAction.Wander;
            if (movementAction)
            {
                settings.groundMovement = Data.movement.groundWalker;
                settings.smallStepHeight = Data.movement.smallStepHeight;
                settings.obstacleProbeDistance = Data.movement.obstacleProbeDistance;
                settings.cliffProbeDistance = Data.movement.cliffProbeDistance;
                settings.groundMask = Data.movement.groundMask;
            }

            if (action == ObjectAIAction.Patrol || action == ObjectAIAction.Wander)
            {
                settings.moveSeconds = Data.movement.patrolMoveSeconds;
                settings.durationSeconds = Data.movement.idleSeconds;
                settings.turnChance = Data.movement.turnChanceOnMove;
                settings.speedMultiplier = 1f;
            }

            if (action == ObjectAIAction.FollowTarget ||
                action == ObjectAIAction.FollowDamageSource ||
                action == ObjectAIAction.KeepDistance)
            {
                settings.speedMultiplier = Data.chase.speedMultiplier;
                settings.minimumFollowSeconds = Data.chase.minimumChaseSeconds;
                settings.memorySeconds = Mathf.Max(
                    Data.chase.detectionMemorySeconds,
                    Data.chase.lostSightChaseSeconds);
                settings.maxDistanceFromSpawn = Data.chase.maxDistanceFromSpawn;
                settings.giveUpTargetDistance = Data.chase.giveUpTargetDistance;
                settings.durationSeconds = new Vector2(
                    Data.chase.unreachableLookSeconds,
                    Data.chase.unreachableLookSeconds);
            }

            if (action == ObjectAIAction.SearchLastSeenThenReturn)
            {
                float memory = Mathf.Max(
                    Data.chase.detectionMemorySeconds,
                    Data.chase.lostSightChaseSeconds);
                settings.durationSeconds = new Vector2(memory, memory);
                settings.speedMultiplier = Data.chase.speedMultiplier;
            }

            if (ObjectBehaviorCatalog.IsAttackAction(action))
            {
                settings.damage = Data.attack.attackDamage;
                settings.attackRange = Data.attack.attackRange;
                settings.prepareSeconds = Data.attack.prepareSeconds;
                settings.activeSeconds = Data.attack.activeSeconds;
                settings.recoverySeconds = Data.attack.recoverySeconds;
                settings.cooldownSeconds = Data.attack.cooldownSeconds;
                settings.hitboxHeight = Data.attack.hitboxHeight;
                settings.targetInvulnerabilitySeconds = Data.attack.targetInvulnerabilitySeconds;
                settings.knockback = 0f;
            }
        }

        private void EnterRule(int index)
        {
            audioController?.StopBehavior();
            activeRuleIndex = index;
            actionHoldsAfterCondition = false;
            attackLocksRules = false;
            attackApplied = false;
            searchReturning = false;
            blockedSeconds = 0f;
            actionStartedAt = Time.time;
            actor.SetEnemyRuleAnimation(index, ObjectEnemyAnimatorPhase.None);

            ObjectAIRule rule = ActiveRule;
            if (rule == null)
            {
                activeSettings = null;
                BeginState(ObjectBrainState.Idle, 0f);
                return;
            }

            activeSettings = rule.settings != null
                ? rule.settings.Clone()
                : new ObjectAIActionParameters();
            ApplyLegacyTuning(rule.action, activeSettings);
            if (effects != null)
                effects.Play(rule.effect, rule.effectSettings, moveDirection);
            if (audioController != null)
            {
                bool destroysImmediately = rule.action == ObjectAIAction.SelfDestruct ||
                                           rule.action == ObjectAIAction.DestroySelf;
                if (destroysImmediately)
                {
                    audioController.PlayDetachedOneShot(rule.conditionSound);
                    audioController.PlayDetachedOneShot(rule.actionSound);
                }
                else
                {
                    audioController.PlayOneShot(rule.conditionSound);
                    audioController.PlayBehavior(rule.actionSound);
                }
            }
            if (rule.when == ObjectAICondition.HealthReached &&
                index >= 0 && index < playedHealthReachedEffects.Length)
                playedHealthReachedEffects[index] = true;
            if (rule.when == ObjectAICondition.EveryInterval && index < nextIntervalAt.Length)
                nextIntervalAt[index] = Time.time + RandomRange(rule.condition.intervalSeconds);

            switch (rule.action)
            {
                case ObjectAIAction.None:
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.Stop:
                    StopHorizontalMovement();
                    BeginState(ObjectBrainState.Idle, RandomRange(activeSettings.durationSeconds));
                    actionHoldsAfterCondition = true;
                    break;
                case ObjectAIAction.Wait:
                    StopHorizontalMovement();
                    BeginState(ObjectBrainState.Idle, RandomRange(activeSettings.durationSeconds));
                    actionHoldsAfterCondition = true;
                    break;
                case ObjectAIAction.Patrol:
                case ObjectAIAction.Wander:
                    StartPatrol(rule.action == ObjectAIAction.Wander);
                    break;
                case ObjectAIAction.Guard:
                    StopHorizontalMovement();
                    BeginState(ObjectBrainState.Alert, RandomRange(activeSettings.durationSeconds));
                    break;
                case ObjectAIAction.FollowTarget:
                case ObjectAIAction.FollowDamageSource:
                    if (rule.action == ObjectAIAction.FollowDamageSource && lastDamageSource != null)
                        target = lastDamageSource;
                    StartFollow();
                    break;
                case ObjectAIAction.SearchLastSeenThenReturn:
                    BeginState(ObjectBrainState.Search, RandomRange(activeSettings.durationSeconds));
                    actionHoldsAfterCondition = true;
                    break;
                case ObjectAIAction.KeepDistance:
                    BeginState(ObjectBrainState.Chase, 0f);
                    break;
                case ObjectAIAction.FaceTarget:
                    FaceTarget();
                    StopHorizontalMovement();
                    BeginState(ObjectBrainState.Alert, 0f);
                    actionHoldsAfterCondition = true;
                    break;
                case ObjectAIAction.FleeTarget:
                    BeginState(ObjectBrainState.Flee, RandomRange(activeSettings.durationSeconds));
                    break;
                case ObjectAIAction.ReturnToSpawn:
                    BeginState(ObjectBrainState.Return, 0f);
                    actionHoldsAfterCondition = true;
                    break;
                case ObjectAIAction.TurnAround:
                    SetDirection(-moveDirection);
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.RandomTurn:
                    SetDirection(Random.value < 0.5f ? -1f : 1f);
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.Jump:
                    ApplyJump(activeSettings.jumpForce);
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.Hover:
                    BeginState(ObjectBrainState.Patrol, RandomRange(activeSettings.moveSeconds));
                    break;
                case ObjectAIAction.Search:
                    BeginState(ObjectBrainState.Search, RandomRange(activeSettings.durationSeconds));
                    actionHoldsAfterCondition = true;
                    nextDirectionDecisionAt = Time.time + Mathf.Max(0.1f,
                        activeSettings.durationSeconds.x * 0.25f);
                    break;
                case ObjectAIAction.Attack:
                    StartAttack(activeSettings.attackPattern);
                    break;
                case ObjectAIAction.Charge:
                    StartAttack(ObjectAttackPattern.Charge);
                    break;
                case ObjectAIAction.Shoot:
                    StartAttack(ObjectAttackPattern.SingleProjectile);
                    break;
                case ObjectAIAction.BurstShoot:
                    StartAttack(ObjectAttackPattern.TripleProjectile);
                    break;
                case ObjectAIAction.AreaAttack:
                    StartAttack(ObjectAttackPattern.AreaPulse);
                    break;
                case ObjectAIAction.AlertAllies:
                    AlertAllies(activeSettings.allyAlertRadius);
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.TeleportBehind:
                    TeleportBehindTarget(activeSettings);
                    CompleteOneShotRule();
                    break;
                case ObjectAIAction.SelfDestruct:
                    ApplyAreaAttack(activeSettings, 1.5f);
                    actor.ForceDeath(gameObject);
                    break;
                case ObjectAIAction.DestroySelf:
                    actor.ForceDestroy(gameObject);
                    break;
                case ObjectAIAction.PlayMotion:
                    BeginState(ObjectBrainState.Idle, RandomRange(activeSettings.durationSeconds));
                    actionHoldsAfterCondition = true;
                    break;
            }
        }

        private void TickActiveAction()
        {
            ObjectAIRule rule = ActiveRule;
            if (rule == null || activeSettings == null)
                return;

            switch (rule.action)
            {
                case ObjectAIAction.Stop:
                case ObjectAIAction.Wait:
                case ObjectAIAction.PlayMotion:
                    if (stateTimer <= 0f && activeSettings.durationSeconds.y > 0f)
                        CompleteAction(false);
                    break;
                case ObjectAIAction.Patrol:
                case ObjectAIAction.Wander:
                    UpdatePatrol(rule.action == ObjectAIAction.Wander);
                    break;
                case ObjectAIAction.Guard:
                    if (stateTimer <= 0f)
                    {
                        SetDirection(-moveDirection);
                        BeginState(ObjectBrainState.Alert, RandomRange(activeSettings.durationSeconds));
                    }
                    break;
                case ObjectAIAction.FollowTarget:
                case ObjectAIAction.FollowDamageSource:
                case ObjectAIAction.KeepDistance:
                    UpdateFollow();
                    break;
                case ObjectAIAction.SearchLastSeenThenReturn:
                    UpdateSearchThenReturn();
                    break;
                case ObjectAIAction.FaceTarget:
                    FaceTarget();
                    break;
                case ObjectAIAction.FleeTarget:
                    if (stateTimer <= 0f && activeSettings.durationSeconds.y > 0f)
                        CompleteAction(false);
                    break;
                case ObjectAIAction.ReturnToSpawn:
                    UpdateReturn();
                    break;
                case ObjectAIAction.Search:
                    if (Time.time >= nextDirectionDecisionAt)
                    {
                        SetDirection(-moveDirection);
                        nextDirectionDecisionAt = Time.time + Mathf.Max(0.1f,
                            activeSettings.durationSeconds.x * 0.25f);
                    }
                    if (stateTimer <= 0f)
                        CompleteAction(false);
                    break;
                case ObjectAIAction.Attack:
                case ObjectAIAction.Charge:
                case ObjectAIAction.Shoot:
                case ObjectAIAction.BurstShoot:
                case ObjectAIAction.AreaAttack:
                    UpdateAttack();
                    break;
            }
        }

        private void StartPatrol(bool forceRandom)
        {
            patrolMoving = true;
            ObjectAIPatrolPattern pattern = forceRandom
                ? ObjectAIPatrolPattern.RandomDirection
                : activeSettings.patrolPattern;
            if (pattern == ObjectAIPatrolPattern.RandomDirection)
                SetDirection(Random.value < 0.5f ? -1f : 1f);
            else if (pattern == ObjectAIPatrolPattern.ShortPingPong)
                SetDirection(-moveDirection);
            else if (pattern == ObjectAIPatrolPattern.ChanceTurn &&
                     Random.value <= activeSettings.turnChance)
                SetDirection(-moveDirection);

            float duration = RandomRange(activeSettings.moveSeconds);
            if (pattern == ObjectAIPatrolPattern.ShortPingPong)
                duration = Mathf.Min(duration, 0.8f);
            BeginState(ObjectBrainState.Patrol, duration);
        }

        private void UpdatePatrol(bool forceRandom)
        {
            if (stateTimer > 0f)
                return;

            if (patrolMoving)
            {
                patrolMoving = false;
                BeginState(ObjectBrainState.Idle, RandomRange(activeSettings.durationSeconds));
            }
            else
            {
                StartPatrol(forceRandom);
            }
        }

        private void StartFollow()
        {
            if (target == null || target.IsDead)
            {
                CompleteAction(false);
                return;
            }
            actionStartedAt = Time.time;
            BeginState(ObjectBrainState.Chase, 0f);
        }

        private void UpdateFollow()
        {
            if (searchReturning)
            {
                UpdateReturn();
                return;
            }

            if (target == null || target.IsDead)
            {
                CompleteAction(false);
                return;
            }

            FaceTarget();
            // A confirmed hit can come from beyond both the ordinary 7 m
            // give-up distance and the 8 m patrol radius. Let the boss close
            // while the shooter is visible. Terrain and room limits still apply.
            if (SeesRangedAttacker(target)) return;
            if (activeSettings.maxDistanceFromSpawn > 0f &&
                Vector2.Distance(body.position, spawnPosition) > activeSettings.maxDistanceFromSpawn)
            {
                target = null;
                CompleteAction(false);
                return;
            }

            if (activeSettings.giveUpTargetDistance > 0f &&
                Vector2.Distance(body.position, target.transform.position) >
                activeSettings.giveUpTargetDistance &&
                Time.time - actionStartedAt >= activeSettings.minimumFollowSeconds &&
                activeSettings.followPattern != ObjectAIFollowPattern.Relentless)
            {
                targetLostQueued = true;
            }

            if (!wasDetected && activeSettings.followPattern != ObjectAIFollowPattern.Relentless &&
                Time.time - lastDetectedAt > activeSettings.memorySeconds)
                targetLostQueued = true;
        }

        private void UpdateSearchThenReturn()
        {
            if (!searchReturning)
            {
                if (Vector2.Distance(body.position, lastSeenPosition) <= 0.15f || stateTimer <= 0f)
                {
                    searchReturning = true;
                    BeginState(ObjectBrainState.Return, 0f);
                }
            }
            else
            {
                UpdateReturn();
            }
        }

        private void UpdateReturn()
        {
            if (Vector2.Distance(body.position, spawnPosition) > 0.15f)
                return;
            body.position = spawnPosition;
            target = null;
            wasDetected = false;
            CompleteAction(false);
        }

        private void StartAttack(ObjectAttackPattern pattern)
        {
            if (campaignCombat)
            {
                CommitAttack(pattern);
                return;
            }
            activeAttackPattern = pattern;
            attackLocksRules = true;
            attackApplied = false;
            FaceTarget();
            float prepare = activeSettings.prepareSeconds;
            if (pattern == ObjectAttackPattern.HeavySmash)
                prepare *= 1.4f;
            else if (pattern == ObjectAttackPattern.RapidCombo)
                prepare *= 0.55f;
            windupDuration = prepare;
            BeginState(ObjectBrainState.AttackPrepare, prepare);
        }

        private void UpdateAttack()
        {
            if (campaignCombat)
            {
                TickCommittedAttack();
                return;
            }
            switch (state)
            {
                case ObjectBrainState.AttackPrepare:
                    // Commit to the last telegraphed direction before the attack starts.
                    if (stateTimer > Mathf.Min(.13f, windupDuration * .35f)) FaceTarget();
                    if (stateTimer <= 0f)
                    {
                        if (activeAttackPattern == ObjectAttackPattern.LeapStrike)
                            ApplyJump(activeSettings.jumpForce);
                        BeginState(ObjectBrainState.AttackActive, activeSettings.activeSeconds);
                    }
                    break;
                case ObjectBrainState.AttackActive:
                    if (!attackApplied)
                    {
                        // A moving hit can enter range after the first active frame. A dodge
                        // consumes the contact too, so one charge never hits twice.
                        if (activeAttackPattern == ObjectAttackPattern.Charge)
                            attackApplied = ApplyMeleeAttack(activeSettings, 1.35f, 1.2f, 1.4f);
                        else if (activeAttackPattern == ObjectAttackPattern.LeapStrike)
                            attackApplied = ApplyMeleeAttack(activeSettings, 1.5f, 1.4f, 1.5f);
                        else
                        {
                            attackApplied = true;
                            PerformAttack(activeAttackPattern, activeSettings);
                        }
                    }
                    if (stateTimer <= 0f)
                        BeginState(ObjectBrainState.AttackRecover, activeSettings.recoverySeconds);
                    break;
                case ObjectBrainState.AttackRecover:
                    if (stateTimer <= 0f)
                        BeginState(ObjectBrainState.AttackCooldown, activeSettings.cooldownSeconds);
                    break;
                case ObjectBrainState.AttackCooldown:
                    if (stateTimer <= 0f)
                    {
                        attackLocksRules = false;
                        CompleteAction(false);
                    }
                    break;
            }
        }

        private bool TryGetMovement(
            ObjectAIAction action,
            ObjectAIActionParameters settings,
            out float direction,
            out float speed,
            out float verticalVelocity)
        {
            direction = moveDirection;
            speed = 0f;
            verticalVelocity = 0f;
            float baseSpeed = Data.core.moveSpeed * settings.speedMultiplier;

            if (searchReturning)
            {
                direction = Mathf.Sign(spawnPosition.x - body.position.x);
                speed = baseSpeed;
                return true;
            }

            switch (action)
            {
                case ObjectAIAction.Patrol:
                case ObjectAIAction.Wander:
                    if (!patrolMoving)
                        return false;
                    speed = baseSpeed;
                    switch (settings.patrolPattern)
                    {
                        case ObjectAIPatrolPattern.BurstAndPause:
                            speed *= Mathf.Repeat(Time.time, 1f) < 0.42f ? 1.8f : 0f;
                            break;
                        case ObjectAIPatrolPattern.CreepAndFreeze:
                            speed *= Mathf.Repeat(Time.time, 1.2f) < 0.7f ? 0.45f : 0f;
                            break;
                        case ObjectAIPatrolPattern.HopAlong:
                            if (Time.time >= nextDirectionDecisionAt)
                            {
                                ApplyJump(settings.jumpForce * 0.55f);
                                nextDirectionDecisionAt = Time.time + 0.65f;
                            }
                            break;
                        case ObjectAIPatrolPattern.TurnInPlace:
                            speed = 0f;
                            break;
                    }
                    return true;

                case ObjectAIAction.FollowTarget:
                case ObjectAIAction.FollowDamageSource:
                    return TryGetFollowMovement(settings, false, out direction, out speed, out verticalVelocity);
                case ObjectAIAction.KeepDistance:
                    return TryGetFollowMovement(settings, true, out direction, out speed, out verticalVelocity);
                case ObjectAIAction.FleeTarget:
                    if (target == null)
                        return false;
                    direction = -Mathf.Sign(target.transform.position.x - transform.position.x);
                    speed = baseSpeed;
                    return true;
                case ObjectAIAction.ReturnToSpawn:
                    direction = Mathf.Sign(spawnPosition.x - body.position.x);
                    speed = baseSpeed;
                    return true;
                case ObjectAIAction.SearchLastSeenThenReturn:
                    direction = searchReturning
                        ? Mathf.Sign(spawnPosition.x - body.position.x)
                        : Mathf.Sign(lastSeenPosition.x - body.position.x);
                    speed = baseSpeed;
                    return true;
                case ObjectAIAction.Search:
                    speed = baseSpeed * 0.65f;
                    return true;
                case ObjectAIAction.Hover:
                    speed = baseSpeed;
                    verticalVelocity = Mathf.Sin(Time.time * 3f) * Mathf.Max(0.25f, baseSpeed * 0.65f);
                    return true;
                case ObjectAIAction.Attack:
                case ObjectAIAction.Charge:
                    if (state == ObjectBrainState.AttackActive &&
                        activeAttackPattern == ObjectAttackPattern.Charge)
                    {
                        direction = actor.IsFacingRight ? 1f : -1f;
                        speed = baseSpeed * settings.dashSpeedMultiplier;
                        return true;
                    }
                    if (state == ObjectBrainState.AttackRecover &&
                        activeAttackPattern == ObjectAttackPattern.HitAndRun && target != null)
                    {
                        direction = -Mathf.Sign(target.transform.position.x - transform.position.x);
                        speed = baseSpeed * 1.25f;
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        private bool TryGetFollowMovement(
            ObjectAIActionParameters settings,
            bool forceKeepDistance,
            out float direction,
            out float speed,
            out float verticalVelocity)
        {
            direction = 0f;
            speed = 0f;
            verticalVelocity = 0f;
            if (target == null)
                return false;

            Vector2 targetPosition = target.transform.position;
            Vector2 targetVelocity = target.Body != null ? target.Body.linearVelocity : Vector2.zero;
            ObjectAIFollowPattern pattern = forceKeepDistance
                ? ObjectAIFollowPattern.KeepAttackDistance
                : settings.followPattern;

            if (pattern == ObjectAIFollowPattern.Predictive)
                targetPosition += targetVelocity * 0.45f;
            else if (pattern == ObjectAIFollowPattern.Intercept)
                targetPosition += targetVelocity * 0.9f;

            float deltaX = targetPosition.x - transform.position.x;
            direction = Mathf.Sign(deltaX);
            speed = Data.core.moveSpeed * settings.speedMultiplier;

            switch (pattern)
            {
                case ObjectAIFollowPattern.BurstSprint:
                    speed *= Mathf.Repeat(Time.time, 1.25f) < 0.5f ? 1.65f : 0.45f;
                    break;
                case ObjectAIFollowPattern.Stalker:
                    float targetFacing = target.IsFacingRight ? 1f : -1f;
                    bool targetLooksAtActor = targetFacing *
                        (transform.position.x - target.transform.position.x) > 0f;
                    speed *= targetLooksAtActor ? 0.35f : 1.25f;
                    break;
                case ObjectAIFollowPattern.KeepAttackDistance:
                    float desired = Mathf.Max(0.05f, settings.distance > 0f
                        ? settings.distance
                        : settings.attackRange);
                    if (Mathf.Abs(deltaX) < desired * 0.8f)
                        direction *= -1f;
                    else if (Mathf.Abs(deltaX) <= desired * 1.15f)
                        direction = 0f;
                    break;
                case ObjectAIFollowPattern.ZigZag:
                    speed *= 0.75f + Mathf.Abs(Mathf.Sin(Time.time * 5f)) * 0.75f;
                    if (Time.time >= nextDirectionDecisionAt)
                    {
                        ApplyJump(settings.jumpForce * 0.35f);
                        nextDirectionDecisionAt = Time.time + 0.75f;
                    }
                    break;
                case ObjectAIFollowPattern.GuardSpawn:
                    if (settings.maxDistanceFromSpawn > 0f &&
                        Vector2.Distance(body.position, spawnPosition) >
                        settings.maxDistanceFromSpawn * 0.65f)
                        direction = Mathf.Sign(spawnPosition.x - body.position.x);
                    break;
                case ObjectAIFollowPattern.ShadowFollow:
                    speed *= 0.55f;
                    break;
            }
            return true;
        }

        private ObjectMoveBlockReason ProbeMoveBlock(
            float direction,
            ObjectAIActionParameters settings,
            bool allowStep)
        {
            if (settings == null || !settings.groundMovement || bodyCollider == null ||
                Mathf.Abs(direction) < 0.001f ||
                settings.obstacleResponse == ObjectAITerrainResponse.Ignore &&
                settings.cliffResponse == ObjectAITerrainResponse.Ignore)
                return ObjectMoveBlockReason.None;

            Bounds bounds = bodyCollider.bounds;
            float edgeX = direction > 0f ? bounds.max.x : bounds.min.x;
            Vector2 horizontal = Vector2.right * direction;
            Vector2 lowerOrigin = new Vector2(edgeX + direction * 0.02f, bounds.min.y + 0.08f);
            RaycastHit2D obstacle = RaycastTerrain(
                lowerOrigin, horizontal, settings.obstacleProbeDistance, settings.groundMask);

            if (obstacle.collider != null && !obstacle.collider.transform.IsChildOf(transform))
            {
                float stepHeight = obstacle.collider.bounds.max.y - bounds.min.y;
                Vector2 upperOrigin = new Vector2(lowerOrigin.x,
                    bounds.min.y + settings.smallStepHeight + 0.04f);
                RaycastHit2D upperBlock = RaycastTerrain(
                    upperOrigin, horizontal, settings.obstacleProbeDistance, settings.groundMask);
                bool upperClear = upperBlock.collider == null || upperBlock.collider.transform.IsChildOf(transform);
                if (allowStep && stepHeight > 0f && stepHeight <= settings.smallStepHeight && upperClear)
                {
                    body.MovePosition(body.position + Vector2.up * (stepHeight + 0.02f));
                }
                else if (settings.obstacleResponse != ObjectAITerrainResponse.Ignore)
                {
                    return ObjectMoveBlockReason.Obstacle;
                }
            }

            if (settings.cliffResponse == ObjectAITerrainResponse.Ignore)
                return ObjectMoveBlockReason.None;

            float aheadX = edgeX + direction * settings.obstacleProbeDistance;
            Vector2 groundOrigin = new Vector2(aheadX,
                bounds.min.y + settings.smallStepHeight + 0.05f);
            RaycastHit2D ground = RaycastTerrain(
                groundOrigin,
                Vector2.down,
                settings.smallStepHeight + settings.cliffProbeDistance,
                settings.groundMask);
            return ground.collider == null || ground.collider.transform.IsChildOf(transform)
                ? ObjectMoveBlockReason.Cliff
                : ObjectMoveBlockReason.None;
        }

        private bool HandleMoveBlocked(ObjectMoveBlockReason reason, ObjectAIActionParameters settings)
        {
            ObjectAITerrainResponse response = reason == ObjectMoveBlockReason.Obstacle
                ? settings.obstacleResponse
                : settings.cliffResponse;
            switch (response)
            {
                case ObjectAITerrainResponse.Ignore:
                    return true;
                case ObjectAITerrainResponse.TurnAround:
                    SetDirection(-moveDirection);
                    return false;
                case ObjectAITerrainResponse.Jump:
                    ApplyJump(settings.jumpForce);
                    return false;
                case ObjectAITerrainResponse.ReturnToSpawn:
                    detectionLockedTarget = target;
                    BeginState(ObjectBrainState.Return, 0f);
                    searchReturning = true;
                    actionHoldsAfterCondition = true;
                    return false;
                case ObjectAITerrainResponse.WatchThenReturn:
                    blockedSeconds += Time.fixedDeltaTime;
                    if (blockedSeconds >= Mathf.Max(0.1f, settings.durationSeconds.x))
                    {
                        detectionLockedTarget = target;
                        BeginState(ObjectBrainState.Return, 0f);
                        searchReturning = true;
                        actionHoldsAfterCondition = true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        private void PerformAttack(ObjectAttackPattern pattern, ObjectAIActionParameters settings)
        {
            switch (pattern)
            {
                case ObjectAttackPattern.HeavySmash:
                    ApplyMeleeAttack(settings, 2f, 1.35f, 1.8f);
                    break;
                case ObjectAttackPattern.RapidCombo:
                    if (actor.ManagedWorld == null)
                        StartCoroutine(RapidComboRoutine(settings.Clone()));
                    else
                    {
                        var combo = new PendingCombo { settings = settings.Clone() };
                        (pendingCombos ??= new List<PendingCombo>()).Add(combo);
                        ApplyComboHit(combo.settings);
                    }
                    break;
                case ObjectAttackPattern.SingleProjectile:
                    SpawnProjectile(settings, 0f);
                    break;
                case ObjectAttackPattern.TripleProjectile:
                    SpawnProjectile(settings, 0f);
                    SpawnProjectile(settings, 0.24f);
                    SpawnProjectile(settings, -0.24f);
                    break;
                case ObjectAttackPattern.AreaPulse:
                    ApplyAreaAttack(settings, 1f);
                    break;
                case ObjectAttackPattern.HitAndRun:
                    ApplyMeleeAttack(settings, 1f, 1f, 1f);
                    break;
                case ObjectAttackPattern.SelfDestruct:
                    ApplyAreaAttack(settings, 1.5f);
                    actor.ForceDeath(gameObject);
                    break;
                case ObjectAttackPattern.SniperBeam:
                    ApplySniperAttack(settings);
                    break;
                default:
                    ApplyMeleeAttack(settings, 1f, 1f, 1f);
                    break;
            }
        }

        private void TickPendingCombos()
        {
            if (pendingCombos == null) return;
            for (int i = pendingCombos.Count - 1; i >= 0; i--)
            {
                var combo = pendingCombos[i];
                combo.untilNextHit -= Time.deltaTime;
                if (combo.untilNextHit > 0f) continue;
                combo.untilNextHit = ComboHitInterval;
                if (--combo.remaining == 0) pendingCombos.RemoveAt(i);
                ApplyComboHit(combo.settings);
                if (!isActiveAndEnabled) return;
            }
        }

        private void ApplyComboHit(ObjectAIActionParameters settings)
            => ApplyMeleeAttack(settings, 0.6f, 1f, 0.55f, 0.03f);

        private IEnumerator RapidComboRoutine(ObjectAIActionParameters settings)
        {
            for (int i = 0; i < 3; i++)
            {
                ApplyComboHit(settings);
                if (i < 2)
                    yield return new WaitForSeconds(ComboHitInterval);
            }
        }

        private bool ApplyMeleeAttack(
            ObjectAIActionParameters settings,
            float damageMultiplier,
            float rangeMultiplier,
            float knockbackMultiplier,
            float? invulnerabilityOverride = null)
        {
            if (target == null || target.IsDead)
                return false;
            Vector2 delta = target.transform.position - transform.position;
            float facing = actor.IsFacingRight ? 1f : -1f;
            if (delta.x * facing < 0f || Mathf.Abs(delta.x) > settings.attackRange * rangeMultiplier ||
                Mathf.Abs(delta.y) > settings.hitboxHeight * 0.5f ||
                (delta.sqrMagnitude > .0001f && RaycastTerrain(body.position, delta.normalized, delta.magnitude, settings.groundMask)))
                return false;

            int baseDamage = Mathf.Max(Data.core.attackPower, settings.damage);
            int damage = Mathf.Max(1, Mathf.RoundToInt(baseDamage * damageMultiplier));
            target.TryReceiveDamage(new ObjectDamageRequest(
                damage,
                gameObject,
                transform.position,
                invulnerabilityOverride ?? settings.targetInvulnerabilitySeconds,
                settings.knockback * knockbackMultiplier,
                ObjectDamageCause.Attack));
            return true;
        }

        private void SpawnProjectile(ObjectAIActionParameters settings, float verticalDirection)
        {
            float facing = actor.IsFacingRight ? 1f : -1f;
            Vector2 direction = new Vector2(facing, verticalDirection).normalized;
            Vector2 origin = bodyCollider != null
                ? (Vector2)bodyCollider.bounds.center + direction * (bodyCollider.bounds.extents.x + 0.12f)
                : (Vector2)transform.position + direction * 0.5f;
            // The first physics sweep starts at the muzzle. Test the gap between
            // the actor and that muzzle too, or a close wall can be skipped.
            Vector2 barrel = origin - body.position;
            if (campaignCombat && RaycastTerrain(body.position, barrel.normalized, barrel.magnitude,
                Data.movement.groundMask)) return;
            int damage = Mathf.Max(Data.core.attackPower, settings.damage);
            LaunchProjectile(
                origin,
                direction * settings.projectileSpeed,
                damage,
                settings.targetInvulnerabilitySeconds,
                settings.knockback,
                settings.projectileLifetime,
                Color.white);
        }

        private void ApplyAreaAttack(ObjectAIActionParameters settings, float multiplier)
        {
            float range = Mathf.Max(0.05f, settings.attackRange * multiplier);
            int damage = Mathf.Max(Data.core.attackPower, settings.damage);
            var hitActors = ObjectMakerRegistry.Actors;
            for (int i = 0; i < hitActors.Count; i++)
            {
                ObjectActor2D candidate = hitActors[i];
                if (candidate == null || candidate == actor || candidate.IsDead ||
                    candidate.Kind != ObjectKind.Player ||
                    Vector2.Distance(transform.position, candidate.transform.position) > range)
                    continue;
                if (campaignCombat && !ClearLineTo(candidate)) continue;
                candidate.TryReceiveDamage(new ObjectDamageRequest(
                    damage,
                    gameObject,
                    transform.position,
                    settings.targetInvulnerabilitySeconds,
                    settings.knockback,
                    ObjectDamageCause.Attack));
            }
        }

        private void ApplySniperAttack(ObjectAIActionParameters settings)
        {
            if (target == null || target.IsDead || !InSniperLane(settings.attackRange))
                return;
            int damage = Mathf.Max(Data.core.attackPower, settings.damage);
            target.TryReceiveDamage(new ObjectDamageRequest(
                Mathf.Max(1, Mathf.RoundToInt(damage * 1.5f)),
                gameObject,
                transform.position,
                settings.targetInvulnerabilitySeconds,
                settings.knockback,
                ObjectDamageCause.Attack));
        }

        private void AlertAllies(float radius)
        {
            if (target == null)
                return;
            var actors = ObjectMakerRegistry.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                ObjectActor2D ally = actors[i];
                if (ally == null || ally == actor || ally.IsDead || ally.Kind != ObjectKind.Monster ||
                    Vector2.Distance(transform.position, ally.transform.position) > radius)
                    continue;
                EnemyActor2D brain = ally.GetComponent<EnemyActor2D>();
                if (brain != null)
                    brain.ReceiveAllyAlert(target);
            }
        }

        private void TeleportBehindTarget(ObjectAIActionParameters settings)
        {
            if (target == null || Time.time - lastTeleportAt < settings.teleportCooldown)
                return;
            float targetFacing = target.IsFacingRight ? 1f : -1f;
            Vector2 destination = (Vector2)target.transform.position -
                                  Vector2.right * targetFacing * settings.teleportDistance;
            if (settings.maxDistanceFromSpawn <= 0f ||
                Vector2.Distance(destination, spawnPosition) <= settings.maxDistanceFromSpawn)
            {
                body.position = destination;
                SetDirection(targetFacing);
                lastTeleportAt = Time.time;
            }
        }

        private void ApplyJump(float force)
        {
            if (body == null || force <= 0f)
                return;
            body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
            body.AddForce(Vector2.up * force, ForceMode2D.Impulse);
        }

        private void FaceTarget()
        {
            if (target == null)
                return;
            float direction = Mathf.Sign(target.transform.position.x - transform.position.x);
            if (Mathf.Abs(direction) > 0.001f)
                SetDirection(direction);
        }

        private void SetDirection(float direction)
        {
            if (Mathf.Abs(direction) < 0.001f)
                return;
            moveDirection = direction > 0f ? 1f : -1f;
            actor.SetFacing(moveDirection);
        }

        private void BeginState(ObjectBrainState nextState, float duration)
        {
            state = nextState;
            stateTimer = Mathf.Max(0f, duration);
            attackApplied = false;
            ObjectEnemyAnimatorPhase phase = ObjectEnemyAnimatorPhase.None;
            switch (nextState)
            {
                case ObjectBrainState.AttackPrepare:
                    phase = ObjectEnemyAnimatorPhase.Prepare;
                    break;
                case ObjectBrainState.AttackActive:
                    phase = ObjectEnemyAnimatorPhase.Active;
                    break;
                case ObjectBrainState.AttackRecover:
                    phase = ObjectEnemyAnimatorPhase.Recover;
                    break;
            }
            if (actor != null)
                actor.SetEnemyRuleAnimation(activeRuleIndex, phase);
        }

        private void CompleteOneShotRule()
        {
            if (activeRuleIndex >= 0 && activeRuleIndex < consumedRules.Length)
                consumedRules[activeRuleIndex] = true;
            CompleteAction(true);
        }

        private void CompleteAction(bool preserveState)
        {
            audioController?.StopBehavior();
            phaseRetreat = false;
            activeRuleIndex = -1;
            activeSettings = null;
            actionHoldsAfterCondition = false;
            attackLocksRules = false;
            actionFinishedPending = true;
            if (actor != null)
                actor.SetEnemyRuleAnimation(-1, ObjectEnemyAnimatorPhase.None);
            if (!preserveState)
                BeginState(ObjectBrainState.Idle, 0f);
        }

        private void StopHorizontalMovement()
        {
            if (body != null)
                body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            if (actor != null)
                actor.SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, 0f);
        }

        private void OnActorDamaged(ObjectDamageResult result)
        {
            // Knockback moves the body immediately, including the final hit before a surrender.
            EnforceTravelLimits();
            if (result.IsDead || Data == null)
                return;
            if (campaignCombat && ReactToMove(result.Request)) return;
            if (result.Request.Source != null)
                lastDamageSource = result.Request.Source.GetComponentInParent<ObjectActor2D>();
            if (lastDamageSource != null)
            {
                target = lastDamageSource;
                lastSeenPosition = lastDamageSource.transform.position;
            }
            damagedPending = true;
            hitStopRemaining = Data.hit.hitStopSeconds;
            if (Data.hit.interruptCurrentAction)
            {
                // Interrupt the remaining swings as well as the animation and AI rule.
                pendingCombos?.Clear();
                Special?.Interrupt();
                audioController?.StopBehavior();
                attackLocksRules = false;
                actionHoldsAfterCondition = false;
                activeRuleIndex = -1;
                activeSettings = null;
                actor.SetEnemyRuleAnimation(-1, ObjectEnemyAnimatorPhase.None);
                BeginState(ObjectBrainState.Hit, Mathf.Max(0.05f, Data.hit.hitStopSeconds));
            }
        }

        private void OnActorDied(ObjectActor2D deadActor)
        {
            audioController?.StopBehavior();
            EnsureRuleRuntimeState();
            if (Program != null && Program.rules != null)
            {
                for (int i = 0; i < Program.rules.Count; i++)
                {
                    ObjectAIRule rule = Program.rules[i];
                    if (rule == null || !rule.enabled ||
                        rule.when != ObjectAICondition.HealthReached ||
                        deadActor.CurrentHealth > Mathf.Max(0, rule.condition.healthValue) ||
                        (i < playedHealthReachedEffects.Length && playedHealthReachedEffects[i]))
                        continue;

                    if (effects != null)
                        effects.Play(rule.effect, rule.effectSettings, moveDirection);
                    if (audioController != null)
                    {
                        // HP 0 is handled synchronously by ObjectActor2D before another AI
                        // Update can enter this rule. Detach its condition cue so disabling
                        // the dead root in the same frame cannot cut it off. Only immediate
                        // removal actions are fulfilled by this death path; unrelated action
                        // cues (Attack, Follow, and so on) must not be played.
                        audioController.PlayDetachedOneShot(rule.conditionSound);
                        if (rule.action == ObjectAIAction.SelfDestruct ||
                            rule.action == ObjectAIAction.DestroySelf)
                            audioController.PlayDetachedOneShot(rule.actionSound);
                    }
                    if (i < playedHealthReachedEffects.Length)
                        playedHealthReachedEffects[i] = true;
                }
            }
            actor.SetEnemyRuleAnimation(-1, ObjectEnemyAnimatorPhase.None);
            BeginState(ObjectBrainState.Dead, 0f);
            StopHorizontalMovement();
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            HandlePlayerContact(collision != null ? collision.collider : null);
        }

        private void OnCollisionStay2D(Collision2D collision)
        {
            HandlePlayerContact(collision != null ? collision.collider : null);
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            HandlePlayerContact(other);
        }

        private void OnTriggerStay2D(Collider2D other)
        {
            HandlePlayerContact(other);
        }

        private void HandlePlayerContact(Collider2D other) => ApplyContact(other);

        private void PollPlayerBodyContact()
        {
            if (!BrainEnabled || IsDead || !body || !body.simulated || Time.timeScale <= 0f) return;
            // The solid pair no longer produces collision callbacks. Query the real
            // body shapes so AI contact conditions and configured damage still work.
            for (int i = 0; i < PhysicalActors.Count; i++)
            {
                var player = PhysicalActors[i];
                if (!player || player.Kind != ObjectKind.Player || player.IsDead ||
                    !player.gameObject.activeInHierarchy || !player.Body || !player.Body.simulated) continue;
                if (OverlapsSolidBody(player)) ApplyContact(player.BodyCollider);
            }
        }

        internal void ApplyContact(Collider2D other)
        {
            if (!BrainEnabled || other == null || actor == null || actor.IsDead || Data == null)
                return;
            ObjectActor2D otherActor = other.GetComponentInParent<ObjectActor2D>();
            if (otherActor == null || otherActor == actor || otherActor.Kind != ObjectKind.Player)
                return;

            contactUntil = Time.time + 0.1f;
            if (campaignCombat && (Reacting || Committed ||
                IsExposed || AnotherEnemyCommitted(otherActor))) return;
            if (Data.attack.contactDamage <= 0 || !contactTargetsThisStep.Add(otherActor))
                return;
            otherActor.TryReceiveDamage(new ObjectDamageRequest(
                Data.attack.contactDamage,
                gameObject,
                transform.position,
                Data.attack.targetInvulnerabilitySeconds,
                Data.attack.contactKnockback,
                ObjectDamageCause.Contact));
        }

        private void ClearTransientConditions()
        {
            onSpawnPending = false;
            enteredDetectionPending = false;
            targetLostPending = false;
            damagedPending = false;
            actionFinishedPending = false;
            allyAlertPending = false;
            targetDeadPending = false;
        }

        private static float RandomRange(Vector2 range)
        {
            return Random.Range(range.x, range.y);
        }

    private sealed class ActorEffects
    {
        private ObjectActor2D actor;
        private SpriteRenderer referenceRenderer;

        private static readonly Sprite[] ShapeSprites = new Sprite[7];
        private int spawnedEffectCount;

        public int SpawnedEffectCount => spawnedEffectCount;

        public ActorEffects(ObjectActor2D owner)
        {
            actor = owner;
            referenceRenderer = owner.SpriteRenderer;
        }
        private Transform transform => actor.transform;
        private bool enabled => actor && actor.isActiveAndEnabled;

        public void Configure(ObjectActor2D sourceActor, SpriteRenderer sourceRenderer)
        {
            actor = sourceActor;
            referenceRenderer = sourceRenderer;
            ResolveReferences();
        }

        public void Play(
            ObjectRuleEffect effect,
            ObjectRuleEffectParameters settings,
            float facingDirection = 1f)
        {
            if (!enabled || effect == ObjectRuleEffect.None || (actor && actor.ManagedWorld != null))
                return;
            settings = settings ?? new ObjectRuleEffectParameters();
            settings.Sanitize();
            spawnedEffectCount++;

            float facing = facingDirection >= 0f ? 1f : -1f;
            switch (effect)
            {
                case ObjectRuleEffect.AlertMark:
                    PlayAlertMark(settings);
                    break;
                case ObjectRuleEffect.ScanRing:
                    Pulse(ObjectFxShape.Ring, Vector2.zero, settings.primaryColor,
                        0.25f * settings.scale, 1.5f * settings.scale, settings.duration);
                    Pulse(ObjectFxShape.Ring, Vector2.zero, settings.secondaryColor,
                        0.1f * settings.scale, 1.05f * settings.scale, settings.duration * 0.7f);
                    break;
                case ObjectRuleEffect.TargetLock:
                    PlayTargetLock(settings);
                    break;
                case ObjectRuleEffect.EyeFlash:
                    Emit(ObjectFxShape.Diamond, Vector2.up * 0.35f, Vector2.zero,
                        new Vector2(0.1f, 0.08f) * settings.scale,
                        new Vector2(1.3f, 0.12f) * settings.scale,
                        settings.primaryColor, settings.duration, 0f, 0f);
                    break;
                case ObjectRuleEffect.SlashArc:
                    Emit(ObjectFxShape.Arc, Vector2.right * facing * 0.35f, Vector2.right * facing * 0.35f,
                        Vector2.one * 0.5f * settings.scale,
                        Vector2.one * 1.35f * settings.scale,
                        settings.primaryColor, settings.duration, -180f * facing, 0.2f);
                    Burst(ObjectFxShape.Star, Mathf.Max(3, settings.amount / 3),
                        settings.secondaryColor, settings.scale * 0.7f, settings.duration * 0.7f, facing);
                    break;
                case ObjectRuleEffect.HeavyImpact:
                    Pulse(ObjectFxShape.Ring, Vector2.down * 0.35f, settings.primaryColor,
                        0.15f * settings.scale, 1.8f * settings.scale, settings.duration);
                    Burst(ObjectFxShape.Diamond, settings.amount, settings.secondaryColor,
                        settings.scale, settings.duration, 0f, true);
                    break;
                case ObjectRuleEffect.DashTrail:
                    TrailSquares(settings, -facing);
                    break;
                case ObjectRuleEffect.MuzzleFlash:
                    PlayMuzzle(settings, facing, 0f);
                    break;
                case ObjectRuleEffect.TripleMuzzle:
                    PlayMuzzle(settings, facing, 0f);
                    PlayMuzzle(settings, facing, 0.25f);
                    PlayMuzzle(settings, facing, -0.25f);
                    break;
                case ObjectRuleEffect.Shockwave:
                    Pulse(ObjectFxShape.Ring, Vector2.down * 0.35f, settings.primaryColor,
                        0.2f * settings.scale, 2f * settings.scale, settings.duration);
                    Burst(ObjectFxShape.Diamond, settings.amount, settings.secondaryColor,
                        settings.scale, settings.duration, 0f, true);
                    break;
                case ObjectRuleEffect.LightningBurst:
                    Burst(ObjectFxShape.Star, settings.amount, settings.primaryColor,
                        settings.scale, settings.duration * 0.65f, 0f);
                    Burst(ObjectFxShape.Diamond, Mathf.Max(3, settings.amount / 2),
                        settings.secondaryColor, settings.scale * 0.7f, settings.duration, 0f);
                    break;
                case ObjectRuleEffect.FireBurst:
                    RisingBurst(ObjectFxShape.Circle, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale, settings.duration, 1.25f);
                    break;
                case ObjectRuleEffect.IceShards:
                    Burst(ObjectFxShape.Diamond, settings.amount, settings.primaryColor,
                        settings.scale, settings.duration, 0f);
                    Pulse(ObjectFxShape.Ring, Vector2.zero, settings.secondaryColor,
                        0.2f * settings.scale, 1.2f * settings.scale, settings.duration * 0.8f);
                    break;
                case ObjectRuleEffect.DarkSplash:
                    Burst(ObjectFxShape.Circle, settings.amount, settings.primaryColor,
                        settings.scale, settings.duration, 0f);
                    Burst(ObjectFxShape.Diamond, Mathf.Max(2, settings.amount / 3),
                        settings.secondaryColor, settings.scale * 0.6f, settings.duration * 1.2f, 0f);
                    break;
                case ObjectRuleEffect.SparkBurst:
                    Burst(ObjectFxShape.Star, settings.amount, settings.secondaryColor,
                        settings.scale * 0.8f, settings.duration * 0.6f, facing);
                    break;
                case ObjectRuleEffect.Glitch:
                    PlayGlitch(settings);
                    break;
                case ObjectRuleEffect.SmokeBurst:
                    RisingBurst(ObjectFxShape.Smoke, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale * 1.2f, settings.duration * 1.4f, 0.65f);
                    break;
                case ObjectRuleEffect.Portal:
                    PlayPortal(settings);
                    break;
                case ObjectRuleEffect.Materialize:
                    Implode(ObjectFxShape.Star, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale, settings.duration);
                    Pulse(ObjectFxShape.Ring, Vector2.zero, settings.primaryColor,
                        1.4f * settings.scale, 0.2f * settings.scale, settings.duration);
                    break;
                case ObjectRuleEffect.PixelScatter:
                    Burst(ObjectFxShape.Square, settings.amount, settings.primaryColor,
                        settings.scale, settings.duration * 1.3f, 0f);
                    break;
                case ObjectRuleEffect.Explosion:
                    Pulse(ObjectFxShape.Circle, Vector2.zero, settings.secondaryColor,
                        0.1f * settings.scale, 1.6f * settings.scale, settings.duration * 0.65f);
                    Burst(ObjectFxShape.Star, settings.amount, settings.primaryColor,
                        settings.scale, settings.duration, 0f);
                    break;
                case ObjectRuleEffect.Implosion:
                    Implode(ObjectFxShape.Diamond, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale * 1.3f, settings.duration);
                    break;
                case ObjectRuleEffect.SoulRise:
                    RisingBurst(ObjectFxShape.Circle, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale, settings.duration * 1.6f, 1.5f);
                    break;
                case ObjectRuleEffect.ShadowRise:
                    RisingBurst(ObjectFxShape.Smoke, settings.amount, settings.primaryColor,
                        settings.secondaryColor, settings.scale * 1.25f, settings.duration * 1.5f, 1.1f);
                    break;
                case ObjectRuleEffect.HealPulse:
                    Pulse(ObjectFxShape.Ring, Vector2.zero, settings.primaryColor,
                        0.25f * settings.scale, 1.5f * settings.scale, settings.duration);
                    RisingBurst(ObjectFxShape.Star, Mathf.Max(4, settings.amount / 2),
                        settings.primaryColor, settings.secondaryColor,
                        settings.scale * 0.65f, settings.duration, 0.8f);
                    break;
            }
        }

        private void ResolveReferences()
        {
            if (!referenceRenderer && actor) referenceRenderer = actor.SpriteRenderer;
        }

        private void PlayAlertMark(ObjectRuleEffectParameters settings)
        {
            Vector2 top = Vector2.up * (BoundsHeight * 0.65f + 0.3f);
            Emit(ObjectFxShape.Square, top + Vector2.up * 0.12f, Vector2.up * 0.25f,
                new Vector2(0.12f, 0.42f) * settings.scale,
                new Vector2(0.09f, 0.34f) * settings.scale,
                settings.primaryColor, settings.duration, 0f, 0.08f);
            Emit(ObjectFxShape.Circle, top + Vector2.down * 0.2f, Vector2.up * 0.25f,
                Vector2.one * 0.12f * settings.scale,
                Vector2.one * 0.08f * settings.scale,
                settings.secondaryColor, settings.duration, 0f, 0.08f);
        }

        private void PlayTargetLock(ObjectRuleEffectParameters settings)
        {
            float radius = 0.65f * settings.scale;
            for (int i = 0; i < 4; i++)
            {
                float angle = i * 90f;
                Vector2 direction = Quaternion.Euler(0f, 0f, angle) * Vector2.right;
                Emit(ObjectFxShape.Diamond, direction * radius, -direction * radius * 0.65f,
                    Vector2.one * 0.18f * settings.scale,
                    Vector2.one * 0.1f * settings.scale,
                    i % 2 == 0 ? settings.primaryColor : settings.secondaryColor,
                    settings.duration, 120f, 0f);
            }
        }

        private void PlayMuzzle(ObjectRuleEffectParameters settings, float facing, float vertical)
        {
            Vector2 direction = new Vector2(facing, vertical).normalized;
            Vector2 offset = direction * (BoundsWidth * 0.5f + 0.25f);
            Emit(ObjectFxShape.Star, offset, direction * 1.5f,
                Vector2.one * 0.5f * settings.scale,
                Vector2.one * 0.05f * settings.scale,
                settings.secondaryColor, settings.duration * 0.45f, 360f, 0f);
            Emit(ObjectFxShape.Diamond, offset, direction * 1.1f,
                new Vector2(0.75f, 0.12f) * settings.scale,
                new Vector2(0.1f, 0.03f) * settings.scale,
                settings.primaryColor, settings.duration * 0.5f, 0f, 0f);
        }

        private void TrailSquares(ObjectRuleEffectParameters settings, float direction)
        {
            int count = Mathf.Clamp(settings.amount, 3, 16);
            for (int i = 0; i < count; i++)
            {
                float offset = (i + 1f) / count;
                Vector2 position = new Vector2(direction * offset * BoundsWidth,
                    Random.Range(-0.35f, 0.35f) * BoundsHeight);
                Emit(ObjectFxShape.Square, position, Vector2.right * direction * 0.25f,
                    Vector2.one * Random.Range(0.08f, 0.2f) * settings.scale,
                    Vector2.zero,
                    Color.Lerp(settings.primaryColor, settings.secondaryColor, offset),
                    settings.duration * Random.Range(0.5f, 1f), Random.Range(-180f, 180f), 0f);
            }
        }

        private void PlayGlitch(ObjectRuleEffectParameters settings)
        {
            int count = Mathf.Clamp(settings.amount, 4, 24);
            Color[] colors =
            {
                settings.primaryColor,
                settings.secondaryColor,
                new Color(0.1f, 0.9f, 1f, 1f)
            };
            for (int i = 0; i < count; i++)
            {
                Vector2 offset = new Vector2(Random.Range(-BoundsWidth, BoundsWidth) * 0.55f,
                    Random.Range(-BoundsHeight, BoundsHeight) * 0.55f);
                Emit(ObjectFxShape.Square, offset,
                    Vector2.right * Random.Range(-1.5f, 1.5f),
                    new Vector2(Random.Range(0.12f, 0.45f), Random.Range(0.03f, 0.1f)) * settings.scale,
                    Vector2.zero, colors[i % colors.Length],
                    settings.duration * Random.Range(0.35f, 1f), 0f, 0f);
            }
        }

        private void PlayPortal(ObjectRuleEffectParameters settings)
        {
            Pulse(ObjectFxShape.Ring, Vector2.zero, settings.primaryColor,
                1.4f * settings.scale, 0.45f * settings.scale, settings.duration);
            int count = Mathf.Clamp(settings.amount, 4, 20);
            for (int i = 0; i < count; i++)
            {
                float angle = 360f * i / count;
                Vector2 direction = Quaternion.Euler(0f, 0f, angle) * Vector2.right;
                Emit(ObjectFxShape.Diamond, direction * settings.scale,
                    Vector2.Perpendicular(direction) * 1.2f,
                    Vector2.one * 0.12f * settings.scale,
                    Vector2.one * 0.02f,
                    Color.Lerp(settings.primaryColor, settings.secondaryColor, (float)i / count),
                    settings.duration, 240f, 0.18f);
            }
        }

        private void Pulse(
            ObjectFxShape shape,
            Vector2 offset,
            Color color,
            float startScale,
            float endScale,
            float duration)
        {
            Emit(shape, offset, Vector2.zero,
                Vector2.one * startScale,
                Vector2.one * endScale,
                color, duration, 0f, 0f);
        }

        private void Burst(
            ObjectFxShape shape,
            int amount,
            Color color,
            float scale,
            float duration,
            float directionBias,
            bool groundBiased = false)
        {
            int count = Mathf.Clamp(amount, 1, 32);
            for (int i = 0; i < count; i++)
            {
                Vector2 direction = Random.insideUnitCircle;
                if (groundBiased)
                    direction.y = Mathf.Abs(direction.y) + 0.2f;
                if (Mathf.Abs(directionBias) > 0.01f)
                    direction.x += directionBias * 0.7f;
                direction = direction.sqrMagnitude > 0.001f ? direction.normalized : Vector2.up;
                float particleScale = Random.Range(0.08f, 0.23f) * scale;
                Emit(shape, Vector2.zero, direction * Random.Range(0.6f, 2.2f) * scale,
                    Vector2.one * particleScale,
                    Vector2.one * particleScale * 0.15f,
                    color, duration * Random.Range(0.65f, 1.15f),
                    Random.Range(-360f, 360f), Random.Range(0f, 0.18f));
            }
        }

        private void RisingBurst(
            ObjectFxShape shape,
            int amount,
            Color first,
            Color second,
            float scale,
            float duration,
            float riseSpeed)
        {
            int count = Mathf.Clamp(amount, 1, 32);
            for (int i = 0; i < count; i++)
            {
                Vector2 offset = new Vector2(Random.Range(-0.45f, 0.45f) * BoundsWidth,
                    Random.Range(-0.45f, 0.2f) * BoundsHeight);
                Vector2 velocity = new Vector2(Random.Range(-0.35f, 0.35f),
                    Random.Range(0.45f, 1.2f) * riseSpeed);
                float particleScale = Random.Range(0.12f, 0.3f) * scale;
                Emit(shape, offset, velocity,
                    Vector2.one * particleScale,
                    Vector2.one * particleScale * Random.Range(0.7f, 1.6f),
                    Color.Lerp(first, second, Random.value),
                    duration * Random.Range(0.7f, 1.2f),
                    Random.Range(-90f, 90f), 0.12f);
            }
        }

        private void Implode(
            ObjectFxShape shape,
            int amount,
            Color first,
            Color second,
            float scale,
            float duration)
        {
            int count = Mathf.Clamp(amount, 1, 32);
            for (int i = 0; i < count; i++)
            {
                Vector2 offset = Random.insideUnitCircle.normalized * Random.Range(0.7f, 1.5f) * scale;
                Vector2 velocity = -offset / Mathf.Max(0.1f, duration);
                float particleScale = Random.Range(0.08f, 0.2f) * scale;
                Emit(shape, offset, velocity,
                    Vector2.one * particleScale,
                    Vector2.one * particleScale * 0.15f,
                    Color.Lerp(first, second, Random.value), duration,
                    Random.Range(-240f, 240f), 0.08f);
            }
        }

        private void Emit(
            ObjectFxShape shape,
            Vector2 localOffset,
            Vector2 velocity,
            Vector2 startScale,
            Vector2 endScale,
            Color color,
            float duration,
            float spin,
            float wave)
        {
            var particle = new GameObject("2DObjectMakerFx_" + shape);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(particle,actor.gameObject.scene);
            particle.transform.position = (Vector2)transform.position + localOffset;
            var renderer = particle.AddComponent<SpriteRenderer>();
            renderer.sprite = GetShapeSprite(shape);
            renderer.color = color;
            renderer.sortingLayerID = referenceRenderer != null ? referenceRenderer.sortingLayerID : 0;
            renderer.sortingOrder = referenceRenderer != null ? referenceRenderer.sortingOrder + 10 : 10;
            TrackParticle(new OwnedFxParticle(renderer,
                velocity,
                startScale,
                endScale,
                color,
                Mathf.Max(0.1f, duration),
                spin,
                wave));
        }

        private float BoundsWidth => referenceRenderer != null && referenceRenderer.sprite != null
            ? Mathf.Max(0.5f, referenceRenderer.bounds.size.x)
            : 1f;

        private float BoundsHeight => referenceRenderer != null && referenceRenderer.sprite != null
            ? Mathf.Max(0.75f, referenceRenderer.bounds.size.y)
            : 1.5f;

        private static Sprite GetShapeSprite(ObjectFxShape shape)
        {
            int index = (int)shape;
            if (ShapeSprites[index] != null)
                return ShapeSprites[index];

            const int size = 32;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "2DObjectMakerFx_" + shape,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
            float radius = size * 0.45f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center.x;
                    float dy = y - center.y;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    bool filled;
                    float alpha = 1f;
                    switch (shape)
                    {
                        case ObjectFxShape.Ring:
                            filled = distance <= radius && distance >= radius * 0.7f;
                            break;
                        case ObjectFxShape.Square:
                            filled = Mathf.Abs(dx) <= radius * 0.78f && Mathf.Abs(dy) <= radius * 0.78f;
                            break;
                        case ObjectFxShape.Diamond:
                            filled = Mathf.Abs(dx) + Mathf.Abs(dy) <= radius;
                            break;
                        case ObjectFxShape.Star:
                            filled = Mathf.Abs(dx) <= 2.2f || Mathf.Abs(dy) <= 2.2f ||
                                     Mathf.Abs(dx - dy) <= 1.5f || Mathf.Abs(dx + dy) <= 1.5f;
                            filled &= distance <= radius;
                            break;
                        case ObjectFxShape.Arc:
                            float angle = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                            filled = distance <= radius && distance >= radius * 0.68f &&
                                     Mathf.Abs(angle) <= 105f;
                            break;
                        case ObjectFxShape.Smoke:
                            filled = distance <= radius;
                            alpha = Mathf.Clamp01(1f - distance / radius) * 0.75f;
                            break;
                        default:
                            filled = distance <= radius;
                            alpha = Mathf.Clamp01(radius - distance + 0.65f);
                            break;
                    }
                    byte a = filled ? (byte)Mathf.RoundToInt(alpha * 255f) : (byte)0;
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), size);
            sprite.name = texture.name + "_Sprite";
            sprite.hideFlags = HideFlags.HideAndDontSave;
            ShapeSprites[index] = sprite;
            return sprite;
        }
    }


        [Serializable]
        public sealed class InflictedAilment
        {
            public string effect;
            [Min(0)] public float seconds, enragedSeconds;
            public bool attackOnly;
            public InflictedAilment Clone() => (InflictedAilment)MemberwiseClone();
        }
        [SerializeField] public InflictedAilment ailment = new InflictedAilment();
        public enum SpecialTechnique { CrowDive, GunnerMine, BanditCharge, CaptainAlert, HeavyCharge, FortressRage }
        [Serializable]
        public sealed class SpecialAttackSettings
        {
            public bool enabled;
            public SpecialTechnique technique;
            [Min(.2f)] public float interval = 4;
            [Min(.1f)] public float warning = .42f;
            [Min(1)] public float dashSpeed = 8;
            public GameObject reinforcement, minePrefab;
            [Min(.2f)] public float fuse = 1.65f;
            [Min(.1f)] public float radius = 1.95f;
            [Min(1)] public int damage = 2;
            public SpecialAttackSettings Clone() => (SpecialAttackSettings)MemberwiseClone();
        }
        [SerializeField] public SpecialAttackSettings specialAttack = new SpecialAttackSettings();
        public sealed class SpecialMotor
        {
            private const float ChargeReach = 1.55f;
            private readonly SpecialAttackSettings rules;
            private SpecialTechnique technique => rules.technique;
            private GameObject gameObject => actor.gameObject;
            private Transform transform => actor.transform;
            private readonly EnemyActor2D actor;
            private readonly Func<ObjectActor2D> target;
            private readonly Func<bool> allowed;
            private readonly Func<Vector2> bounds;
            private readonly Func<GameObject, Vector2, ObjectActor2D> spawn;
            private readonly Action<string, GameObject> signal;
            private readonly List<SpecialMine> mines = new List<SpecialMine>();
            private float clock, motionTime, flightTime, direction;
            private bool signalled, struck, enragedAtWarning;
            private Vector2 aim;
            private ObjectActor2D guard;
            private bool Enraged => actor.CurrentHealthRatio <= .5f;
            internal bool OwnsAction => signalled || motionTime > 0f;
            internal bool InFlight => actor.boss && technique == SpecialTechnique.CrowDive &&
                motionTime > 0f && flightTime > 0f;
            internal bool IsWarning => signalled || InFlight;
            internal bool WarningEnraged => enragedAtWarning;
            internal float Progress
            {
                get
                {
                    float prep = Mathf.Clamp01(1f - clock / Mathf.Max(.01f, rules.warning));
                    if (!actor.boss || technique != SpecialTechnique.CrowDive) return prep;
                    return signalled ? .25f * prep : .25f + .75f * Mathf.Clamp01(1f - flightTime / .58f);
                }
            }
            private float ChargeDuration => enragedAtWarning ? .6f : .48f;
            internal float WarningReach
            {
                get
                {
                    if (!signalled || technique == SpecialTechnique.CaptainAlert ||
                        technique == SpecialTechnique.GunnerMine || technique == SpecialTechnique.FortressRage && !enragedAtWarning)
                        return 0f;
                    float distance = technique == SpecialTechnique.CrowDive
                        ? .58f * 2.2f + .36f * rules.dashSpeed : ChargeDuration * rules.dashSpeed;
                    float edge = direction > 0 ? Limits.y - actor.Body.position.x : actor.Body.position.x - Limits.x;
                    float reach = Mathf.Max(0, Mathf.Min(edge, distance + ChargeReach));
                    var wall = actor.RaycastTerrain(actor.Body.position, Vector2.right * direction, reach, actor.Data.movement.groundMask);
                    return wall ? wall.distance : reach;
                }
            }

            public SpecialMotor(EnemyActor2D member, SpecialAttackSettings rules, Func<ObjectActor2D> target, Func<bool> allowed, Func<Vector2> bounds, Func<GameObject, Vector2, ObjectActor2D> spawn, Action<string, GameObject> signal)
            {
                this.rules=rules; actor=member; this.target=target; this.allowed=allowed; this.bounds=bounds; this.spawn=spawn; this.signal=signal; clock=rules.interval;
                actor.Died+=OnDefeat;
            }

            public void Dispose()
            {
                if(actor) actor.Died-=OnDefeat;
                foreach (var mine in mines) if (mine.gameObject) UnityEngine.Object.Destroy(mine.gameObject);
                mines.Clear();
            }
            private ObjectActor2D Hero => target?.Invoke();
            private Vector2 Limits => bounds?.Invoke() ?? new Vector2(float.NegativeInfinity, float.PositiveInfinity);
            public void Tick()
            {
                for (int i=mines.Count-1; i>=0; i--)
                    if (!mines[i].gameObject) mines.RemoveAt(i); else mines[i].Tick();
            }

            private void OnDefeat(ObjectActor2D caller)
            {
                if (guard) { guard.gameObject.SetActive(false); UnityEngine.Object.Destroy(guard.gameObject); }
            }

            internal void Interrupt()
            {
                if (!OwnsAction) return;
                signalled = false;
                motionTime = flightTime = 0;
                actor.StopHorizontalMovement();
                clock = rules.interval;
            }

            public void PhysicsTick()
            {
                if (!rules.enabled || !actor || actor.IsDead || !Hero || Hero.IsDead)
                {
                    if (actor) Interrupt();
                    return;
                }
                if ((allowed != null && !allowed()) || !actor.Body.simulated || actor.hitStopRemaining > 0) return;
                Vector2 toHero = Hero.Body.position - actor.Body.position;
                float dt = Time.fixedDeltaTime;
                if (motionTime > 0)
                {
                    motionTime -= dt;
                    MoveAttack(toHero);
                    if (motionTime <= 0f) actor.RecoverFromSpecial();
                    return;
                }
                if (!signalled && Mathf.Abs(toHero.x) > 10f) return;
                clock -= dt;
                if (clock > rules.warning) return;
                if (!signalled)
                {
                    // Never cover a normal attack with a second warning. Once shown, the
                    // attack keeps its lane and phase even if the player crosses behind it.
                    if (actor.state is ObjectBrainState.AttackPrepare or ObjectBrainState.AttackActive or ObjectBrainState.AttackRecover)
                    {
                        clock = rules.warning;
                        return;
                    }
                    if (actor.campaignCombat && (actor.AnotherEnemyCommitted(Hero) || !actor.ClearLineTo(Hero)))
                    {
                        clock = rules.warning;
                        return;
                    }
                    if (technique == SpecialTechnique.CaptainAlert && guard && !guard.IsDead)
                    {
                        clock = rules.interval;
                        return;
                    }
                    enragedAtWarning = Enraged;
                    direction = toHero.x >= 0 ? 1 : -1;
                    aim = toHero.sqrMagnitude > 0 ? toHero.normalized : Vector2.right * direction;
                    actor.SetFacing(direction);
                    actor.StopHorizontalMovement();
                    if (actor.boss && technique == SpecialTechnique.CrowDive)
                        actor.MarkLanding(.58f * 2.2f, .58f * 2.2f + .36f * rules.dashSpeed + ChargeReach);
                    signal?.Invoke(technique == SpecialTechnique.CaptainAlert ? "Enemy.Alert" : "Enemy.BossTell",actor.gameObject);
                    signalled = true;
                    clock = rules.warning;
                    return;
                }
                if (clock > 0) return;
                signalled = false;
                clock = rules.interval * ((technique == SpecialTechnique.FortressRage || technique == SpecialTechnique.BanditCharge) && enragedAtWarning ? .62f : 1);
                actor.SetFacing(direction);
                switch (technique)
                {
                    case SpecialTechnique.GunnerMine:
                        PlaceMine();
                        break;
                    case SpecialTechnique.CaptainAlert:
                        if (!guard || guard.IsDead)
                            guard = spawn?.Invoke(rules.reinforcement, new Vector2(Mathf.Clamp(actor.Body.position.x - direction * 2, Limits.x, Limits.y), actor.Body.position.y + .45f));
                        break;
                    case SpecialTechnique.CrowDive:
                        struck = false;
                        flightTime = .58f;
                        motionTime = .94f;
                        break;
                    case SpecialTechnique.FortressRage:
                        if (!enragedAtWarning)
                        {
                            actor.LaunchProjectile(actor.Body.position + aim * .7f, aim * 5.5f, 1, .45f, .2f, 2, new Color(1,.52f,.18f));
                            break;
                        }
                        goto case SpecialTechnique.HeavyCharge;
                    default:
                    case SpecialTechnique.HeavyCharge:
                        struck = false; flightTime = 0; motionTime = ChargeDuration;
                        break;
                }
                if (motionTime <= 0f) actor.RecoverFromSpecial();
            }
            private void MoveAttack(Vector2 toHero)
            {
                var velocity = actor.Body.linearVelocity;
                if (technique == SpecialTechnique.CrowDive)
                {
                    flightTime -= Time.fixedDeltaTime;
                    if (flightTime > 0) velocity = new Vector2(direction * 2.2f, flightTime > .3f ? 4.2f : .4f);
                    else velocity = new Vector2(direction * rules.dashSpeed, -6.1f);
                }
                else velocity.x = direction * rules.dashSpeed;
                float roomLeft = direction > 0 ? Limits.y - actor.Body.position.x : actor.Body.position.x - Limits.x;
                velocity.x = direction * Mathf.Min(Mathf.Abs(velocity.x), Mathf.Max(0, roomLeft) / Time.fixedDeltaTime);
                actor.Body.linearVelocity = velocity;
                actor.SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, Mathf.Abs(velocity.x));
                float forward = toHero.x * direction;
                if (flightTime > 0 || struck || forward < 0 || forward > ChargeReach || Mathf.Abs(toHero.y) > 1.5f) return;
                if (actor.boss && technique == SpecialTechnique.CrowDive && !actor.InLandingLane(Hero.Body.position.x)) return;
                if (toHero.sqrMagnitude > .0001f && actor.RaycastTerrain(actor.Body.position, toHero.normalized,
                    toHero.magnitude, actor.Data.movement.groundMask)) return;
                struck = true;
                Hero.TryReceiveDamage(new ObjectDamageRequest(rules.damage,gameObject,actor.Body.position,.65f,.55f,ObjectDamageCause.Attack));
            }
            private void PlaceMine()
            {
                if (!rules.minePrefab) return;
                Vector2 point = Hero.Body.position;
                point.x = Mathf.Clamp(point.x, Limits.x, Limits.y);
                var ground = actor.RaycastTerrain(new Vector2(point.x,point.y+.6f),Vector2.down,12,actor.Data.movement.groundMask);
                if (!ground.collider) return;
                var mine = UnityEngine.Object.Instantiate(rules.minePrefab, ground.point+Vector2.up*.33f, Quaternion.identity, transform.parent);
                mines.Add(new SpecialMine(actor, mine, rules, target, allowed));
            }
        }

        private sealed class SpecialMine
        {
            [Min(.2f)] public float fuse = 1.65f;
            [Min(.1f)] public float radius = 1.95f;
            [Min(1)] public int damage = 2;
            public GameObject gameObject { get; private set; }
            private Transform transform => gameObject.transform;
            private readonly Func<ObjectActor2D> target;
            private readonly Func<bool> allowed;
            private ObjectActor2D Hero => target?.Invoke();
            private ObjectActor2D owner;
            private SpriteRenderer visual;
            private readonly LineRenderer perimeter;
            private float age;
            private bool exploded;
            public SpecialMine(EnemyActor2D source,GameObject instance,SpecialAttackSettings rules, Func<ObjectActor2D> target, Func<bool> allowed)
            {
                this.target=target;this.allowed=allowed;owner=source;gameObject=instance;visual=instance.GetComponent<SpriteRenderer>();
                fuse=rules.fuse;radius=rules.radius;damage=rules.damage;
                if (source.tellPrefab && source.tellPrefab.TryGetComponent<LineRenderer>(out var line))
                {
                    perimeter = Instantiate(line, transform);
                    perimeter.name = "Mine radius";
                    perimeter.useWorldSpace = perimeter.loop = perimeter.enabled = true;
                    perimeter.positionCount = 48;
                    perimeter.startWidth = perimeter.endWidth = .045f;
                    for (int i = 0; i < perimeter.positionCount; i++)
                    {
                        float angle = i * (2 * Mathf.PI / perimeter.positionCount);
                        perimeter.SetPosition(i, transform.position + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * radius);
                    }
                    perimeter.startColor = perimeter.endColor = new Color(1, .73f, .26f, .4f);
                }
            }

            public void Tick()
            {
                if (!owner || owner.IsDead) { UnityEngine.Object.Destroy(gameObject); return; }
                if ((allowed != null && !allowed()) || !Hero || Hero.IsDead) return;
                age += Time.deltaTime;
                float t = Mathf.Clamp01(age/fuse);
                if (!exploded)
                {
                    float pulse = (Mathf.Sin(age*(12+t*16))+1)*.5f;
                    if (perimeter)
                        perimeter.startColor = perimeter.endColor = new Color(1, .73f - .55f * t, .16f, .36f + t * .33f + pulse * .25f);
                    visual.color = Color.Lerp(Color.white,new Color(1,.28f,.10f),pulse*t);
                    transform.localScale = Vector3.one*(.61f+.1f*pulse);
                    if (age < fuse) return;
                    exploded = true;
                    if (perimeter) perimeter.enabled = false;
                    if (Vector2.Distance(Hero.transform.position,transform.position) <= radius)
                        Hero.TryReceiveDamage(new ObjectDamageRequest(damage,owner.gameObject,transform.position,.65f,.8f,ObjectDamageCause.Attack));
                }
                float burst = (age-fuse)/.18f;
                visual.color = new Color(1,.70f,.15f,1-Mathf.Clamp01(burst));
                transform.localScale = Vector3.one*Mathf.Lerp(1,2.3f,burst);
                if (burst>=1) UnityEngine.Object.Destroy(gameObject);
            }
        }


        [SerializeField] public GameObject tellPrefab;
        public sealed partial class TellMotor
        {
            public LineRenderer stroke;
            public Color ready = new Color(1f,.74f,.22f,.9f), imminent = new Color(1f,.95f,.77f);
            private EnemyActor2D brain;
            private ObjectActor2D actor;
            private readonly Action<string,GameObject> signal;
            private Transform transform => stroke.transform;
            private bool shown;
            private LineRenderer lane;
            private static float lastSignal;

            public TellMotor(EnemyActor2D enemy,LineRenderer line,Action<string,GameObject> signal)
            {
                this.signal=signal; actor=enemy; stroke=line;
                brain=actor.GetComponent<EnemyActor2D>();
            }
            public bool Alive => stroke && actor;
            internal void Hide()
            {
                if (stroke) stroke.enabled = false;
                if (lane) lane.enabled = false;
                if (branches) branches.enabled = false;
                shown = false;
            }
            public void Draw()
            {
                if (branches) branches.enabled = false;
                if (brain && brain.UsingField) { Hide(); return; }
                if (brain && brain.boss && brain.BrainEnabled && brain.IsTelegraphing &&
                    (brain.TelegraphPattern == ObjectAttackPattern.LeapStrike ||
                     brain.Special?.IsWarning == true && brain.specialAttack.technique == SpecialTechnique.CrowDive))
                {
                    DrawLanding();
                    return;
                }
                if (brain && brain.boss && brain.BrainEnabled && !brain.IsDead &&
                    brain.state == ObjectBrainState.AttackActive)
                {
                    if (brain.activeAttackPattern == ObjectAttackPattern.SniperBeam) DrawBeam();
                    else if (Ranged(brain.activeAttackPattern)) Hide();
                    else DrawSweep();
                    return;
                }
                if (brain && brain.campaignCombat && brain.BrainEnabled && brain.IsExposed)
                {
                    DrawOpening();
                    return;
                }
                bool special = brain.Special?.IsWarning == true;
                bool winding = actor && !actor.IsDead && brain && brain.BrainEnabled &&
                    (special || brain.State == ObjectBrainState.AttackPrepare && brain.ActiveRule != null);
                if (!winding) { Hide(); return; }
                if (!shown && !special)
                {
                    var pattern = brain.activeAttackPattern;
                    if ((pattern == ObjectAttackPattern.HeavySmash || pattern == ObjectAttackPattern.Charge) &&
                        actor.SpriteRenderer && actor.SpriteRenderer.isVisible && Time.unscaledTime - lastSignal > .36f)
                    {
                        lastSignal = Time.unscaledTime;
                        signal?.Invoke("Enemy.HeavyTell",actor.gameObject);
                    }
                }
                shown = true;
                int face = actor.IsFacingRight ? 1 : -1;
                float phase = brain.TelegraphProgress;
                Bounds bounds = actor.BodyCollider.bounds;
                transform.position = bounds.center + new Vector3(face * (bounds.extents.x + .12f), bounds.extents.y * .52f, 0);
                transform.localScale = new Vector3(face * (.85f + .55f * phase), 1.05f, 1);
                Color startTint = brain.boss ? new Color(1f,.29f,.18f) : ready;
                stroke.startColor = stroke.endColor = Color.Lerp(startTint,imminent,phase*phase);
                stroke.enabled = true;
                float reach = special ? brain.Special.WarningReach : brain.campaignCombat ?
                    brain.StrikeReach + brain.travelLeft : 0f;
                if (reach < .4f)
                {
                    if (lane) lane.enabled = false;
                    return;
                }
                bool shot = !special && Ranged(brain.activeAttackPattern);
                bool beam = !special && brain.boss && brain.activeAttackPattern == ObjectAttackPattern.SniperBeam;
                bool pulse = !special && brain.activeAttackPattern == ObjectAttackPattern.AreaPulse;
                Vector3 start = beam ? (Vector3)brain.beamOrigin : shot ? bounds.center :
                    new Vector3(bounds.center.x, bounds.min.y + .15f, 0);
                var direction = new Vector3(face, shot ? brain.shotSlope : 0f, 0f);
                if (!special && !beam)
                {
                    var wall = brain.RaycastTerrain(start, direction.normalized, reach * direction.magnitude,
                        brain.Data.movement.groundMask);
                    if (wall) reach = wall.distance / direction.magnitude;
                }
                var end = beam ? (Vector3)brain.BeamEnd : start + direction * reach;
                if (shot && brain.boss && brain.activeAttackPattern == ObjectAttackPattern.TripleProjectile)
                    DrawFan(start, phase);
                if (pulse) start -= direction * reach;
                if (!special && brain.activeAttackPattern == ObjectAttackPattern.HeavySmash)
                {
                    // Mark the whole floor span. The falling arrow stays within that span.
                    var impact = end - direction * Mathf.Min(.24f, reach * .5f);
                    var tip = impact + Vector3.up * (.09f + (1 - phase) * .33f);
                    ShowLine(8);
                    lane.SetPosition(0, start);
                    lane.SetPosition(1, end);
                    lane.SetPosition(2, impact);
                    lane.SetPosition(3, impact + Vector3.up * .74f);
                    lane.SetPosition(4, tip);
                    lane.SetPosition(5, tip + new Vector3(-.14f, .14f, 0));
                    lane.SetPosition(6, tip);
                    lane.SetPosition(7, tip + new Vector3(.14f, .14f, 0));
                }
                else
                {
                    ShowLine(5);
                    lane.SetPosition(0, start);
                    lane.SetPosition(1, end);
                    lane.SetPosition(2, end + new Vector3(-face * .22f, .11f, 0));
                    lane.SetPosition(3, end);
                    lane.SetPosition(4, end + new Vector3(-face * .22f, -.11f, 0));
                }
                lane.startColor = new Color(1, .42f, .1f, .19f + phase * .4f);
                lane.endColor = Color.Lerp(startTint, imminent, phase * phase);
                lane.widthMultiplier = shot ? .28f + phase * .38f : .6f + phase * .56f;
            }

            private void ShowLine(int points)
            {
                if (!lane)
                {
                    lane = Instantiate(stroke, actor.transform);
                    lane.name = "Charge warning";
                    lane.useWorldSpace = true;
                    lane.transform.localScale = Vector3.one;
                }
                if (lane.positionCount != points) lane.positionCount = points;
                lane.enabled = true;
            }

            private void DrawOpening()
            {
                shown = false;
                stroke.enabled = false;
                ShowLine(3);
                Bounds bounds = actor.BodyCollider.bounds;
                float fade = Mathf.Clamp01(brain.ExposureRemaining / .18f);
                var tip = new Vector3(bounds.center.x, bounds.max.y + .17f + .07f * fade, 0);
                lane.SetPosition(0, tip + new Vector3(-.14f, .11f, 0));
                lane.SetPosition(1, tip);
                lane.SetPosition(2, tip + new Vector3(.14f, .11f, 0));
                lane.startColor = lane.endColor = new Color(.24f, 1f, .82f, fade);
                lane.widthMultiplier = brain.boss ? 1.35f : .94f;
                if (brain.boss && brain.counterRecoil > 0f) DrawCounterBreak(bounds);
            }
        }

        // These effects may outlive their shooter. They still execute in this component's
        // implementation, with no extra behaviour component or AllinOneManager dependency.
        private static readonly List<EnemyProjectile> flyingProjectiles = new List<EnemyProjectile>();
        private static readonly List<OwnedFxParticle> flyingParticles = new List<OwnedFxParticle>();
        private static bool effectLoopInstalled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetEffectLoop()
        {
            foreach (var shot in flyingProjectiles) shot.Dispose();
            foreach (var particle in flyingParticles) particle.Dispose();
            flyingProjectiles.Clear();flyingParticles.Clear();
            var loop=UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
            RemoveEffectLoop(ref loop);
            UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);
            effectLoopInstalled=false;
        }
        private static void RemoveEffectLoop(ref UnityEngine.LowLevel.PlayerLoopSystem loop)
        {
            if (loop.subSystemList==null) return;
            var children=new List<UnityEngine.LowLevel.PlayerLoopSystem>();
            foreach (var child in loop.subSystemList)
            {
                if (child.type==typeof(EnemyActor2D)) continue;
                var retained=child;RemoveEffectLoop(ref retained);children.Add(retained);
            }
            loop.subSystemList=children.ToArray();
        }
        private static void EnsureEffectLoop()
        {
            if(effectLoopInstalled) return;
            var loop=UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
            for(int i=0;i<loop.subSystemList.Length;i++)
            {
                if(loop.subSystemList[i].type!=typeof(UnityEngine.PlayerLoop.Update)) continue;
                var children=new List<UnityEngine.LowLevel.PlayerLoopSystem>(loop.subSystemList[i].subSystemList);
                children.Add(new UnityEngine.LowLevel.PlayerLoopSystem {type=typeof(EnemyActor2D),updateDelegate=TickOwnedEffects});
                loop.subSystemList[i].subSystemList=children.ToArray();
                UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(loop);effectLoopInstalled=true;return;
            }
        }
        private static void TickOwnedEffects()
        {
            if (Time.timeScale <= 0f) return;
            for(int i=flyingProjectiles.Count-1;i>=0;i--) if(!flyingProjectiles[i].Tick()) flyingProjectiles.RemoveAt(i);
            for(int i=flyingParticles.Count-1;i>=0;i--) if(!flyingParticles[i].Tick()) flyingParticles.RemoveAt(i);
        }
        private static void TrackParticle(OwnedFxParticle particle)
        {
            flyingParticles.Add(particle);EnsureEffectLoop();
        }
        private void LaunchProjectile(Vector2 position,Vector2 velocity,int damage,float invulnerability,float knockback,float lifetime,Color color)
        {
            flyingProjectiles.Add(new EnemyProjectile(this,position,velocity,damage,invulnerability,knockback,lifetime,color));
            EnsureEffectLoop();
        }

        private sealed class EnemyProjectile
        {
            private static readonly Sprite[] sprites = new Sprite[(int)ShotTone.Thorn + 1];
            private readonly ObjectActor2D owner;
            private readonly GameObject instance;
            private readonly Rigidbody2D projectileBody;
            private readonly Vector2 velocity;
            private readonly int damage;
            private readonly float invulnerability,knockback,expires;
            private readonly LayerMask terrain;
            private readonly List<RaycastHit2D> hits = new List<RaycastHit2D>(8);
            private readonly HashSet<ObjectActor2D> contacted=new HashSet<ObjectActor2D>();
            public EnemyProjectile(ObjectActor2D owner,Vector2 position,Vector2 velocity,int damage,float invulnerability,float knockback,float lifetime,Color color)
            {
                this.owner=owner;this.velocity=velocity;this.damage=Mathf.Max(0,damage);
                terrain=owner.Data.movement.groundMask;
                this.invulnerability=Mathf.Max(0,invulnerability);this.knockback=Mathf.Max(0,knockback);expires=Time.time+Mathf.Max(.1f,lifetime);
                instance=new GameObject(owner.name+"_Projectile");instance.transform.position=position;
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance,owner.gameObject.scene);
                // Shots outlive their shooters, but not the room or board section.
                if (owner is EnemyActor2D { UsesCampaignCombat: true })
                    instance.transform.SetParent(owner.transform.parent, true);
                var renderer=instance.AddComponent<SpriteRenderer>();
                renderer.sprite=GetProjectileSprite(owner is EnemyActor2D enemy ? enemy.Ammunition : ShotTone.Ember);
                renderer.color=color;
                renderer.sortingOrder=owner.SpriteRenderer ? owner.SpriteRenderer.sortingOrder+2 : 2;
                instance.transform.right=velocity.normalized;
                projectileBody=instance.AddComponent<Rigidbody2D>();projectileBody.bodyType=RigidbodyType2D.Kinematic;
                projectileBody.gravityScale=0;projectileBody.collisionDetectionMode=CollisionDetectionMode2D.Continuous;
                var collider=instance.AddComponent<CircleCollider2D>();collider.radius=.16f;collider.isTrigger=true;
                if(owner.BodyCollider) Physics2D.IgnoreCollision(collider,owner.BodyCollider,true);
            }
            public void Dispose() { if(instance) UnityEngine.Object.Destroy(instance); }
            public bool Tick()
            {
                if(!instance) return false;
                if(!instance.activeInHierarchy || Time.time>=expires) { Dispose();return false; }
                Vector2 delta=velocity*Time.deltaTime;
                Physics2D.CircleCast(projectileBody.position,.16f,delta.normalized,ContactFilter2D.noFilter,hits,delta.magnitude);
                foreach(var hit in hits)
                {
                    if(!hit.collider) continue;
                    var candidate=hit.collider.GetComponentInParent<ObjectActor2D>();
                    if (!candidate && !hit.collider.isTrigger && (terrain.value & (1 << hit.collider.gameObject.layer)) != 0)
                    { Dispose(); return false; }
                    if(!candidate || candidate==owner || candidate.IsDead || candidate.Kind!=ObjectKind.Player || !contacted.Add(candidate)) continue;
                    Vector2 sourcePosition=projectileBody.position;
                    if(candidate.TryReceiveDamage(new ObjectDamageRequest(damage,owner ? owner.gameObject : instance,sourcePosition,invulnerability,knockback,ObjectDamageCause.Attack)))
                    { Dispose();return false; }
                }
                projectileBody.position+=delta;return true;
            }

            private static Sprite GetProjectileSprite(ShotTone tone)
            {
                if(sprites[(int)tone]) return sprites[(int)tone];
                // The bright core matches the .16 m collision radius. A softer tapered tail
                // indicates the incoming direction without enlarging the apparent danger area.
                const int width = 64, height = 32;
                const float radius = 10f;
                var texture=new Texture2D(width,height,TextureFormat.RGBA32,false) {name="Enemy Projectile",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
                var pixels=new Color32[width*height];
                var center = new Vector2(47, 16);
                var ember = Tone(tone);
                var rim = tone == ShotTone.Ember ? new Color(.53f, .09f, .05f) :
                    Color.Lerp(new Color(.11f, .04f, .13f), ember, .29f);
                var core = new Color(1f, .98f, .79f);
                for(int y=0;y<height;y++) for(int x=0;x<width;x++)
                {
                    Vector2 p = new Vector2(x + .5f, y + .5f) - center;
                    float r = p.magnitude / radius;
                    float trail = Mathf.Clamp01(1f + p.x / center.x);
                    float tail = p.x < 0 ? Mathf.Clamp01(trail - Mathf.Abs(p.y) / radius) : 0f;
                    Color col = r < .84f ? Color.Lerp(core, ember, Mathf.Pow(r * 1.3f, 3)) :
                        r < 1f ? rim : ember;
                    col.a = r < 1f ? 1f : Mathf.Max(.4f * Mathf.Clamp01((1.55f - r) * 2), tail * .83f);
                    pixels[y*width+x]=col;
                }
                texture.SetPixels32(pixels);texture.Apply(false,true);
                var sprite=Sprite.Create(texture,new Rect(0,0,width,height),new Vector2(center.x / width, .5f),radius / .16f,0,SpriteMeshType.FullRect);
                sprite.name="Enemy Projectile Sprite";sprite.hideFlags=HideFlags.HideAndDontSave;
                return sprites[(int)tone]=sprite;
            }
        }

        private sealed class OwnedFxParticle
        {
            private readonly SpriteRenderer renderer;
            private readonly Vector2 velocity,startScale,endScale;
            private readonly Color startColor;
            private readonly float duration,spin,wave,started;
            public OwnedFxParticle(SpriteRenderer renderer,Vector2 velocity,Vector2 startScale,Vector2 endScale,Color color,float duration,float spin,float wave)
            {
                this.renderer=renderer;this.velocity=velocity;this.startScale=startScale;this.endScale=endScale;startColor=color;
                this.duration=Mathf.Max(.05f,duration);this.spin=spin;this.wave=wave;started=Time.time;
                renderer.transform.localScale=new Vector3(startScale.x,startScale.y,1);
            }
            public void Dispose() { if(renderer) UnityEngine.Object.Destroy(renderer.gameObject); }
            public bool Tick()
            {
                if(!renderer) return false;
                float t=Mathf.Clamp01((Time.time-started)/duration);
                var transform=renderer.transform;
                Vector2 perpendicular=velocity.sqrMagnitude>.001f ? Vector2.Perpendicular(velocity.normalized) : Vector2.right;
                transform.position+=(Vector3)((velocity+perpendicular*Mathf.Sin(t*Mathf.PI*2)*wave)*Time.deltaTime);
                transform.Rotate(0,0,spin*Time.deltaTime);
                Vector2 scale=Vector2.Lerp(startScale,endScale,t);transform.localScale=new Vector3(scale.x,scale.y,1);
                var color=startColor;color.a*=1-t;renderer.color=color;
                if(t>=1) { Dispose();return false; } return true;
            }
        }

    }
}
