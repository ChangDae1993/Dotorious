using System;
using System.Collections.Generic;
using JYW.FrameWork;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JYW.Game.ObjectMaker
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed class PlayerActor2D : ObjectActor2D
    {
        private LoadoutMotor loadout;
        public LoadoutMotor Loadout => loadout ??= new LoadoutMotor(this);
        private MobilityMotor mobility;
        private StatusMotor statusMotor;
        private FootstepMotor footstepMotor;
        public MobilityMotor Mobility => mobility ??= new MobilityMotor(this, () => ActionAllowed == null || ActionAllowed());
        public StatusMotor Status => statusMotor ??= new StatusMotor(this, () => ActionAllowed == null || ActionAllowed());
        public FootstepMotor Footsteps => footstepMotor ??= new FootstepMotor(this,
            (signal, source) => GameSignal?.Invoke(signal, source));
        protected override void OnDestroy()
        {
            statusMotor?.Dispose();
            base.OnDestroy();
        }

        private CombatMotor combat;
        private TerrainContact terrainContact;
        public Func<bool> ActionAllowed { get; set; }
        public Action<string, GameObject> GameSignal { get; set; }
        public Vector2? TravelBounds { get; set; }
        public float DeathBelow { get; set; } = float.NegativeInfinity;
        public CombatMotor Combat => combat ??= new CombatMotor(this,
            () => ActionAllowed == null || ActionAllowed(), (signal, source) => GameSignal?.Invoke(signal, source));
        public OpeningMotor Opening { get; private set; }

        public void ConfigureOpening(OpeningSettings settings, Action moved, Action dashed)
        {
            combat?.Dispose(); combat = null;
            Opening = new OpeningMotor(this, settings, moved, dashed,
                (signal, source) => GameSignal?.Invoke(signal, source));
            if (Body) Body.bodyType = RigidbodyType2D.Kinematic;
        }

        private void LateUpdate()
        {
            TickSkillFlipbooks();
            if (Opening != null) Opening.DrawMotion();
            else { combat?.DrawMotion(); Footsteps.Tick(); }
        }

        private enum LocomotionSoundState
        {
            None,
            Walk,
            Run
        }

        private enum AttackPhase
        {
            None,
            InputDelay,
            Active,
            Recovery
        }

        private ObjectActor2D actor => this;
        protected override ObjectKind? PrefabKind => ObjectKind.Player;
        private Rigidbody2D body => Body;
        private Collider2D bodyCollider => BodyCollider;
        [SerializeField] private Transform groundProbe;
        private ActorAudio audioController => Playback;

        private readonly HashSet<ObjectActor2D> damagedThisStep = new HashSet<ObjectActor2D>();
        private readonly List<Collider2D> attachedColliders = new List<Collider2D>();
        private float moveInput;
        private bool runInput;
        private bool grounded;
        private bool wasGrounded;
        private bool jumpAscending;
        private readonly RaycastHit2D[] floorHits = new RaycastHit2D[32];
        private AttackPhase attackPhase;
        private int attackIndex = -1;
        private int comboStep = -1;
        private bool queuedCombo;
        private float attackStepStartedAt;
        private float phaseEndsAt;
        private float[] nextAttackAt = Array.Empty<float>();
        private float hitLockUntil;
        private LocomotionSoundState locomotionSoundState;
        private float attackDirection = 1f;
        private GameObject skillVisual;
        private Vector2 lastDashPosition;
        private readonly RaycastHit2D[] dashObstacles = new RaycastHit2D[32];

        public bool IsGrounded => Opening != null ? Opening.IsGrounded : grounded;
        public RaycastHit2D GroundHit { get; private set; }
        public bool IsAttacking => attackPhase != AttackPhase.None;
        public int CurrentAttackIndex => attackIndex;
        public int CurrentComboStep => comboStep;
        public float MoveInput => moveInput;
        public bool IsRunning => Opening != null ? Opening.IsRunning : runInput && Mathf.Abs(moveInput) > 0.001f &&
                                 Settings != null && Settings.runKey != Key.None;

        private ObjectPlayerSettings Settings => Data != null ? Data.player : null;
        private bool controlsEnabled = true;
        public bool ControlsEnabled
        {
            get => controlsEnabled;
            set
            {
                if (controlsEnabled == value) return;
                controlsEnabled = value;
                if (!value)
                {
                    moveInput = 0f;
                    runInput = false;
                    CancelAttack();
                    StopLocomotionSound();
                    if (body) body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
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
            EnsureRuntimeArrays();
            _ = Status;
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
            RefreshGrounded();
        }

        protected override void OnDisable()
        {
            ClearProjectiles();
            mobility?.EndBoardTravel(false);
            combat?.Dispose();
            base.OnDisable();
            if (IsAttacking && Settings != null && attackIndex >= 0 && attackIndex < Settings.attacks.Count &&
                Settings.attacks[attackIndex].pattern == ObjectPlayerAttackPattern.Dash && body != null)
                body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            if (actor != null)
            {
                actor.Damaged -= OnActorDamaged;
                actor.Died -= OnActorDied;
            }
            StopLocomotionSound();
            CancelAttack();
        }

        protected override void OnValidate()
        {
            base.OnValidate();
            ResolveReferences();
        }

        private void Update()
        {
            TickManagedBlink();
            Status.Tick();
            loadout?.Tick();
            if (Opening != null) { Opening.Tick(); return; }
            Combat.PrepareBindings();
            Tick();
            Combat.Tick();
        }

        internal void Tick()
        {
            if (!ControlsEnabled || (ActionAllowed != null && !ActionAllowed()) || actor == null || actor.IsDead || Settings == null || Time.timeScale <= 0f)
                return;

            RefreshGrounded();
            ReadKeyboardInput();
            TickAttack();

            if (!IsAttacking && Time.time >= hitLockUntil)
                UpdateLocomotionAnimation();
        }

        private void FixedUpdate()
        {
            RefreshActorBodyCollisions();
            TickProjectiles();
            if (Opening != null) { Opening.PhysicsTick(); return; }
            if (mobility != null && mobility.IsTraveling) { mobility.PhysicsTick(); return; }
            PhysicsTick();
            Combat.PhysicsTick();
            (terrainContact ??= new TerrainContact(this)).PhysicsTick();
            EnforceTravelLimits();
        }

        private void EnforceTravelLimits()
        {
            if (!Body || IsDead || Opening != null || (mobility != null && mobility.IsTraveling) ||
                (ActionAllowed != null && !ActionAllowed())) return;
            if (Body.position.y < DeathBelow) { ForceDeath(); return; }
            if (TravelBounds.HasValue)
            {
                var bounds = TravelBounds.Value;
                float x = Mathf.Clamp(Body.position.x, bounds.x, bounds.y);
                if (!Mathf.Approximately(x, Body.position.x)) Body.position = new Vector2(x, Body.position.y);
            }
        }

        internal void PhysicsTick()
        {
            if (!ControlsEnabled || (ActionAllowed != null && !ActionAllowed()) || IsDead || Time.timeScale <= 0f) return;
            ApplyHorizontalMovement();
            FollowGround();
            if (IsAttacking && Settings.attacks[attackIndex].pattern == ObjectPlayerAttackPattern.Dash && attackPhase == AttackPhase.Active)
                TickSkill(Settings.attacks[attackIndex]);
        }

        public void ConfigureControls(Transform sourceGroundProbe)
        {
            groundProbe = sourceGroundProbe;
            ResolveReferences();
        }

        public void SetMoveInput(float horizontal)
        {
            moveInput = Mathf.Clamp(horizontal, -1f, 1f);
            if (Mathf.Abs(moveInput) > 0.001f && actor != null &&
                (!IsAttacking || Settings.attacks[attackIndex].pattern == ObjectPlayerAttackPattern.Melee))
                actor.SetFacing(moveInput);
            ApplyHorizontalMovement();
            if (!IsAttacking)
                UpdateLocomotionAnimation();
        }

        public void SetRunInput(bool running)
        {
            bool requested = running && Settings != null && Settings.runKey != Key.None;
            if (runInput == requested)
                return;

            runInput = requested;
            ApplyHorizontalMovement();
            if (!IsAttacking)
                UpdateLocomotionAnimation();
        }

        public bool TryJump()
        {
            if (!ControlsEnabled || (ActionAllowed != null && !ActionAllowed())) return false;
            if (actor == null || actor.IsDead || body == null || Settings == null || Time.timeScale <= 0f)
                return false;

            RefreshGrounded();
            if (!grounded)
                return false;

            body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
            body.AddForce(Vector2.up * Settings.jumpForce, ForceMode2D.Impulse);
            jumpAscending = true;
            grounded = false;
            GroundHit = default;
            wasGrounded = false;
            actor.SetLocomotionAnimation(Mathf.Abs(body.linearVelocity.x), false);
            actor.SetAnimatorTrigger(ObjectAnimatorGraph2D.JumpParameter);
            StopLocomotionSound();
            audioController?.PlayOneShot(Settings.jumpSound);
            actor.ManagedWorld?.Jump(actor);
            return true;
        }

        public bool TryStartAttack(int index)
        {
            if (!ControlsEnabled || (ActionAllowed != null && !ActionAllowed())) return false;
            EnsureRuntimeArrays();
            if (actor == null || actor.IsDead || Settings == null || Time.timeScale <= 0f ||
                Settings.attacks == null || index < 0 || index >= Settings.attacks.Count)
                return false;

            ObjectPlayerAttack attack = Settings.attacks[index];
            if (attack == null || attack.key == Key.None)
                return false;

            if (IsAttacking)
            {
                if (index != attackIndex || comboStep + 1 >= attack.comboSteps)
                    return false;

                float total = attack.inputDelaySeconds + attack.activeSeconds +
                              attack.recoverySeconds;
                float remaining = Mathf.Max(0f, total - (Time.time - attackStepStartedAt));
                if (remaining > attack.comboInputWindowSeconds)
                    return false;

                queuedCombo = true;
                return true;
            }

            if (index < nextAttackAt.Length && Time.time < nextAttackAt[index])
                return false;

            StartAttackStep(index, 0);
            TickAttack();
            return true;
        }

        public bool RefreshGrounded()
        {
            wasGrounded = grounded;
            if (body && body.linearVelocity.y <= 0f) jumpAscending = false;
            float reach = Settings != null ? ContactTolerance : 0f;
            if (wasGrounded && body && Settings != null)
                reach = Mathf.Max(reach, StepReach(body.linearVelocity.x * Time.fixedDeltaTime));
            RaycastHit2D contact = default;
            grounded = Settings != null && !jumpAscending &&
                TryFloor(LowestSolidCollider(), 0f, reach, out _, out contact);
            GroundHit = contact;

            if (actor != null)
            {
                float speed = body != null ? Mathf.Abs(body.linearVelocity.x) : 0f;
                actor.SetLocomotionAnimation(speed, grounded);
            }
            if (grounded && !wasGrounded && !IsAttacking)
                UpdateLocomotionAnimation(true);
            return grounded;
        }

        private float ContactTolerance => Mathf.Max(Physics2D.defaultContactOffset, Settings.groundCheckRadius * .25f);
        private float StepReach(float dx) => Mathf.Min(Settings.groundSnapDistance,
            ContactTolerance + Mathf.Abs(dx) * Mathf.Tan(Settings.maxGroundAngle * Mathf.Deg2Rad));

        private Collider2D LowestSolidCollider()
        {
            if (!body) return null;
            attachedColliders.Clear();
            body.GetAttachedColliders(attachedColliders, false);
            Collider2D lowest = null;
            for (int i = 0; i < attachedColliders.Count; i++)
            {
                Collider2D candidate = attachedColliders[i];
                if (candidate == null || !candidate.enabled || candidate.isTrigger)
                    continue;

                Bounds bounds = candidate.bounds;
                if (bounds.size.sqrMagnitude <= Mathf.Epsilon)
                    continue;
                if (!lowest || bounds.min.y < lowest.bounds.min.y) lowest = candidate;
            }
            return lowest;
        }

        private bool TryFloor(Collider2D foot, float dx, float reach, out float gap, out RaycastHit2D contact)
        {
            contact = default;
            gap = 0f;
            if (!foot) return false;
            var bounds = foot.bounds;
            float lift = Mathf.Max(Settings.groundCheckRadius, reach + .06f);
            var origin = new Vector2(bounds.center.x + dx, bounds.min.y + lift);
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(Settings.groundMask);
            int count;
            if (foot is CircleCollider2D || (foot is CapsuleCollider2D capsule && capsule.direction == CapsuleDirection2D.Vertical))
            {
                float radius = Mathf.Min(bounds.extents.x, bounds.extents.y);
                count = Physics2D.CircleCast(origin + Vector2.up * radius, radius, Vector2.down, filter, floorHits, lift + reach);
            }
            else
            {
                var size = new Vector2(Mathf.Max(.01f, bounds.size.x - .01f), .02f);
                count = Physics2D.BoxCast(origin + Vector2.up * .01f, size, 0, Vector2.down, filter, floorHits, lift + reach);
            }

            float minNormal = Mathf.Cos(Settings.maxGroundAngle * Mathf.Deg2Rad);
            float penetration = ContactTolerance + Mathf.Abs(dx) * Mathf.Tan(Settings.maxGroundAngle * Mathf.Deg2Rad);
            for (int i = 0; i < count; i++)
            {
                var hit = floorHits[i];
                var surface = hit.collider;
                float separation = hit.distance - lift;
                if (!surface || surface.attachedRigidbody == body || surface.GetComponentInParent<ObjectActor2D>() || hit.distance <= 0f ||
                    hit.normal.y < minNormal || separation < -penetration || Physics2D.GetIgnoreCollision(foot, surface)) continue;
                if (surface.usedByEffector && surface.TryGetComponent<PlatformEffector2D>(out var platform) && platform.useOneWay)
                {
                    Vector2 up = Quaternion.AngleAxis(platform.rotationalOffset, Vector3.forward) * platform.transform.up;
                    if (Vector2.Angle(up, hit.normal) > platform.surfaceArc * .5f) continue;
                }
                gap = separation;
                contact = hit;
                return true;
            }
            return false;
        }

        private void FollowGround()
        {
            if (!body || !actor || !groundProbe || Settings == null || !body.simulated || actor.IsDead) return;
            var velocity = body.linearVelocity;
            body.gravityScale = Settings.gravityScale * (velocity.y < -.01f && !grounded ? Settings.fallGravityMultiplier : 1f);
            if (jumpAscending || !grounded || Settings.groundSnapDistance <= 0f) return;
            if (Mathf.Abs(velocity.x) < .01f && velocity.y <= .01f) return;
            var foot = LowestSolidCollider();
            float dx = velocity.x * Time.fixedDeltaTime;
            // At an uphill stop the next step is zero, but the last step can still lift the body.
            bool stopping = dx == 0f && velocity.y > 0f && !IsAttacking && Time.time >= hitLockUntil;
            float reach = stopping ? Settings.groundSnapDistance : StepReach(dx);
            if (!TryFloor(foot, dx, reach, out float gap, out _)) return;
            // Follow the same foot shape one physics step ahead, including the small risers in painted maps.
            velocity.y = (Physics2D.defaultContactOffset - gap) / Time.fixedDeltaTime;
            body.linearVelocity = velocity;
        }

        private Vector2 ResolveGroundCheckPosition()
        {
            var foot = LowestSolidCollider();
            return foot ? new Vector2(foot.bounds.center.x, foot.bounds.min.y) :
                (Vector2)(groundProbe ? groundProbe.position : transform.position);
        }

        private void ReadKeyboardInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || Settings == null)
                return;

            float horizontal = 0f;
            if (IsPressed(keyboard, Settings.moveLeftKey))
                horizontal -= 1f;
            if (IsPressed(keyboard, Settings.moveRightKey))
                horizontal += 1f;
            SetRunInput(IsPressed(keyboard, Settings.runKey));
            SetMoveInput(horizontal);

            if (WasPressedThisFrame(keyboard, Settings.jumpKey))
                TryJump();

            if (Settings.attacks == null)
                return;
            for (int i = 0; i < Settings.attacks.Count; i++)
            {
                ObjectPlayerAttack attack = Settings.attacks[i];
                if (attack != null && WasPressedThisFrame(keyboard, attack.key))
                {
                    TryStartAttack(i);
                    break;
                }
            }
        }

        private void ApplyHorizontalMovement()
        {
            if (body == null || actor == null || actor.IsDead || Data == null || Settings == null)
                return;

            bool movementLocked = Time.time < hitLockUntil ||
                                  (IsAttacking && !Settings.allowMovementDuringAttack);
            float speedMultiplier = runInput && Settings.runKey != Key.None
                ? Settings.runSpeedMultiplier
                : 1f;
            float horizontalVelocity = movementLocked
                ? 0f
                : moveInput * Data.core.moveSpeed * speedMultiplier;
            if (IsAttacking && attackPhase == AttackPhase.Active &&
                Settings.attacks[attackIndex].pattern == ObjectPlayerAttackPattern.Dash)
            {
                var attack = Settings.attacks[attackIndex];
                float distance = attack.dashSpeed * Time.fixedDeltaTime;
                var filter = new ContactFilter2D();
                filter.SetLayerMask(attack.obstacleMask);
                filter.useTriggers = false;
                int count = body.Cast(Vector2.right * attackDirection, filter, dashObstacles, distance + 0.02f);
                for (int i = 0; i < count; i++)
                    if (dashObstacles[i].collider != null && Mathf.Abs(dashObstacles[i].normal.x) > 0.5f &&
                        dashObstacles[i].collider.GetComponentInParent<ObjectActor2D>() == null)
                        distance = Mathf.Min(distance, Mathf.Max(0f, dashObstacles[i].distance - 0.02f));
                horizontalVelocity = attackDirection * distance / Time.fixedDeltaTime;
            }
            body.linearVelocity = new Vector2(horizontalVelocity, body.linearVelocity.y);
            // A sampled roll covers the base pose. Keep that pose ready for the input at recovery.
            float animationSpeed = combat?.IsDodging == true && Settings.motion?.roll
                ? Mathf.Abs(moveInput) * Data.core.moveSpeed : Mathf.Abs(horizontalVelocity);
            actor.SetLocomotionAnimation(animationSpeed, grounded);
            actor.SetAnimatorBool(
                ObjectAnimatorGraph2D.RunningParameter,
                !movementLocked && IsRunning && Mathf.Abs(horizontalVelocity) > 0.001f);
            UpdateLocomotionSound(movementLocked ? 0f : horizontalVelocity);
        }

        private void UpdateLocomotionAnimation(bool forceRestart = false)
        {
            if (actor == null || !grounded || IsAttacking || Time.time < hitLockUntil)
                return;
            float speed = body != null
                ? Mathf.Abs(body.linearVelocity.x)
                : Mathf.Abs(moveInput) * (Data != null ? Data.core.moveSpeed : 0f);
            actor.SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, speed);
            actor.SetAnimatorBool(ObjectAnimatorGraph2D.RunningParameter, IsRunning);
        }

        private void StartAttackStep(int index, int step)
        {
            ObjectPlayerAttack attack = Settings.attacks[index];
            attackIndex = index;
            comboStep = Mathf.Clamp(step, 0, attack.comboSteps - 1);
            queuedCombo = false;
            damagedThisStep.Clear();
            ClearSkillVisual();
            attackDirection = actor.IsFacingRight ? 1f : -1f;
            lastDashPosition = body.position;
            attackPhase = AttackPhase.InputDelay;
            attackStepStartedAt = Time.time;
            phaseEndsAt = Time.time + attack.inputDelaySeconds;

            // Do not blend the generic dash attack out underneath a dedicated roll clip.
            if (combat?.IsDodging != true || !Settings.motion?.roll)
                actor.SetPlayerAttackAnimation(true, attackIndex, comboStep);
            audioController?.PlayOneShot(attack.sound);
            ApplyHorizontalMovement();
        }

        private void TickAttack()
        {
            if (!IsAttacking || Settings == null || attackIndex < 0 ||
                attackIndex >= Settings.attacks.Count)
                return;

            ObjectPlayerAttack attack = Settings.attacks[attackIndex];
            if (attack == null)
            {
                CancelAttack();
                return;
            }

            int safety = 0;
            while (IsAttacking && Time.time >= phaseEndsAt && safety++ < 4)
            {
                switch (attackPhase)
                {
                    case AttackPhase.InputDelay:
                        attackPhase = AttackPhase.Active;
                        phaseEndsAt += attack.activeSeconds;
                        BeginSkill(attack);
                        break;
                    case AttackPhase.Active:
                        TickSkill(attack, true);
                        ClearSkillVisual();
                        attackPhase = AttackPhase.Recovery;
                        phaseEndsAt += attack.recoverySeconds;
                        break;
                    case AttackPhase.Recovery:
                        if (queuedCombo && comboStep + 1 < attack.comboSteps)
                            StartAttackStep(attackIndex, comboStep + 1);
                        else
                            FinishAttack(attack);
                        break;
                }
            }
            if (attackPhase == AttackPhase.Active) TickSkill(attack);
        }

        private Vector2 SkillOrigin(ObjectPlayerAttack attack)
        {
            Vector2 origin = ResolveAttackHitboxCenter(attackDirection, 0f);
            return origin + new Vector2(attack.effectOffset.x * attackDirection, attack.effectOffset.y);
        }

        private void BeginSkill(ObjectPlayerAttack attack)
        {
            if (attack.pattern == ObjectPlayerAttackPattern.Melee) { ApplyAttackHit(attack); return; }
            if (attack.pattern == ObjectPlayerAttackPattern.Projectile)
            { LaunchProjectile(attack, SkillOrigin(attack), attackDirection); return; }
            lastDashPosition = body.position;
            if (attack.effectPrefab == null) return;
            skillVisual = Instantiate(attack.effectPrefab, SkillOrigin(attack), Quaternion.identity);
            Vector3 scale = skillVisual.transform.localScale;
            scale.x = Mathf.Abs(scale.x) * attackDirection;
            if (attack.pattern == ObjectPlayerAttackPattern.GrowingThrust)
            {
                var renderer = skillVisual.GetComponent<SpriteRenderer>();
                if (renderer != null && renderer.sprite != null)
                    scale.x *= attack.range / Mathf.Max(0.01f, renderer.sprite.bounds.size.x * Mathf.Abs(scale.x));
            }
            skillVisual.transform.localScale = scale;
            PlaySkillFlipbook(skillVisual, attack, attack.activeSeconds);
        }

        private void TickSkill(ObjectPlayerAttack attack, bool ending = false)
        {
            if (skillVisual != null) skillVisual.transform.position = SkillOrigin(attack);
            if (attack.pattern == ObjectPlayerAttackPattern.GrowingThrust)
            {
                float progress = ending ? 1f : Mathf.Clamp01((Time.time - (phaseEndsAt - attack.activeSeconds)) / Mathf.Max(0.01f, attack.activeSeconds * 0.65f));
                float length = attack.range * progress;
                if (length > 0f) DamageBox(SkillOrigin(attack) + Vector2.right * attackDirection * length * 0.5f,
                    new Vector2(length, attack.hitboxHeight), attack);
            }
            else if (attack.pattern == ObjectPlayerAttackPattern.Dash)
            {
                Vector2 now = body.position;
                DamageBox((now + lastDashPosition) * 0.5f + Vector2.right * attackDirection * attack.range * 0.25f,
                    new Vector2(Mathf.Abs(now.x - lastDashPosition.x) + attack.range, attack.hitboxHeight), attack);
                lastDashPosition = now;
            }
        }

        private void DamageBox(Vector2 center, Vector2 size, ObjectPlayerAttack attack)
        {
            foreach (var hit in Physics2D.OverlapBoxAll(center, size, 0f))
            {
                var target = hit.GetComponentInParent<ObjectActor2D>();
                if (target == null || target == actor || target.IsDead || target.Kind == ObjectKind.Player ||
                    !damagedThisStep.Add(target)) continue;
                target.TryReceiveDamage(new ObjectDamageRequest(attack.damage, gameObject, body.position,
                    attack.targetInvulnerabilitySeconds, attack.knockback, ObjectDamageCause.Attack));
            }
        }

        private void ClearSkillVisual()
        {
            if (skillVisual != null) Destroy(skillVisual);
            skillVisual = null;
        }

        private void ApplyAttackHit(ObjectPlayerAttack attack)
        {
            if (actor == null || body == null || attack.damage <= 0 || attack.range <= 0f)
                return;

            float direction = actor.IsFacingRight ? 1f : -1f;
            Vector2 center = ResolveAttackHitboxCenter(direction, attack.range);
            Collider2D[] hits = Physics2D.OverlapBoxAll(
                center,
                new Vector2(attack.range, attack.hitboxHeight),
                0f);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider2D hit = hits[i];
                if (hit == null || hit == bodyCollider)
                    continue;
                ObjectActor2D target = hit.GetComponentInParent<ObjectActor2D>();
                if (target == null || target == actor || target.IsDead ||
                    target.Kind == ObjectKind.Player || !damagedThisStep.Add(target))
                    continue;

                target.TryReceiveDamage(new ObjectDamageRequest(
                    attack.damage,
                    gameObject,
                    body.position,
                    attack.targetInvulnerabilitySeconds,
                    attack.knockback,
                    ObjectDamageCause.Attack));
            }
        }

        private void FinishAttack(ObjectPlayerAttack attack)
        {
            ClearSkillVisual();
            int finishedIndex = attackIndex;
            if (finishedIndex >= 0 && finishedIndex < nextAttackAt.Length)
                nextAttackAt[finishedIndex] = Time.time + attack.cooldownSeconds;

            attackPhase = AttackPhase.None;
            attackIndex = -1;
            comboStep = -1;
            queuedCombo = false;
            ResetAttackAnimatorParameters();
            UpdateLocomotionAnimation(true);
        }

        private void CancelAttack()
        {
            ClearSkillVisual();
            attackPhase = AttackPhase.None;
            attackIndex = -1;
            comboStep = -1;
            queuedCombo = false;
            damagedThisStep.Clear();
            ResetAttackAnimatorParameters();
        }

        private void OnActorDamaged(ObjectDamageResult result)
        {
            CancelAttack();
            hitLockUntil = Time.time + Mathf.Max(0f, Data != null ? Data.hit.hitStopSeconds : 0f);
            StopLocomotionSound();
            SetMoveInput(0f);
        }

        private void OnActorDied(ObjectActor2D deadActor)
        {
            CancelAttack();
            moveInput = 0f;
            runInput = false;
            StopLocomotionSound();
            if (actor != null)
                actor.SetAnimatorBool(ObjectAnimatorGraph2D.RunningParameter, false);
            if (body != null)
                body.linearVelocity = Vector2.zero;
        }

        private Vector2 ResolveAttackHitboxCenter(float direction, float range)
        {
            Vector2 center = body != null
                ? body.position
                : (Vector2)transform.position;
            float frontX = center.x;
            bool foundCollider = false;

            if (body != null)
            {
                attachedColliders.Clear();
                body.GetAttachedColliders(attachedColliders, false);
                for (int i = 0; i < attachedColliders.Count; i++)
                {
                    Collider2D candidate = attachedColliders[i];
                    if (candidate == null || !candidate.enabled || candidate.isTrigger)
                        continue;

                    Bounds bounds = candidate.bounds;
                    if (bounds.size.sqrMagnitude <= Mathf.Epsilon)
                        continue;

                    float candidateFront = direction >= 0f ? bounds.max.x : bounds.min.x;
                    if (!foundCollider ||
                        (direction >= 0f && candidateFront > frontX) ||
                        (direction < 0f && candidateFront < frontX))
                    {
                        frontX = candidateFront;
                        foundCollider = true;
                    }
                }
            }

            center.x = frontX + direction * (range * 0.5f);
            return center;
        }

        private void ResolveReferences()
        {
            ResolveActorReferences();
            if (!groundProbe) groundProbe = transform.Find("GroundProbe") ?? transform;
        }

        private void UpdateLocomotionSound(float horizontalVelocity)
        {
            LocomotionSoundState nextState = LocomotionSoundState.None;
            if (grounded && Mathf.Abs(horizontalVelocity) > 0.001f && Settings != null)
                nextState = IsRunning ? LocomotionSoundState.Run : LocomotionSoundState.Walk;
            if (nextState == locomotionSoundState)
                return;

            audioController?.StopBehavior();
            locomotionSoundState = nextState;
            if (audioController == null || Settings == null)
                return;
            if (nextState == LocomotionSoundState.Run)
                audioController.PlayBehavior(Settings.runSound);
            else if (nextState == LocomotionSoundState.Walk)
                audioController.PlayBehavior(Settings.walkSound);
        }

        private void StopLocomotionSound()
        {
            locomotionSoundState = LocomotionSoundState.None;
            audioController?.StopBehavior();
        }

        private void EnsureRuntimeArrays()
        {
            int count = Settings != null && Settings.attacks != null
                ? Settings.attacks.Count
                : 0;
            if (nextAttackAt == null || nextAttackAt.Length != count)
                nextAttackAt = new float[count];
        }

        private void ResetAttackAnimatorParameters()
        {
            if (actor == null)
                return;
            actor.SetPlayerAttackAnimation(false, -1, -1);
        }

        private static bool IsPressed(Keyboard keyboard, Key key)
        {
            return key != Key.None && keyboard[key] != null && keyboard[key].isPressed;
        }

        private static bool WasPressedThisFrame(Keyboard keyboard, Key key)
        {
            return key != Key.None && keyboard[key] != null && keyboard[key].wasPressedThisFrame;
        }

        private void OnDrawGizmosSelected()
        {
            ObjectPlayerSettings settings = Settings;
            if (groundProbe != null && settings != null)
            {
                Gizmos.color = grounded ? Color.green : Color.yellow;
                Gizmos.DrawWireSphere(ResolveGroundCheckPosition(), settings.groundCheckRadius);
            }

            if (actor == null || body == null || settings == null ||
                settings.attacks == null || settings.attacks.Count == 0)
                return;
            ObjectPlayerAttack attack = settings.attacks[Mathf.Clamp(
                attackIndex >= 0 ? attackIndex : 0,
                0,
                settings.attacks.Count - 1)];
            if (attack == null)
                return;
            float direction = actor.IsFacingRight ? 1f : -1f;
            Vector2 center = ResolveAttackHitboxCenter(direction, attack.range);
            Gizmos.color = new Color(1f, 0.3f, 0.15f, 0.9f);
            Gizmos.DrawWireCube(center, new Vector3(attack.range, attack.hitboxHeight, 0f));
        }
        private sealed class PlayerMotionPlayback
        {
            private float airborneSeconds, contactSeconds, phaseStarted;
            private bool airborne, rose;
            private AnimationClip previous;

            public void Draw(SpriteRenderer renderer, ObjectPlayerMotionSettings profile, bool grounded,
                float verticalSpeed, bool show, float rollProgress)
            {
                if (!renderer || profile == null) return;
                if (!grounded)
                {
                    rose |= verticalSpeed > .1f;
                    airborneSeconds += Time.deltaTime;
                    contactSeconds = 0;
                }
                else if (airborne)
                {
                    // One lost contact at a tile seam is not a landing.
                    contactSeconds = airborneSeconds >= .075f ? profile.landingSeconds : 0;
                    airborneSeconds = 0;
                    rose = false;
                }
                airborne = !grounded;

                AnimationClip clip = null;
                float progress = -1;
                if (show)
                {
                    if (rollProgress >= 0 && profile.roll)
                    {
                        clip = profile.roll;
                        progress = rollProgress;
                    }
                    else if (!grounded && (rose || airborneSeconds >= .05f))
                    {
                        float threshold = Mathf.Max(0, profile.apexSpeed);
                        clip = verticalSpeed > threshold ? profile.ascent :
                            !rose || verticalSpeed < -threshold ? profile.fall : profile.apex;
                    }
                    else if (contactSeconds > 0)
                    {
                        clip = profile.landing;
                        progress = 1 - contactSeconds / profile.landingSeconds;
                    }
                }

                if (previous != clip) phaseStarted = Time.time;
                previous = clip;
                if (clip)
                {
                    float seconds = progress >= 0 ? Mathf.Clamp01(progress) * clip.length : Time.time - phaseStarted;
                    clip.SampleAnimation(renderer.gameObject, Mathf.Min(seconds, clip.length));
                }
                contactSeconds = Mathf.Max(0, contactSeconds - Time.deltaTime);
            }
        }

        public sealed class CombatMotor
        {
            private ObjectPlayerCombatTuning tuning => actor.Data.player.combat;
            private ObjectPlayerAttack dodgeBinding;
            private int DodgeSlot => dodgeBinding != null ? actor.Data.player.attacks.IndexOf(dodgeBinding) : -1;
            private int LightSlot => actor.Data.player.attacks.FindIndex(item => item != null && item.pattern == ObjectPlayerAttackPattern.Melee);
            private readonly Func<bool> allowed;
            private readonly Action<string, GameObject> signal;
            private ObjectActor2D actor;
            private PlayerActor2D controller;
            private ObjectPlayerAttack light;
            private float baseReach, baseKnockback, lightUntil = -1, dodgeUntil = -1, jumpUntil = -1;
            private float guardUntil = -1, lastSpeed, chaseRemaining, chaseFacing;
            private int defense, damage, lastAttack = -1, lastStep = -1;
            private bool guarding;
            private bool shiftHeld;
            private CapsuleCollider2D tuckedCollider;
            private Vector2 standingSize, standingOffset;
            private readonly Collider2D[] standingObstacles = new Collider2D[16];
            private float shiftDuration;
            private Key rollKey;
            private readonly PlayerMotionPlayback motion = new PlayerMotionPlayback();
            private readonly Dictionary<Sprite, Vector2[]> footOutlines = new Dictionary<Sprite, Vector2[]>();
            private Vector3 visualFootOffset;
            private readonly Vector2[] bootCandidates = new Vector2[3];
            private readonly float[] bootDistances = new float[3];
            private Transform rollVisual;
            private Quaternion restRotation;
            private float rollStarted, rollDuration, rollDirection;
            private float tuckedX, tuckedPhase;
            private readonly RaycastHit2D[] obstacles = new RaycastHit2D[12];
            public bool IsDodging => DodgeSlot >= 0 && controller && controller.isActiveAndEnabled && controller.ControlsEnabled && controller.CurrentAttackIndex == DodgeSlot;
            public int ComboIndex => LightSlot >= 0 && controller && controller.isActiveAndEnabled && controller.ControlsEnabled && controller.CurrentAttackIndex == LightSlot ? controller.CurrentComboStep + 1 : 0;
            public event Action<int> StrikeStarted;
            public event Action DodgeStarted;

            private bool CanAct => actor && (allowed == null || allowed()) && !actor.IsDead &&
                controller && controller.isActiveAndEnabled && controller.ControlsEnabled && Time.timeScale > 0;

            public CombatMotor(PlayerActor2D player, Func<bool> allowed, Action<string, GameObject> signal)
            {
                this.allowed = allowed; this.signal = signal;
                actor = player;
                controller = actor.GetComponent<PlayerActor2D>();
            }

            // The authored key identifies the dodge state in ObjectMaker. Only a short release should
            // activate it; the native per-key attack scan sees an unbound slot on this private copy.
            public void PrepareBindings()
            {
                if (!actor) return;
                if (DodgeSlot < 0 || dodgeBinding.pattern != ObjectPlayerAttackPattern.Dash)
                {
                    dodgeBinding = actor.Data.player.attacks.Find(item => item != null &&
                        item.pattern == ObjectPlayerAttackPattern.Dash && item.key != Key.None &&
                        (item.key == actor.Data.player.runKey ||
                            (item.key == Key.LeftShift || item.key == Key.RightShift) &&
                            (actor.Data.player.runKey == Key.LeftShift || actor.Data.player.runKey == Key.RightShift)));
                }
                if (DodgeSlot < 0) return;
                var dodge = dodgeBinding;
                if (dodge.key != Key.None) { rollKey = dodge.key; dodge.key = Key.None; }
            }

            private bool TryRoll()
            {
                if (DodgeSlot < 0) return false;
                var dodge = actor.Data.player.attacks[DodgeSlot];
                if (rollKey == Key.None) return false;
                dodge.key = rollKey;
                try
                {
                    bool started = controller.TryStartAttack(DodgeSlot);
                    if (started) TuckForRoll();
                    return started;
                }
                finally { dodge.key = Key.None; }
            }

            private void TuckForRoll()
            {
                float fraction = actor.Data.player.motion?.rollHeightFraction ?? 1f;
                if (tuckedCollider || fraction <= 0 || fraction >= 1 || !(actor.BodyCollider is CapsuleCollider2D capsule)) return;
                standingSize = capsule.size;
                standingOffset = capsule.offset;
                float height = Mathf.Max(standingSize.x, standingSize.y * fraction);
                if (height >= standingSize.y) return;
                tuckedCollider = capsule;
                tuckedX = actor.Body.position.x;
                tuckedPhase = 0;
                capsule.size = new Vector2(standingSize.x, height);
                capsule.offset = standingOffset + Vector2.down * ((standingSize.y - height) * .5f);
            }

            private void StandWhenClear()
            {
                if (tuckedCollider && !IsDodging && CanStand()) RestoreStandingSize();
            }

            private bool CanStand()
            {
                var tr = tuckedCollider.transform;
                Vector2 size = Vector2.Scale(standingSize, new Vector2(Mathf.Abs(tr.lossyScale.x), Mathf.Abs(tr.lossyScale.y)));
                var filter = new ContactFilter2D { useTriggers = false };
                filter.SetLayerMask(Physics2D.GetLayerCollisionMask(actor.gameObject.layer));
                var center = (Vector2)tr.TransformPoint(standingOffset) + Vector2.up * .025f;
                int hits = Physics2D.OverlapCapsule(center, size - Vector2.one * .045f, tuckedCollider.direction,
                    tr.eulerAngles.z, filter, standingObstacles);
                for (int i = 0; i < hits; i++)
                {
                    var other = standingObstacles[i];
                    if (other.attachedRigidbody != actor.Body && !other.GetComponentInParent<ObjectActor2D>()) return false;
                }
                return true;
            }

            private void RestoreStandingSize()
            {
                if (!tuckedCollider) return;
                tuckedCollider.size = standingSize;
                tuckedCollider.offset = standingOffset;
                tuckedCollider = null;
            }

            // Called after the campaign equips the actor's private copy of its ObjectMaker definition.
            public void ApplyLoadout(int currentDefense, int lightDamage)
            {
                if (!actor) return;
                defense = currentDefense;
                if (LightSlot < 0) return;
                var attack = actor.Data.player.attacks[LightSlot];
                if (light != attack)
                {
                    light = attack;
                    baseReach = light.range;
                    baseKnockback = light.knockback;
                }
                defense = currentDefense;
                damage = lightDamage;
                TuneStrike();
                if (guarding) actor.Data.core.defense = int.MaxValue;
            }

            public void Tick()
            {
                // A confirmed hit briefly freezes scaled time; retain the current strike and its input buffer.
                if (Time.timeScale <= 0 && (allowed == null || allowed()) && actor && !actor.IsDead && controller.isActiveAndEnabled && controller.ControlsEnabled) return;
                if (!CanAct)
                {
                    ResetAction();
                    return;
                }
                var attacks = actor.Data.player.attacks;
                if (light == null && LightSlot >= 0) ApplyLoadout(actor.Data.core.defense, attacks[LightSlot].damage);
                bool nativeStart = Observe();
                var keyboard = Keyboard.current;
                bool pressedLight = keyboard != null && light != null && light.key != Key.None && keyboard[light.key].wasPressedThisFrame;
                if (pressedLight && !(nativeStart && ComboIndex > 0))
                    lightUntil = Time.time + tuning.inputBuffer;
                PrepareBindings();
                Key runKey = actor.Data.player.runKey;
                bool bothShifts = runKey == Key.LeftShift || runKey == Key.RightShift;
                bool holding = keyboard != null && runKey != Key.None && (bothShifts
                    ? keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed : keyboard[runKey].isPressed);
                bool pressed = keyboard != null && runKey != Key.None && (bothShifts
                    ? keyboard.leftShiftKey.wasPressedThisFrame || keyboard.rightShiftKey.wasPressedThisFrame : keyboard[runKey].wasPressedThisFrame);
                if (pressed && !shiftHeld)
                {
                    shiftDuration = 0;
                    shiftHeld = true;
                }
                else if (shiftHeld)
                {
                    // Measure the physical hold through tiny hit stops and deterministic fixed-rate playback.
                    shiftDuration += Mathf.Max(Time.deltaTime, Time.unscaledDeltaTime);
                }
                if (!holding && shiftHeld && shiftDuration < tuning.sprintHold) dodgeUntil = Time.time + tuning.inputBuffer;
                // A held key can outlive a room or dialogue. Only a fresh press can arm a tap.
                controller.SetRunInput(holding && (!shiftHeld || shiftDuration >= tuning.sprintHold));
                if (!holding) shiftHeld = false;
                if (Time.time <= dodgeUntil && TryRoll()) dodgeUntil = -1;
                if (LightSlot >= 0 && Time.time <= lightUntil && controller.TryStartAttack(LightSlot)) lightUntil = -1;
                Observe();
                if (guarding && (!IsDodging || Time.time >= guardUntil)) EndGuard();
                if (rollVisual)
                {
                    float progress = Mathf.Clamp01((Time.time - rollStarted) / rollDuration);
                    rollVisual.localRotation = restRotation * Quaternion.Euler(0, 0,
                        rollDirection * 360f * Mathf.SmoothStep(0, 1, progress));
                    if (progress >= 1 || !IsDodging) EndRoll();
                }

                var jumpKey = actor.Data.player.jumpKey;
                if (keyboard != null && jumpKey != Key.None && keyboard[jumpKey].wasPressedThisFrame &&
                    !controller.IsGrounded && actor.Body.linearVelocity.y < -.01f)
                    jumpUntil = Time.time + tuning.inputBuffer;
                if (Time.time <= jumpUntil && controller.IsGrounded && controller.TryJump()) jumpUntil = -1;
            }

            private float RollProgress(bool rolling)
            {
                float progress = rolling ? (Time.time - rollStarted) / Mathf.Max(.01f, rollDuration) : -1f;
                if (!tuckedCollider) return progress;

                // The roll clip opens and recovers upright. Loop only the curled poses under a low roof.
                const float tuck = .12f, recover = .74f;
                float x = actor.Body.position.x;
                // The attack may end in Update before the next physics tick restores the capsule.
                if ((rolling && progress < recover) || CanStand())
                {
                    tuckedX = x;
                    tuckedPhase = 0;
                    return progress;
                }

                // Use actual displacement so walls, hit stops and changes of direction cannot spin in place.
                float circumference = Mathf.PI * Mathf.Max(.01f, tuckedCollider.bounds.size.y);
                tuckedPhase = Mathf.Repeat(tuckedPhase + Mathf.Abs(x - tuckedX) / circumference, 1f);
                tuckedX = x;
                return Mathf.Lerp(tuck, recover, tuckedPhase);
            }

            internal void DrawMotion()
            {
                if (!actor || !controller) return;
                bool rolling = IsDodging;
                bool show = controller.isActiveAndEnabled && controller.ControlsEnabled && !actor.IsDead && (!controller.IsAttacking || rolling);
                if (show && actor.Animator && actor.Animator.isActiveAndEnabled)
                    show = actor.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Animator.StringToHash(ObjectAnimatorGraph2D.HitParameter);
                float progress = RollProgress(rolling);
                motion.Draw(actor.SpriteRenderer, actor.Data.player.motion, controller.IsGrounded,
                    actor.Body.linearVelocity.y, show, progress);
                AlignBoots(actor.SpriteRenderer, show && controller.IsGrounded ? controller.GroundHit : default,
                    actor.Data.player.motion?.soleAdjustment ?? 0);
            }

            // The capsule touches an incline off-center. Bring the painted supporting foot onto
            // that plane without turning the character or changing its collider or trajectory.
            private void AlignBoots(SpriteRenderer renderer, RaycastHit2D support, float limit)
            {
                if (!renderer || renderer.transform == actor.transform) return;
                var artwork = renderer.transform;
                artwork.localPosition -= visualFootOffset;
                visualFootOffset = Vector3.zero;
                if (!support || limit <= 0 || !renderer.sprite || !artwork.parent || support.normal.y < .1f) return;
                var sprite = renderer.sprite;
                if (!footOutlines.TryGetValue(sprite, out var vertices))
                    footOutlines[sprite] = vertices = SoleOutline(sprite);
                for (int i = 0; i < bootDistances.Length; i++) bootDistances[i] = float.PositiveInfinity;
                float gap = float.PositiveInfinity;
                foreach (var vertex in vertices)
                {
                    var p = vertex;
                    if (renderer.flipX) p.x = -p.x;
                    if (renderer.flipY) p.y = -p.y;
                    if (p.y >= 0) continue;
                    Vector2 world = artwork.TransformPoint(p);
                    float height = Vector2.Dot(world - support.point, support.normal) / support.normal.y;
                    int band = p.x < -.15f ? 0 : p.x > .15f ? 2 : 1;
                    if (height < bootDistances[band]) { bootDistances[band] = height; bootCandidates[band] = world; }
                }
                for (int i = 0; i < bootDistances.Length; i++)
                {
                    if (float.IsInfinity(bootDistances[i])) continue;
                    var toe = bootCandidates[i];
                    var surface = controller.RaycastTerrain(new Vector2(toe.x, actor.Body.position.y + .6f),
                        Vector2.down, actor.BodyCollider.bounds.size.y + .8f, 1 << support.collider.gameObject.layer);
                    if (surface && surface.normal.y > .35f) gap = Mathf.Min(gap, toe.y - surface.point.y);
                }
                if (float.IsInfinity(gap)) return;
                float offset = Mathf.Clamp(-gap, -limit, limit);
                visualFootOffset = artwork.parent.InverseTransformVector(Vector3.up * offset);
                artwork.localPosition += visualFootOffset;
            }

            private static Vector2[] SoleOutline(Sprite sprite)
            {
                var texture = sprite.texture;
                // Packed or non-readable third-party artwork still uses its authored mesh.
                if (!texture.isReadable || sprite.packed) return sprite.vertices;
                var rect = sprite.rect;
                var pivot = sprite.pivot;
                var points = new List<Vector2>();
                for (int x = 2; x < rect.width; x += 5)
                    for (int y = 0; y < pivot.y; y++)
                    {
                        if (texture.GetPixel((int)rect.x + x, (int)rect.y + y).a < .5f) continue;
                        points.Add((new Vector2(x + .5f, y) - pivot) / sprite.pixelsPerUnit);
                        break;
                    }
                return points.ToArray();
            }

            private bool Observe()
            {
                int attack = controller.CurrentAttackIndex, step = controller.CurrentComboStep;
                if (attack == lastAttack && step == lastStep) return false;
                lastAttack = attack;
                lastStep = step;
                chaseRemaining = 0;
                TuneStrike();
                if (DodgeSlot >= 0 && attack == DodgeSlot)
                {
                    guardUntil = Time.time + Mathf.Min(tuning.dodgeProtection, actor.Data.player.attacks[DodgeSlot].activeSeconds);
                    guarding = guardUntil > Time.time;
                    if (guarding) actor.Data.core.defense = int.MaxValue;
                    var dodge = actor.Data.player.attacks[DodgeSlot];
                    rollStarted = Time.time;
                    rollDuration = Mathf.Max(.01f, dodge.inputDelaySeconds + dodge.activeSeconds + dodge.recoverySeconds);
                    if (actor.Data.player.motion?.roll == null && actor.SpriteRenderer && actor.SpriteRenderer.transform != actor.transform)
                    {
                        rollVisual = actor.SpriteRenderer.transform;
                        restRotation = rollVisual.localRotation;
                        rollDirection = actor.IsFacingRight ? -1 : 1;
                        rollDuration = Mathf.Max(.01f, dodge.activeSeconds);
                    }
                    signal?.Invoke("Player.Roll", actor.gameObject);
                    DodgeStarted?.Invoke();
                }
                if (LightSlot >= 0 && attack == LightSlot)
                {
                    AimChase();
                    signal?.Invoke("Player.Attack" + (step + 1), actor.gameObject);
                    StrikeStarted?.Invoke(step + 1);
                }
                return true;
            }

            private void TuneStrike()
            {
                if (light == null) return;
                bool finish = ComboIndex == 3;
                light.damage = damage + (finish ? tuning.finisherBonus : 0);
                light.range = baseReach + (finish ? .16f : 0);
                light.knockback = baseKnockback + (finish ? .35f : 0);
            }

            private void AimChase()
            {
                if (tuning.chaseDistance <= 0 || !controller.IsGrounded) return;
                var ownBounds = actor.BodyCollider.bounds;
                chaseFacing = actor.IsFacingRight ? 1 : -1;
                float closest = float.PositiveInfinity;
                var center = ownBounds.center;
                foreach (var collider in Physics2D.OverlapCircleAll(center, light.range + tuning.chaseDistance + ownBounds.extents.x))
                {
                    var target = collider.GetComponentInParent<ObjectActor2D>();
                    if (!target || target.Kind != ObjectKind.Monster || target.IsDead || !target.BodyCollider) continue;
                    var bounds = target.BodyCollider.bounds;
                    if (Mathf.Abs(bounds.center.y - center.y) > (bounds.extents.y + ownBounds.extents.y) * .65f) continue;
                    float forward = (bounds.center.x - center.x) * chaseFacing;
                    if (forward <= 0) continue;
                    float gap = forward - ownBounds.extents.x - bounds.extents.x;
                    if (gap < light.range + tuning.chaseDistance) closest = Mathf.Min(closest, gap);
                }
                if (!float.IsPositiveInfinity(closest))
                    chaseRemaining = Mathf.Clamp(closest - light.range * .55f, 0f, tuning.chaseDistance);
            }

            public void PhysicsTick()
            {
                if (!CanAct || light == null) { lastSpeed = 0; return; }
                StandWhenClear();
                var body = actor.Body;
                var velocity = body.linearVelocity;
                int attack = controller.CurrentAttackIndex;
                if (attack >= 0 && actor.Data.player.attacks[attack].pattern == ObjectPlayerAttackPattern.Dash)
                {
                    lastSpeed = 0;
                    return;
                }
                // Preserve hit-stun and any native attack movement lock.
                if (velocity.x == 0 && Mathf.Abs(controller.MoveInput) > .01f)
                {
                    chaseRemaining = lastSpeed = 0;
                    return;
                }
                float target = velocity.x;
                float rate = target * lastSpeed < 0 || Mathf.Abs(target) < Mathf.Abs(lastSpeed) ? tuning.turnAcceleration : tuning.acceleration;
                lastSpeed = Mathf.MoveTowards(lastSpeed, target, rate * Time.fixedDeltaTime);
                float extra = 0;
                if (chaseRemaining > 0 && attack == LightSlot && controller.MoveInput * chaseFacing >= 0)
                {
                    float distance = Mathf.Min(chaseRemaining, 4.5f * Time.fixedDeltaTime);
                    var filter = new ContactFilter2D();
                    filter.SetLayerMask(actor.Data.player.groundMask);
                    filter.useTriggers = false;
                    int count = body.Cast(Vector2.right * chaseFacing, filter, obstacles, distance + .02f);
                    for (int i = 0; i < count; i++)
                        if (Mathf.Abs(obstacles[i].normal.x) > .5f)
                            distance = Mathf.Min(distance, Mathf.Max(0, obstacles[i].distance - .02f));
                    extra = chaseFacing * distance / Time.fixedDeltaTime;
                    chaseRemaining -= distance;
                }
                body.linearVelocity = new Vector2(lastSpeed + extra, velocity.y);
            }

            private void EndGuard()
            {
                if (guarding && actor && actor.Data != null) actor.Data.core.defense = defense;
                guarding = false;
            }

            private void EndRoll()
            {
                if (rollVisual) rollVisual.localRotation = restRotation;
                rollVisual = null;
            }

            private void ResetAction()
            {
                EndGuard();
                EndRoll();
                shiftHeld = false;
                if (lastAttack == LightSlot && light != null)
                {
                    light.damage = damage;
                    light.range = baseReach;
                    light.knockback = baseKnockback;
                }
                lightUntil = dodgeUntil = jumpUntil = -1;
                chaseRemaining = lastSpeed = 0;
                lastAttack = lastStep = -1;
            }

            public void Dispose()
            {
                RestoreStandingSize();
                ResetAction();
                if (actor && actor.SpriteRenderer) actor.SpriteRenderer.transform.localPosition -= visualFootOffset;
                visualFootOffset = Vector3.zero;
            }
        }

        // Run after ObjectMaker movement and the fighter's acceleration, immediately before the physics step.
        private sealed class TerrainContact
        {
            private readonly ContactPoint2D[] points = new ContactPoint2D[24];
            private ObjectActor2D actor;
            private ContactFilter2D terrain;

            public TerrainContact(ObjectActor2D player) { actor=player; }

            public void PhysicsTick()
            {
                if (!actor || actor.IsDead || !actor.Body.simulated) return;
                terrain.SetLayerMask(actor.Data.player.groundMask);
                terrain.useTriggers=false;
                var body=actor.Body;
                int count=body.GetContacts(terrain,points);
                var velocity=body.linearVelocity;
                bool ceiling=false, drivingIntoWall=false;
                for(int i=0;i<count;i++)
                {
                    if (!points[i].enabled) continue;
                    var firstActor = points[i].collider ? points[i].collider.GetComponentInParent<ObjectActor2D>() : null;
                    var secondActor = points[i].otherCollider ? points[i].otherCollider.GetComponentInParent<ObjectActor2D>() : null;
                    if (firstActor && firstActor != actor || secondActor && secondActor != actor) continue;
                    Vector2 normal=points[i].normal;
                    if (normal.y < -.65f) ceiling=true;
                    if (Mathf.Abs(normal.x) < .8f || Mathf.Abs(normal.y) > .55f) continue;
                    if (velocity.x*normal.x<0) drivingIntoWall=true;
                }
                if (drivingIntoWall) velocity.x=0;
                if (ceiling && velocity.y>0) velocity.y=0;
                if (velocity!=body.linearVelocity) body.linearVelocity=velocity;
            }
        }


        [Serializable]
        public sealed class OpeningSettings
        {
            public Transform route, visual;
            public LayerMask obstacles = ~0;
            public float gravity = 23f, stride = 1.55f;
        }

        public sealed class OpeningMotor
        {
            private readonly PlayerActor2D actor;
            private readonly OpeningSettings cfg;
            private readonly Action movedCallback, dashedCallback;
            private readonly Action<string, GameObject> signal;
            private Rigidbody2D introBody => actor.Body;
            private Transform introVisual => cfg.visual;
            private Transform introRoute => cfg.route;
            private Animator introAnimator => actor.Animator;
            private readonly RaycastHit2D[] introFloorHits = new RaycastHit2D[16];
            private readonly PlayerMotionPlayback motion = new PlayerMotionPlayback();
            private float introRollDuration;
            public bool IntroMoveAllowed { get; set; }
            public bool IntroDashAllowed { get; set; }
            public bool IsRunning => sprinting;
            public bool IsGrounded => introBody.position.y <= OpeningFloor(introBody.position.x) + .035f && verticalSpeed <= 0;
            public OpeningMotor(PlayerActor2D actor, OpeningSettings settings, Action moved, Action dashed, Action<string, GameObject> signal)
            {
                this.actor = actor; cfg = settings; movedCallback = moved; dashedCallback = dashed; this.signal = signal;
                previousIntroX = actor.Body.position.x;
            }
            public void Tick()
            {
                if (IntroAutoStep && Keyboard.current != null) ReadOpeningMotion(Keyboard.current);
            }
            public void PhysicsTick()
            {
                if (IntroAutoStep) SimulateIntroControls(Time.fixedDeltaTime);
            }
            public void DrawMotion() => motion.Draw(actor.SpriteRenderer, actor.Data.player.motion, IsGrounded,
                verticalSpeed, IntroMoveAllowed, rollTime > .0001f ? 1 - rollTime / Mathf.Max(.01f, introRollDuration) : -1);

        private float introHorizontal, introFacing = 1, rollFacing, rollTime, shiftTime, verticalSpeed;
        private float previousIntroX, introFootDistance;
        private bool shiftArmed, sprinting, rollRequested, jumpRequested, lastTravel, lastDash, moved, dashed, otherFoot;
        private readonly RaycastHit2D[] introHits = new RaycastHit2D[16];
        public bool IntroAutoStep { get; set; } = true;
        public int IntroDashCount { get; private set; }
        public void SetIntroHorizontal(float value) => introHorizontal = Mathf.Clamp(value,-1,1);
        public void RequestIntroDash() => rollRequested |= IntroDashAllowed;
        public void RequestIntroJump() => jumpRequested |= IntroMoveAllowed;

        private void ReadOpeningMotion(Keyboard keys)
        {
            if (Time.timeScale == 0) { shiftArmed = sprinting = false; SetIntroHorizontal(0); return; }
            var profile = actor.Data.player;
            SetIntroHorizontal((keys[profile.moveRightKey].isPressed ? 1 : 0) - (keys[profile.moveLeftKey].isPressed ? 1 : 0));
            bool bothShifts = profile.runKey == Key.LeftShift || profile.runKey == Key.RightShift;
            bool held = bothShifts ? keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed : keys[profile.runKey].isPressed;
            bool pressed = bothShifts ? keys.leftShiftKey.wasPressedThisFrame || keys.rightShiftKey.wasPressedThisFrame : keys[profile.runKey].wasPressedThisFrame;
            float threshold = actor.Data.player.combat.sprintHold;
            if (!IntroDashAllowed) shiftArmed = sprinting = false;
            else if (pressed && !shiftArmed) { shiftArmed = true; shiftTime = Time.unscaledTime; }
            if (shiftArmed && held && Time.unscaledTime-shiftTime >= threshold) sprinting = true;
            // Release the sprint pose on the input frame, even if physics has already run.
            if (sprinting && (!held || introHorizontal == 0) && introAnimator && introAnimator.isActiveAndEnabled) {
                introAnimator.SetBool("IsRunning",false);
                if (introHorizontal == 0) introAnimator.SetFloat("MoveSpeed",0);
            }
            if (shiftArmed && !held) {
                if (!sprinting && Time.unscaledTime-shiftTime < threshold) RequestIntroDash();
                shiftArmed = sprinting = false;
            }
            if (keys[profile.jumpKey].wasPressedThisFrame) RequestIntroJump();
        }

        public void SimulateIntroControls(float dt)
        {
            if (!introBody || dt <= 0) return;
            var data = actor.Data;
            float travelled = Mathf.Abs(introBody.position.x - previousIntroX);
            previousIntroX = introBody.position.x;
            float floor = OpeningFloor(introBody.position.x);
            bool grounded = introBody.position.y <= floor + .035f && verticalSpeed <= 0;
            if (travelled > .001f) {
                if (lastTravel && !moved) { movedCallback?.Invoke(); moved = true; }
                if (lastDash) { ++IntroDashCount; if (!dashed) dashedCallback?.Invoke(); dashed = true; }
                if (IntroMoveAllowed && grounded && rollTime <= 0 && travelled < 1) {
                    introFootDistance += travelled;
                    if (introFootDistance >= cfg.stride) {
                        introFootDistance %= cfg.stride; otherFoot = !otherFoot;
                        signal?.Invoke(otherFoot ? "Foot.1.Left" : "Foot.1.Right",introBody.gameObject);
                    }
                }
            }
            if (!IntroDashAllowed) rollTime = 0;
            if (rollTime <= 0 && IntroMoveAllowed && Mathf.Abs(introHorizontal) > .001f) introFacing = Mathf.Sign(introHorizontal);
            var visualScale = introVisual.localScale;
            visualScale.x = Mathf.Abs(visualScale.x) * introFacing;
            introVisual.localScale = visualScale;
            float rollSpeed = data.player.attacks.Find(a => a != null && a.pattern == JYW.Game.ObjectMaker.ObjectPlayerAttackPattern.Dash)?.dashSpeed ?? data.core.moveSpeed*data.player.runSpeedMultiplier;
            bool rollStarted = rollRequested && IntroDashAllowed && rollTime <= 0 && IntroTravel(introFacing,rollSpeed*dt) > .001f;
            if (rollStarted) {
                var dash = data.player.attacks.Find(a => a != null && a.pattern == JYW.Game.ObjectMaker.ObjectPlayerAttackPattern.Dash);
                rollTime = dash != null ? Mathf.Max(dt,dash.activeSeconds) : .22f; rollFacing = introFacing;
                introRollDuration = rollTime;
                signal?.Invoke("Player.Roll",introBody.gameObject);
            }
            rollRequested = false;
            bool rolling = rollTime > 0;
            float face = rolling ? rollFacing : Mathf.Sign(introHorizontal);
            float speed = data.core.moveSpeed * (sprinting && IntroDashAllowed ? data.player.runSpeedMultiplier : 1);
            float distance = IntroTravel(face,rolling ? rollSpeed*Mathf.Min(rollTime,dt) : IntroMoveAllowed ? Mathf.Abs(introHorizontal)*speed*dt : 0);
            float nextFloor = OpeningFloor(introBody.position.x + face * distance);
            // Steep lips require an actual jump; continuous village slopes follow the feet.
            if (nextFloor > introBody.position.y + .23f && nextFloor > floor + .18f)
            {
                distance = 0;
                nextFloor = floor;
            }
            lastTravel = distance > .001f;
            lastDash = lastTravel && (rollStarted || (sprinting && !dashed));
            if (rolling) rollTime = lastTravel ? Mathf.Max(0,rollTime-dt) : 0;
            if (introAnimator && introAnimator.isActiveAndEnabled) {
                introAnimator.SetBool("IsGrounded",grounded && !jumpRequested);
                bool rollClip = rolling && data.player.motion?.roll;
                introAnimator.SetBool("IsRunning",sprinting || (rolling && !rollClip));
                introAnimator.SetFloat("MoveSpeed",rollClip ? Mathf.Abs(introHorizontal)*speed : distance/dt);
            }
            if (rollTime > 0 && !data.player.motion?.roll) introVisual.Rotate(0,0,-rollFacing*dt*1800);
            else introVisual.localRotation = Quaternion.identity;
            if (jumpRequested && grounded && IntroMoveAllowed) {
                verticalSpeed = data.player.jumpForce; signal?.Invoke("Player.Jump",introBody.gameObject);
            }
            jumpRequested = false;
            float height = introBody.position.y;
            if (grounded && verticalSpeed <= 0) height = nextFloor;
            if (height > nextFloor+.001f || verticalSpeed > 0) {
                float gravity = cfg.gravity * data.player.gravityScale;
                verticalSpeed -= gravity * (verticalSpeed < 0f ? data.player.fallGravityMultiplier : 1f) * dt;
                height = Mathf.Max(nextFloor,height+verticalSpeed*dt);
                if (height <= nextFloor) { verticalSpeed = 0; signal?.Invoke("Player.Land",introBody.gameObject); }
            }
            if (lastTravel || !Mathf.Approximately(height,introBody.position.y))
                introBody.MovePosition(new Vector2(introBody.position.x + face*distance,height));
        }

        private float OpeningFloor(float x)
        {
            if (!introRoute || !introBody) return 0;
            var filter = new ContactFilter2D { useTriggers=false };
            int count = introBody.gameObject.scene.GetPhysicsScene2D().Raycast(new Vector2(x,5.5f),
                Vector2.down,7,filter,introFloorHits);
            for (int i=0; i<count; i++)
                if (introFloorHits[i].normal.y>.45f && !introFloorHits[i].collider.GetComponentInParent<ObjectActor2D>() && introFloorHits[i].transform.IsChildOf(introRoute))
                    return introFloorHits[i].point.y;
            return 0;
        }

        private float IntroTravel(float face, float distance)
        {
            if (distance <= .001f) return 0;
            var filter = new ContactFilter2D {useTriggers=false};
            filter.SetLayerMask(cfg.obstacles);
            int count = introBody.Cast(Vector2.right*face,filter,introHits,distance+.01f);
            for (int i=0;i<count;i++)
                if (!introHits[i].collider.GetComponentInParent<ObjectActor2D>() && (!introRoute || !introHits[i].transform.IsChildOf(introRoute)) && Mathf.Abs(introHits[i].normal.x)>.3f) distance=Mathf.Min(distance,Mathf.Max(0,introHits[i].distance-.01f));
            return distance;
        }

        private void ResetOpeningMotion()
        {
            introHorizontal=rollFacing=rollTime=shiftTime=verticalSpeed=previousIntroX=introFootDistance=0;
            introFacing=1; IntroDashCount=0; IntroAutoStep=true;
            IntroMoveAllowed=IntroDashAllowed=false;
            shiftArmed=sprinting=rollRequested=jumpRequested=lastTravel=lastDash=moved=dashed=otherFoot=false;
        }
        }

        public enum MobilityKind { Burrow, Grapple }
        [Serializable]
        public sealed class MobilityPoint
        {
            public MobilityKind kind;
            public Vector2 position, destination, approach;
            public float tuckWidth;
            public bool releaseInAir, chainOnHold;
        }
        public sealed class MobilityMotor
        {
            private readonly PlayerActor2D actor;
            private readonly Func<bool> allowed;
            private LineRenderer tether;
            public bool IsTraveling => boardTravel != null;
            private float chainUntil;
            public bool CanChainUp => Time.time < chainUntil && !actor.IsGrounded;
            public MobilityMotor(PlayerActor2D actor, Func<bool> allowed) { this.actor=actor; this.allowed=allowed; }
        private readonly Collider2D[] boardOverlaps = new Collider2D[24];
        private readonly RaycastHit2D[] boardHits = new RaycastHit2D[24];
        private MobilityPoint boardTravel;
        private bool travelPaused;

        public void SetTravelPaused(bool paused)
        {
            if (boardTravel == null) return;
            travelPaused = paused;
            actor.Body.simulated = !paused && boardTravel.kind != MobilityKind.Burrow;
        }
        private Vector2 boardOrigin, boardTarget, boardWaypoint;
        private float boardElapsed;
        private PlayerActor2D boardController;
        private float boardGravity;
        private int boardSpriteOrder;
        private CapsuleCollider2D boardCapsule;
        private Vector2 boardCapsuleSize;
        private Bounds boardStandingBounds;

        public bool Begin(MobilityPoint selected, LineRenderer line)
        {
            if (IsTraveling || !actor || actor.IsDead || (allowed != null && !allowed())) return false;
            chainUntil = 0;
            tether = line;
            Vector2 pos = actor.Body.position;
            var shape = actor.BodyCollider.bounds;
            float sole = pos.y - shape.min.y;
            Vector2 target = selected.destination + Vector2.up * (sole + .065f);
            if (!BoardSpaceOpen(target, shape)) return false;
            boardTravel = selected;
            boardController = actor;
            boardOrigin = actor.Body.position;
            boardTarget = target;
            boardStandingBounds = shape;
            boardElapsed = 0;
            boardGravity = actor.Body.gravityScale;
            actor.ControlsEnabled = false;
            actor.Body.gravityScale = 0;
            actor.Body.linearVelocity = Vector2.zero;
            if (selected.kind == MobilityKind.Burrow)
            {
                actor.Body.simulated = false;
                boardSpriteOrder = actor.SpriteRenderer.sortingOrder;
                // Keep the painted ground in front of the diver while their feet pass beneath it.
                actor.SpriteRenderer.sortingOrder = Mathf.Min(boardSpriteOrder, -20);
            }
            else
            {
                if (selected.tuckWidth > 0 && selected.tuckWidth < 1 && actor.BodyCollider is CapsuleCollider2D capsule)
                {
                    boardCapsule = capsule;
                    boardCapsuleSize = capsule.size;
                    capsule.size = new Vector2(boardCapsuleSize.x * Mathf.Max(.5f, selected.tuckWidth), boardCapsuleSize.y);
                }
                // Pull up on the open side of the lip before moving the capsule onto its top.
                float side = Mathf.Sign(target.x - selected.position.x);
                float clearX = selected.position.x - side * (shape.extents.x + .42f);
                boardWaypoint = selected.releaseInAir ? target : new Vector2(clearX, target.y + .14f);
                if (selected.approach != Vector2.zero)
                    boardWaypoint = selected.approach + Vector2.up * (sole + .065f);
                if (tether is LineRenderer lineRenderer)
                {
                    lineRenderer.enabled = true; lineRenderer.positionCount = 2;
                    lineRenderer.SetPosition(0, pos); lineRenderer.SetPosition(1, selected.position);
                }
            }
            return true;
        }

        private bool BoardSolid(Collider2D collider)
        {
            return collider && !collider.isTrigger && !collider.GetComponentInParent<ObjectActor2D>();
        }

        private bool BoardSpaceOpen(Vector2 centre, Bounds shape)
        {
            // The authored destination describes feet. Test the whole capsule before committing to a tunnel.
            var size = (Vector2)shape.size - Vector2.one * .025f;
            var filter = new ContactFilter2D { useTriggers = false };
            int count = Physics2D.OverlapCapsule(centre, size, CapsuleDirection2D.Vertical, 0, filter, boardOverlaps);
            for (int i = 0; i < count; i++) if (BoardSolid(boardOverlaps[i])) return false;
            return true;
        }

        public void PhysicsTick()
        {
            if (boardTravel == null) return;
            TickBoardTravel();
        }

        private void TickBoardTravel()
        {
            if (!actor || actor.IsDead) { EndBoardTravel(false); return; }
            // The satchel leaves the clock running, unlike the pause menu.
            if (travelPaused) return;
            if (allowed != null && !allowed()) { EndBoardTravel(false); return; }
            var settings = actor.Data.player;
            var body = actor.Body;
            boardElapsed += Time.fixedDeltaTime;
            if (boardTravel.kind == MobilityKind.Burrow)
            {
                float t = Mathf.Clamp01(boardElapsed / Mathf.Max(.1f, settings.burrowDuration));
                var next = Vector2.Lerp(boardOrigin, boardTarget, Mathf.SmoothStep(0, 1, t));
                next.y -= Mathf.Sin(t * Mathf.PI) * Mathf.Max(.1f, settings.burrowDepth);
                actor.transform.position = next;
                body.position = next;
                if (t >= 1) EndBoardTravel(BoardSpaceOpen(boardTarget, boardStandingBounds));
                return;
            }
            Vector2 from = body.position;
            if (Vector2.Distance(from, boardWaypoint) < .06f) boardWaypoint = boardTarget;
            Vector2 to = Vector2.MoveTowards(from, boardWaypoint, Mathf.Max(.1f, settings.grappleSpeed) * Time.fixedDeltaTime);
            Vector2 delta = to - from;
            if (!BoardStepClear(delta))
            {
                // A hook at a platform lip can be fired from just below it. Slide toward the open
                // side under a ceiling, or upward alongside a wall, using the same capsule sweep.
                var across = new Vector2(delta.x, 0);
                var up = new Vector2(0, delta.y);
                if (across.sqrMagnitude > .0001f && BoardStepClear(across)) to = from + across;
                else if (up.sqrMagnitude > .0001f && BoardStepClear(up)) to = from + up;
                else { EndBoardTravel(false); return; }
            }
            body.position = to;
            body.linearVelocity = Vector2.zero;
            if (tether is LineRenderer line) line.SetPosition(0, to);
            if (Vector2.Distance(to, boardTarget) < .025f) EndBoardTravel(true);
        }

        private bool BoardStepClear(Vector2 delta)
        {
            if (delta.sqrMagnitude < .000001f) return true;
            var direction = delta.normalized;
            var filter = new ContactFilter2D { useTriggers = false };
            int count = actor.BodyCollider.Cast(direction, filter, boardHits, delta.magnitude + .015f);
            for (int i = 0; i < count; i++)
            {
                var hit = boardHits[i];
                if (BoardSolid(hit.collider) && Vector2.Dot(hit.normal, direction) < -.05f &&
                    hit.distance < delta.magnitude + .015f) return false;
            }
            return true;
        }

        public void EndBoardTravel(bool reached)
        {
            if (boardTravel == null) return;
            var point = boardTravel;
            boardTravel = null;
            travelPaused = false;
            if (tether) tether.enabled = false;
            if (!actor || !actor.Body) return;
            var body = actor.Body;
            bool burrow = point.kind == MobilityKind.Burrow;
            if (boardCapsule)
            {
                if (!reached && !BoardSpaceOpen(body.position, boardStandingBounds))
                {
                    actor.transform.position = boardOrigin;
                    body.position = boardOrigin;
                }
                boardCapsule.size = boardCapsuleSize;
                boardCapsule = null;
            }
            if (burrow)
            {
                actor.SpriteRenderer.sortingOrder = boardSpriteOrder;
                actor.transform.position = reached ? boardTarget : boardOrigin;
            }
            body.simulated = !!(allowed == null || allowed()) && !actor.IsDead;
            if (burrow) body.position = reached ? boardTarget : boardOrigin;
            body.gravityScale = boardGravity;
            if (!body.simulated) return;
            boardController.ControlsEnabled = allowed == null || allowed();
            if (!reached) return;
            if (burrow)
            {
                body.linearVelocity = Vector2.up * Mathf.Min(4.5f, actor.Data.player.jumpForce * .48f);
                int damage = actor.Data.player.burrowDamage;
                foreach (var enemy in UnityEngine.Object.FindObjectsByType<EnemyActor2D>(FindObjectsSortMode.None))
                    if (damage > 0 && enemy && enemy.isActiveAndEnabled && !enemy.IsDead && Vector2.Distance(enemy.BodyCollider.ClosestPoint(body.position), body.position) <= 1.35f)
                        enemy.TryReceiveDamage(new ObjectDamageRequest(damage, actor.gameObject, body.position, .15f, 1.5f, ObjectDamageCause.Attack));
            }
            else if (point.releaseInAir)
            {
                body.linearVelocity = new Vector2(actor.IsFacingRight ? 2f : -2f, 1.4f);
                // Only a successful release at an authored chain point arms the next pull.
                if (point.chainOnHold) chainUntil = Time.time + .5f;
            }
        }

        }

        public sealed class StatusMotor
        {
            private readonly PlayerActor2D actor;
            private readonly Func<bool> allowed;
            private string effect = "";
            private float until, poisonAt, curseAt;
            private int curseDamage;
            public string Effect => Time.time < until ? effect : "";
            public float Until => until;
            public bool IsParalyzed => Effect == "마비";
            public StatusMotor(PlayerActor2D actor, Func<bool> allowed)
            {
                this.actor=actor; this.allowed=allowed;
                actor.Damaged += OnDamaged;
            }
            public void Dispose() { actor.Damaged -= OnDamaged; Clear(); }
            private void OnDamaged(ObjectDamageResult hit)
            {
                if (hit.IsDead || !hit.Request.Source || hit.Request.Cause == ObjectDamageCause.Environment) return;
                var source = hit.Request.Source.GetComponentInParent<EnemyActor2D>();
                if (source && source.ailment != null && !string.IsNullOrEmpty(source.ailment.effect))
                {
                    var rule = source.ailment;
                    if (!rule.attackOnly || hit.Request.Cause == ObjectDamageCause.Attack)
                        Apply(rule.effect, source.CurrentHealthRatio <= .5f && rule.enragedSeconds > 0 ? rule.enragedSeconds : rule.seconds);
                }
                if (effect == "속박" && hit.AppliedDamage > 0)
                {
                    curseDamage = hit.AppliedDamage;
                    curseAt = Time.time + hit.Request.InvulnerabilitySeconds + .01f;
                }
            }
            public void Apply(string value, float seconds)
            {
                if (effect != value) Clear();
                if (value == "혼란" && effect != value)
                {
                    var controls = actor.Data.player;
                    (controls.moveLeftKey, controls.moveRightKey) = (controls.moveRightKey, controls.moveLeftKey);
                }
                effect=value; until=Time.time+seconds;
                if (effect == "중독" && poisonAt < Time.time) poisonAt=Time.time+1;
            }
            public void Tick()
            {
                if (actor.IsDead || (allowed != null && !allowed())) return;
                if (string.IsNullOrEmpty(effect)) return;
                if (Time.time >= until) { Clear(); return; }
                if (IsParalyzed)
                {
                    actor.ControlsEnabled=false;
                    actor.Body.linearVelocity=new Vector2(0, actor.Body.linearVelocity.y);
                }
                if (effect == "중독" && Time.time >= poisonAt) { poisonAt=Time.time+1; ApplyDamage(1); }
                if (curseDamage > 0 && Time.time >= curseAt)
                {
                    if (effect == "속박") ApplyDamage(curseDamage);
                    curseDamage=0;
                }
            }
            private void ApplyDamage(int amount)
            {
                int defense=actor.Data.core.defense;
                if (defense > int.MaxValue-amount) return;
                actor.TryReceiveDamage(new ObjectDamageRequest(amount+defense, null, actor.transform.position, 0, 0, ObjectDamageCause.Environment));
            }
            public void Clear()
            {
                if (effect == "혼란")
                {
                    var controls=actor.Data.player;
                    (controls.moveLeftKey,controls.moveRightKey)=(controls.moveRightKey,controls.moveLeftKey);
                }
                if (effect == "마비" && (allowed == null || allowed())) actor.ControlsEnabled=true;
                effect="";until=0;curseDamage=0;
            }
        }
        public sealed class FootstepMotor
        {
            private readonly PlayerActor2D actor;
            private readonly Action<string,GameObject> signal;
            private float priorX, distance, airborne;
            private bool priorGrounded, initialized, side;
            public int Chapter { get; set; } = 1;
            public float WalkStride { get; set; } = .9f;
            public float RunStride { get; set; } = 1.35f;
            public FootstepMotor(PlayerActor2D actor, Action<string,GameObject> signal) { this.actor=actor;this.signal=signal; }
            public void Tick()
            {
                float x=actor.Body.position.x;
                bool grounded=actor.IsGrounded;
                if (!initialized) { priorX=x;priorGrounded=grounded;initialized=true; }
                float travelled=Mathf.Abs(x-priorX);priorX=x;
                if (actor.IsDead || !actor.ControlsEnabled) { distance=airborne=0;priorGrounded=grounded;return; }
                if (!grounded) airborne+=Time.deltaTime;
                if (grounded && !priorGrounded && airborne>.065f && actor.Body.linearVelocity.y<=1f)
                    signal?.Invoke("Player.Land",actor.gameObject);
                if (grounded) airborne=0;
                priorGrounded=grounded;
                if (!grounded || travelled>=1.75f || actor.Combat.IsDodging) return;
                float stride=Mathf.Max(.05f,actor.IsRunning?RunStride:WalkStride);
                distance+=travelled;
                if (distance<stride) return;
                distance%=stride;side=!side;
                signal?.Invoke("Foot."+Chapter+(side?".Left":".Right"),actor.gameObject);
            }
        }

        private readonly List<OwnedProjectile> projectiles = new List<OwnedProjectile>();
        private readonly List<SkillFlipbook> skillFlipbooks = new List<SkillFlipbook>();

        private void TickProjectiles()
        {
            for (int i=projectiles.Count-1; i>=0; i--)
                if (!projectiles[i].Tick(this)) projectiles.RemoveAt(i);
        }
        private void ClearProjectiles()
        {
            foreach (var shot in projectiles) shot.Dispose();
            projectiles.Clear(); skillFlipbooks.Clear();
        }
        private void TickSkillFlipbooks()
        {
            for (int i=skillFlipbooks.Count-1; i>=0; i--)
                if (!skillFlipbooks[i].Tick()) skillFlipbooks.RemoveAt(i);
        }
        private void PlaySkillFlipbook(GameObject instance, ObjectPlayerAttack settings, float seconds, bool repeat=false)
        {
            var frames=settings.visualFrames;
            float fps=settings.visualFramesPerSecond;
            var old=instance.GetComponent<ObjectSkillVisual2D>();
            if (old)
            {
                if (frames == null || frames.Length == 0) { frames=old.frames; fps=old.framesPerSecond; }
                old.enabled=false; Destroy(old);
            }
            var renderer=instance.GetComponent<SpriteRenderer>();
            if (renderer && frames != null && frames.Length > 0)
                skillFlipbooks.Add(new SkillFlipbook(renderer,frames,fps,seconds,repeat));
        }
        private void LaunchProjectile(ObjectPlayerAttack attack,Vector2 origin,float direction)
        {
            var instance=attack.effectPrefab ? Instantiate(attack.effectPrefab,origin,Quaternion.identity) : new GameObject("Player Projectile");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance,gameObject.scene);
            instance.transform.position=origin;
            var scale=instance.transform.localScale;scale.x=Mathf.Abs(scale.x)*direction;instance.transform.localScale=scale;
            foreach (var legacy in instance.GetComponents<ObjectPlayerProjectile2D>()) { legacy.enabled=false; Destroy(legacy); }
            PlaySkillFlipbook(instance,attack,attack.projectileLifetime,true);
            projectiles.Add(new OwnedProjectile(instance,attack,direction));
            ManagedWorld?.Thrown(this);
        }

        private sealed class SkillFlipbook
        {
            private readonly SpriteRenderer renderer;
            private readonly Sprite[] frames;
            private readonly float fps,seconds,started;
            private readonly bool repeat;
            public SkillFlipbook(SpriteRenderer renderer,Sprite[] frames,float fps,float seconds,bool repeat)
            {
                this.renderer=renderer;this.frames=frames;this.fps=Mathf.Max(1,fps);
                this.seconds=Mathf.Max(.01f,seconds);this.repeat=repeat;started=Time.time;
                Tick();
            }
            public bool Tick()
            {
                if (!renderer) return false;
                float age=Time.time-started;
                int index=repeat ? Mathf.FloorToInt(age*fps)%frames.Length : Mathf.Clamp(Mathf.FloorToInt(age/seconds*frames.Length),0,frames.Length-1);
                renderer.sprite=frames[index];return true;
            }
        }

        private sealed class OwnedProjectile
        {
            private readonly GameObject instance;
            private readonly ObjectPlayerAttack settings;
            private Vector2 velocity;
            private readonly float expires;
            public OwnedProjectile(GameObject instance,ObjectPlayerAttack settings,float direction)
            {
                this.instance=instance;this.settings=settings.Clone();
                velocity=Vector2.right*direction*settings.projectileSpeed;expires=Time.time+settings.projectileLifetime;
            }
            public void Dispose() { if(instance) UnityEngine.Object.Destroy(instance); }
            public bool Tick(PlayerActor2D owner)
            {
                if (!instance) return false;
                if (!owner || owner.IsDead || Time.time >= expires) { Dispose();return false; }
                velocity+=Physics2D.gravity*settings.projectileGravity*Time.fixedDeltaTime;
                Vector2 delta=velocity*Time.fixedDeltaTime;
                var hits=Physics2D.CircleCastAll(instance.transform.position,settings.projectileRadius,delta.normalized,delta.magnitude);
                Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance));
                foreach(var hit in hits)
                {
                    if(!hit.collider || hit.transform.IsChildOf(owner.transform)) continue;
                    var target=hit.collider.GetComponentInParent<ObjectActor2D>();
                    if(target)
                    {
                        if(target==owner || target.IsDead || target.Kind==ObjectKind.Player) continue;
                        target.TryReceiveDamage(new ObjectDamageRequest(settings.damage,owner.gameObject,instance.transform.position,
                            settings.targetInvulnerabilitySeconds,settings.knockback,ObjectDamageCause.Attack));
                        Dispose();return false;
                    }
                    if(!hit.collider.isTrigger && (settings.obstacleMask.value & (1<<hit.collider.gameObject.layer))!=0)
                    { Dispose();return false; }
                }
                instance.transform.position+=(Vector3)delta;return true;
            }
        }

        // Campaign state supplies bonuses; this actor applies them and owns their lifetimes.
        public sealed class LoadoutMotor
        {
            private readonly PlayerActor2D actor;
            private ObjectDefinitionData basis;
            private int healthBonus, defenseBonus, damageBonus;
            private float speedBonus, strengthTime, hasteTime, hasteAmount;
            private int strengthAmount;
            private int[] skillBonuses = Array.Empty<int>(), skillSlots = Array.Empty<int>();
            public LoadoutMotor(PlayerActor2D actor) { this.actor = actor; }
            public void Configure(ObjectDefinitionData source)
            {
                basis = source.Clone();
                strengthTime = hasteTime = 0;
            }
            public void Apply(int health, int defense, float speed, int damage, int[] ranks, int[] slots)
            {
                basis ??= actor.Data.Clone();
                healthBonus = health; defenseBonus = defense; speedBonus = speed; damageBonus = damage;
                skillBonuses = ranks != null ? (int[])ranks.Clone() : Array.Empty<int>();
                skillSlots = slots != null ? (int[])slots.Clone() : Array.Empty<int>();
                Refresh();
            }
            public void BoostStrength(float seconds, int amount)
            {
                strengthTime = Mathf.Max(0, seconds); strengthAmount = amount; Refresh();
            }
            public void BoostSpeed(float seconds, float amount)
            {
                hasteTime = Mathf.Max(0, seconds); hasteAmount = amount; Refresh();
            }
            internal void Tick()
            {
                if (!actor.ControlsEnabled || actor.IsDead || (actor.ActionAllowed != null && !actor.ActionAllowed())) return;
                bool expired = TickDuration(ref strengthTime);
                expired |= TickDuration(ref hasteTime);
                if (expired) Refresh();
            }
            private static bool TickDuration(ref float seconds)
            {
                if (seconds <= 0) return false;
                seconds = Mathf.Max(0, seconds - Time.deltaTime);
                return seconds == 0;
            }
            private void Refresh()
            {
                if (basis == null) return;
                var data = actor.Data;
                data.core.maxHealth = basis.core.maxHealth + healthBonus;
                data.core.defense = basis.core.defense + defenseBonus;
                data.core.moveSpeed = basis.core.moveSpeed + speedBonus + (hasteTime > 0 ? hasteAmount : 0);
                int damage = damageBonus + (strengthTime > 0 ? strengthAmount : 0);
                data.core.attackPower = basis.core.attackPower + damage;
                for (int i = 0; i < data.player.attacks.Count && i < basis.player.attacks.Count; i++)
                {
                    var attack = data.player.attacks[i];
                    var authored = basis.player.attacks[i];
                    if (attack == null || authored == null) continue;
                    attack.damage = authored.damage == 0 ? 0 : authored.damage + damage +
                        (i > 0 && i <= skillBonuses.Length ? skillBonuses[i - 1] : 0);
                }
                int light = data.player.attacks.FindIndex(attack => attack != null && attack.pattern == ObjectPlayerAttackPattern.Melee);
                if (light >= 0) actor.Combat.ApplyLoadout(data.core.defense, data.player.attacks[light].damage);
                for (int i = 0; i < skillSlots.Length && i + 1 < basis.player.attacks.Count; i++)
                {
                    int index = skillSlots[i];
                    if (index >= 0 && index < data.player.attacks.Count && data.player.attacks[index] != null && basis.player.attacks[i + 1] != null)
                        data.player.attacks[index].key = basis.player.attacks[i + 1].key;
                }
                if (actor.CurrentHealth > actor.MaxHealth) actor.RestoreFullHealth();
            }
        }

        public void ScaleAttackRecovery(float multiplier)
        {
            foreach (var attack in Data.player.attacks)
            {
                if (attack == null) continue;
                attack.cooldownSeconds *= multiplier;
                attack.recoverySeconds *= multiplier;
            }
        }

        public sealed class MobilityTarget
        {
            public MobilityPoint point;
            public LineRenderer tether;
        }
        public enum MobilityInputResult { None, Available, Started, Blocked }
        public MobilityInputResult TryMobilityInput(IEnumerable<MobilityTarget> targets, bool canBurrow, bool canHook,
            out MobilityTarget selected)
        {
            selected = null;
            var keyboard = Keyboard.current;
            var settings = Data.player;
            if ((ActionAllowed != null && !ActionAllowed()) || keyboard == null || settings.boardAbilityKey == Key.None ||
                Status.IsParalyzed || !ControlsEnabled || IsAttacking || IsDead || targets == null) return MobilityInputResult.None;
            Vector2 position = transform.position;
            bool chain = Mobility.CanChainUp;
            bool aimHigh = keyboard.upArrowKey.isPressed || chain;
            float best = float.PositiveInfinity;
            foreach (var candidate in targets)
            {
                if (candidate?.point == null) continue;
                var point = candidate.point;
                Vector2 offset = point.position - position;
                bool burrow = point.kind == MobilityKind.Burrow;
                if (burrow ? !canBurrow || !IsGrounded : !canHook || point.destination.y + 1f < position.y) continue;
                float range = burrow ? settings.burrowRange : settings.grappleRange;
                if (offset.sqrMagnitude > range * range) continue;
                float score = offset.magnitude / Mathf.Max(.1f, range);
                if (burrow == aimHigh) score += 1.1f;
                // Above an aerial release, aiming up should chain to a reachable higher hook.
                // Keep this one as a fallback when there is no next hook in range.
                if (!burrow && aimHigh && !IsGrounded && point.releaseInAir && position.y >= point.destination.y)
                    score += 1.1f;
                if (!burrow && Mathf.Abs(offset.x) > 1f && (offset.x > 0) != IsFacingRight) score += .18f;
                if (score >= best) continue;
                selected = candidate; best = score;
            }
            if (selected == null) return MobilityInputResult.None;
            var key = keyboard[settings.boardAbilityKey];
            bool continueUp = chain && key.isPressed && selected.point.kind == MobilityKind.Grapple &&
                !selected.point.releaseInAir && selected.point.position.y > position.y;
            if (!key.wasPressedThisFrame && !continueUp) return MobilityInputResult.Available;
            return Mobility.Begin(selected.point, selected.tether) ? MobilityInputResult.Started : MobilityInputResult.Blocked;
        }

    }
}
