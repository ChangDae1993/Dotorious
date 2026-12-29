using System;
using System.Collections.Generic;
using JYW.FrameWork;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JYW.Game.ObjectMaker
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    public sealed partial class PlayerActor2D : ObjectActor2D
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
            else { combat?.DrawMotion(); mobility?.DrawTether(); Footsteps.Tick(); }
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
        private readonly List<Collider2D> attackContacts = new List<Collider2D>(16);
        private readonly List<Collider2D> attachedColliders = new List<Collider2D>();
        private float moveInput;
        private bool runInput;
        private bool grounded;
        private bool wasGrounded;
        private bool jumpAscending;
        // A step off a ledge grants one late jump. A jump or a scripted move spends it.
        private const float LedgeGrace = .085f;
        private float lastSupportTime = float.NegativeInfinity;
        private Vector2 lastSupport;
        private float bufferedJumpUntil = -1f;
        private void ClearJumpWindow()
        {
            lastSupportTime = float.NegativeInfinity;
            bufferedJumpUntil = -1f;
        }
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
        private float thrustScale;
        private Vector2 lastDashPosition;
        private readonly RaycastHit2D[] dashObstacles = new RaycastHit2D[32];

        public bool IsGrounded => Opening != null ? Opening.IsGrounded : grounded;
        public RaycastHit2D GroundHit { get; private set; }
        public bool IsAttacking => attackPhase != AttackPhase.None;
        public int CurrentAttackIndex => attackIndex;
        public int CurrentComboStep => comboStep;
        public float GetAttackCooldownRemaining(int index) =>
            index >= 0 && index < nextAttackAt.Length ? Mathf.Max(0f, nextAttackAt[index] - Time.time) : 0f;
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
                    ClearJumpWindow();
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
            ClearJumpWindow();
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
            if (Mathf.Abs(moveInput) > .001f) combat?.ForgetGateRecoil();
            if (Mathf.Abs(moveInput) > 0.001f && actor != null &&
                (!IsAttacking || (attackPhase != AttackPhase.Active && combat?.CurrentMove != ObjectCombatMove.Counter &&
                 Settings.attacks[attackIndex].pattern == ObjectPlayerAttackPattern.Melee)))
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
            if (combat?.IsPlunging == true || (combat?.CurrentMove == ObjectCombatMove.Launcher &&
                !combat.ChaseReady && attackPhase != AttackPhase.Recovery)) return false;
            if (!grounded && (Time.time - lastSupportTime > LedgeGrace ||
                body.linearVelocity.y > .05f || (body.position - lastSupport).sqrMagnitude > 1f))
                return false;

            if (combat?.ChaseReady == true) combat.BeginChase();
            combat?.ForgetGateRecoil();
            ClearJumpWindow();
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

        public bool TryStartAttack(int index) => TryStartAttack(index, ObjectCombatMove.Normal);

        public bool TryStartAttack(int index, ObjectCombatMove move)
        {
            if (!ControlsEnabled || Time.time < hitLockUntil || (ActionAllowed != null && !ActionAllowed())) return false;
            EnsureRuntimeArrays();
            if (actor == null || actor.IsDead || Settings == null || Time.timeScale <= 0f ||
                Settings.attacks == null || index < 0 || index >= Settings.attacks.Count)
                return false;

            ObjectPlayerAttack attack = Settings.attacks[index];
            if (attack == null || attack.key == Key.None || !Combat.ValidMove(index, move))
                return false;

            bool link = false;
            float earliestContact = 0f;
            if (IsAttacking && Combat.CanCancelInto(index, move))
            {
                // A skill still on cooldown must never spend the current hit.
                if (Time.time < nextAttackAt[index] && move != ObjectCombatMove.Counter) return false;
                link = Combat.IsSkillLink(index);
                // A projectile has a single chance to connect at point-blank range. Allow
                // skill-to-throw cancels to use the same protection timing as punch links.
                if (link || attack.pattern == ObjectPlayerAttackPattern.Projectile)
                    earliestContact = Combat.LinkSafeAt;
                FinishAttack(Settings.attacks[attackIndex]);
                if (index == Combat.BasicIndex) nextAttackAt[index] = Time.time;
            }
            if (IsAttacking)
            {
                if (index != attackIndex || comboStep + 1 >= attack.comboSteps || move != Combat.CurrentMove ||
                    (move != ObjectCombatMove.Normal && move != ObjectCombatMove.AirStrike))
                    return false;

                float total = attack.inputDelaySeconds + attack.activeSeconds +
                              attack.recoverySeconds;
                float remaining = Mathf.Max(0f, total - (Time.time - attackStepStartedAt));
                if (remaining > attack.comboInputWindowSeconds)
                    return false;

                queuedCombo = true;
                return true;
            }

            if (Time.time < nextAttackAt[index] && move != ObjectCombatMove.Counter)
                return false;

            StartAttackStep(index, 0, move, link);
            phaseEndsAt = Mathf.Max(phaseEndsAt, earliestContact);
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
            if (grounded && body && ControlsEnabled && body.simulated && mobility?.IsTraveling != true)
            {
                lastSupportTime = Time.time;
                lastSupport = body.position;
            }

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
            Combat.ReadRunInput(keyboard);
            SetMoveInput(horizontal);

            bool releasedHook = mobility?.ReleasedThisFrame == true;
            if (releasedHook) ClearJumpWindow();
            else
            {
                if (WasPressedThisFrame(keyboard, Settings.jumpKey))
                    bufferedJumpUntil = Time.time + Mathf.Max(0, Settings.combat.inputBuffer);
                if (Time.time <= bufferedJumpUntil && !Combat.LaunchPressed(keyboard)) TryJump();
            }

            if (Settings.attacks == null)
                return;
            for (int i = 0; i < Settings.attacks.Count; i++)
            {
                ObjectPlayerAttack attack = Settings.attacks[i];
                // V is also an equip slot. Consume only the hook command so Z can still strike on release.
                if (releasedHook && attack?.key == Settings.boardAbilityKey) continue;
                if (attack != null && WasPressedThisFrame(keyboard, attack.key))
                {
                    // Keep only the most recent press. A successful native combo input already
                    // owns its next step and must never also enqueue another attack.
                    var move = Combat.CommandFor(i, keyboard);
                    Combat.BufferAttack(!Combat.RollPending && TryStartAttack(i, move) ? -1 : i, move);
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

        private void StartAttackStep(int index, int step, ObjectCombatMove move, bool link = false)
        {
            ObjectPlayerAttack attack = Settings.attacks[index];
            attackIndex = index;
            comboStep = Mathf.Clamp(step, 0, attack.comboSteps - 1);
            queuedCombo = false;
            damagedThisStep.Clear();
            ClearSkillVisual();
            Combat.StartStep(move, link);
            attackDirection = actor.IsFacingRight ? 1f : -1f;
            lastDashPosition = body.position;
            attackPhase = AttackPhase.InputDelay;
            attackStepStartedAt = Time.time;
            phaseEndsAt = Time.time + Combat.Windup(attack.inputDelaySeconds);

            // Do not blend the generic dash attack out underneath a dedicated roll clip.
            if (combat?.IsDodging != true || !Settings.motion?.roll)
                actor.SetPlayerAttackAnimation(true, Combat.PoseAttack(attackIndex), Combat.PoseStep(comboStep, attack.comboSteps));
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
            if (Combat.IsPlunging && Combat.Descend(attack)) return;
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
                        phaseEndsAt += Combat.Recovery(attack.recoverySeconds);
                        break;
                    case AttackPhase.Recovery:
                        if (queuedCombo && comboStep + 1 < attack.comboSteps)
                            StartAttackStep(attackIndex, comboStep + 1, Combat.CurrentMove);
                        else
                            FinishAttack(attack);
                        break;
                }
            }
            if (attackPhase == AttackPhase.Active) TickSkill(attack);
            if (Combat.ChaseReady && Time.time <= bufferedJumpUntil) TryJump();
        }

        private Vector2 SkillOrigin(ObjectPlayerAttack attack)
        {
            Vector2 origin = ResolveAttackHitboxCenter(attackDirection, 0f);
            return origin + new Vector2(attack.effectOffset.x * attackDirection, attack.effectOffset.y);
        }

        private void BeginSkill(ObjectPlayerAttack attack)
        {
            Combat.FaceCounterTarget();
            StrikeStarted?.Invoke(attackIndex, comboStep, Combat.CurrentMove);
            if (attack.pattern == ObjectPlayerAttackPattern.Melee)
            {
                // Turning during the wind-up is allowed. Keep the pose and damage on the
                // same side for the remainder of this swing.
                attackDirection = actor.IsFacingRight ? 1f : -1f;
                return;
            }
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
                thrustScale = scale.x;
            }
            skillVisual.transform.localScale = scale;
            PlaySkillFlipbook(skillVisual, attack, attack.activeSeconds);
        }

        private void TickSkill(ObjectPlayerAttack attack, bool ending = false)
        {
            if (skillVisual != null) skillVisual.transform.position = SkillOrigin(attack);
            if (attack.damage <= 0 || attack.range <= 0f) return;
            if (attack.pattern == ObjectPlayerAttackPattern.Melee)
            {
                // Player and enemy bodies can pass through each other. Include the front half
                // of our body at point blank without extending the outer authored reach.
                Vector2 end = ResolveAttackHitboxCenter(attackDirection, 0f) + Vector2.right * (attackDirection * attack.range);
                Combat.Swing(end, attack);
            }
            else if (attack.pattern == ObjectPlayerAttackPattern.GrowingThrust)
            {
                Vector2 origin = SkillOrigin(attack);
                Vector2 forward = Vector2.right * attackDirection;
                var wall = RaycastTerrain(origin, forward, attack.range, attack.obstacleMask);
                float reach = wall ? wall.distance : attack.range;
                if (skillVisual)
                {
                    var scale = skillVisual.transform.localScale;
                    scale.x = thrustScale * (reach / attack.range);
                    skillVisual.transform.localScale = scale;
                }
                float progress = ending ? 1f : Mathf.Clamp01((Time.time - (phaseEndsAt - attack.activeSeconds)) / Mathf.Max(0.01f, attack.activeSeconds * 0.65f));
                float length = reach * progress;
                if (length > 0f) DamageBox(origin + forward * (length * .5f),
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
            int count = Physics2D.OverlapBox(center, size, 0f, ContactFilter2D.noFilter, attackContacts);
            for (int i = 0; i < count; i++)
            {
                var hit = attackContacts[i];
                if (!hit) continue;
                var target = hit.GetComponentInParent<ObjectActor2D>();
                if (target == null || target == actor || target.IsDead || target.Kind == ObjectKind.Player ||
                    damagedThisStep.Contains(target)) continue;
                Vector2 delta = (Vector2)hit.bounds.center - body.position;
                if (attack.pattern == ObjectPlayerAttackPattern.Melee && Combat.BehindSwing(delta.x * attackDirection)) continue;
                if (delta.sqrMagnitude > .0001f && RaycastTerrain(body.position, delta.normalized, delta.magnitude, attack.obstacleMask))
                    continue;
                if (target.TryReceiveDamage(Combat.HitRequest(attack, target)))
                {
                    damagedThisStep.Add(target);
                    Combat.ConfirmHit(target, Combat.Step);
                }
            }
        }

        private void ClearSkillVisual()
        {
            if (skillVisual != null) Destroy(skillVisual);
            skillVisual = null;
        }

        private void FinishAttack(ObjectPlayerAttack attack)
        {
            ClearSkillVisual();
            int finishedIndex = attackIndex;
            if (finishedIndex >= 0 && finishedIndex < nextAttackAt.Length)
                nextAttackAt[finishedIndex] = Time.time + attack.cooldownSeconds;

            combat?.EndStep();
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
            combat?.EndStep();
            attackPhase = AttackPhase.None;
            attackIndex = -1;
            comboStep = -1;
            queuedCombo = false;
            damagedThisStep.Clear();
            ResetAttackAnimatorParameters();
        }

        private void OnActorDamaged(ObjectDamageResult result)
        {
            ClearJumpWindow();
            combat?.BreakChain();
            CancelAttack();
            combat?.BufferAttack(-1);
            hitLockUntil = Time.time + Mathf.Max(0f, Data != null ? Data.hit.hitStopSeconds : 0f);
            StopLocomotionSound();
            SetMoveInput(0f);
        }

        private void OnActorDied(ObjectActor2D deadActor)
        {
            mobility?.EndBoardTravel(false);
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
            private readonly Dictionary<Sprite, (Vector2[] soles, Vector2 center)> footprints = new();
            private Vector2 center, steadyCenter, centerVelocity;
            private bool tracking, mirrored;
            private Transform adjusted;
            private float originalHeight, drawnHeight, pivotAboveSole;

            public void RestoreHeight()
            {
                if (adjusted && Mathf.Approximately(adjusted.localScale.y, drawnHeight))
                {
                    var scale = adjusted.localScale;
                    scale.y = originalHeight;
                    adjusted.localScale = scale;
                }
                adjusted = null;
            }

            // A change of painted stride can move the middle of the body by several pixels even
            // on level ground. Measure each pose once. Keep the individual toes for slope tests.
            public Vector2[] Footprint(Sprite sprite)
            {
                if (!footprints.TryGetValue(sprite, out var pose))
                {
                    pose = Measure(sprite);
                    footprints.Add(sprite, pose);
                }
                center = pose.center;
                pivotAboveSole = 0;
                foreach (var p in pose.soles) pivotAboveSole = Mathf.Max(pivotAboveSole, -p.y);
                return pose.soles;
            }

            private static (Vector2[], Vector2) Measure(Sprite sprite)
            {
                var texture = sprite.texture;
                if (!texture.isReadable || sprite.packed) return (sprite.vertices, Vector2.zero);
                var rect = sprite.rect;
                var pivot = sprite.pivot;
                var points = new List<Vector2>();
                Vector2 sum = Vector2.zero;
                int count = 0;
                for (int x = 2; x < rect.width; x += 5)
                {
                    bool bottom = false;
                    for (int y = 0; y < rect.height; y += 4)
                    {
                        if (texture.GetPixel((int)rect.x + x, (int)rect.y + y).a < .5f) continue;
                        sum += new Vector2(x + .5f, y + .5f);
                        ++count;
                        if (bottom || y >= pivot.y) continue;
                        int toe = y;
                        while (toe > 0 && texture.GetPixel((int)rect.x + x, (int)rect.y + toe - 1).a >= .5f) --toe;
                        points.Add((new Vector2(x + .5f, toe) - pivot) / sprite.pixelsPerUnit);
                        bottom = true;
                    }
                }
                return (points.ToArray(), count > 0 ? (sum / count - pivot) / sprite.pixelsPerUnit : Vector2.zero);
            }

            public Vector3 FootOffset(SpriteRenderer renderer, float lift, float limit, float slope = 0)
            {
                var art = renderer.transform;
                Vector2 offset = Vector2.up * lift;
                if (previous == null && center != Vector2.zero)
                {
                    var point = center;
                    if (renderer.flipX) point.x = -point.x;
                    if (renderer.flipY) point.y = -point.y;
                    Vector2 target = (Vector2)art.TransformVector(point) + offset;
                    bool facing = renderer.flipX ^ (art.lossyScale.x < 0f);
                    if (!tracking || mirrored != facing)
                    {
                        centerVelocity = Vector2.zero;
                        steadyCenter = target;
                    }
                    tracking = true;
                    mirrored = facing;
                    if (Time.deltaTime > 0f)
                        steadyCenter = Vector2.SmoothDamp(steadyCenter, target, ref centerVelocity, .089f);
                    Vector2 delta = steadyCenter - target;
                    // Preserve the contact at ledges and on inclines. Only the artwork follows
                    // the pose correction, never the rigidbody, hitboxes, camera or input.
                    offset.x = Mathf.Clamp(delta.x, -limit, limit);
                    // The drawn head-to-boot distance also changes between poses. Register that
                    // height around the sole rather than pushing the entire boot into the floor.
                    float soleDepth = pivotAboveSole * Mathf.Abs(art.lossyScale.y);
                    float height = soleDepth + target.y - lift;
                    if (height > .1f && !renderer.flipY && Mathf.Abs(delta.y) > .0001f)
                    {
                        float stretch = Mathf.Clamp(delta.y / height, -.052f, .052f);
                        var scale = art.localScale;
                        adjusted = art;
                        originalHeight = scale.y;
                        drawnHeight = originalHeight * (1f + stretch);
                        scale.y = drawnHeight;
                        art.localScale = scale;
                        offset.y += soleDepth * stretch;
                        delta.y -= height * stretch;
                    }
                    // Alternate feet on a slope straddle different heights. Let the trailing
                    // foot leave the slope briefly, while keeping flat-ground contact tight.
                    float stride = Mathf.Min(.05f, Mathf.Abs(slope) * .24f);
                    offset.y += Mathf.Clamp(delta.y, -.024f - .5f * stride, .015f + stride);
                }
                return art.parent.InverseTransformVector(offset);
            }

            public void Draw(SpriteRenderer renderer, ObjectPlayerMotionSettings profile, bool grounded,
                float verticalSpeed, bool show, float rollProgress)
            {
                RestoreHeight();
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
                if (!grounded || !show || clip) tracking = false;
                if (clip)
                {
                    float seconds = progress >= 0 ? Mathf.Clamp01(progress) * clip.length : Time.time - phaseStarted;
                    clip.SampleAnimation(renderer.gameObject, Mathf.Min(seconds, clip.length));
                }
                contactSeconds = Mathf.Max(0, contactSeconds - Time.deltaTime);
            }
        }

        public sealed partial class CombatMotor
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
            private float baseReach, baseKnockback, attackUntil = -1, dodgeUntil = -1;
            private int bufferedAttack = -1;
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

            internal void BufferAttack(int index, ObjectCombatMove move = ObjectCombatMove.Normal)
            {
                bufferedAttack = index;
                bufferedMove = move;
                attackUntil = index < 0 ? -1f : Time.time + tuning.inputBuffer;
            }

            // Sample a tap before the native attack scan. On a shared release frame, let Z
            // wait in its usual buffer so it can turn into a counter only after real contact.
            internal bool RollPending => Time.time <= dodgeUntil && !IsDodging && DodgeSlot >= 0 &&
                controller.GetAttackCooldownRemaining(DodgeSlot) <= dodgeUntil - Time.time;

            internal void ReadRunInput(Keyboard keyboard)
            {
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
                if (controller.IsGrounded) airSustains = 0;
                Observe();
                if (Time.time <= dodgeUntil && TryRoll()) dodgeUntil = -1;
                // Observe the new roll before testing its counter window on the next frame.
                else if (bufferedAttack >= 0 && (Time.time > attackUntil ||
                    !RollPending && controller.TryStartAttack(bufferedAttack, BufferedCommand())))
                    BufferAttack(-1);
                Observe();
                if (guarding && (!IsDodging || Time.time >= guardUntil)) EndGuard();
                if (rollVisual)
                {
                    float progress = Mathf.Clamp01((Time.time - rollStarted) / rollDuration);
                    rollVisual.localRotation = restRotation * Quaternion.Euler(0, 0,
                        rollDirection * 360f * Mathf.SmoothStep(0, 1, progress));
                    if (progress >= 1 || !IsDodging) EndRoll();
                }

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
                bool grappling = controller.mobility?.IsGrappling == true;
                bool show = controller.isActiveAndEnabled && (controller.ControlsEnabled || grappling) && !actor.IsDead && (!controller.IsAttacking || rolling);
                if (show && actor.Animator && actor.Animator.isActiveAndEnabled)
                    show = actor.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Animator.StringToHash(ObjectAnimatorGraph2D.HitParameter);
                float progress = RollProgress(rolling);
                motion.Draw(actor.SpriteRenderer, actor.Data.player.motion, controller.IsGrounded,
                    grappling ? controller.mobility.PullSpeedY : actor.Body.linearVelocity.y, show, progress);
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
                var vertices = motion.Footprint(renderer.sprite);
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
                visualFootOffset = motion.FootOffset(renderer, offset, limit, support.normal.x);
                artwork.localPosition += visualFootOffset;
            }

            private void Observe()
            {
                int attack = controller.CurrentAttackIndex, step = controller.CurrentComboStep;
                if (attack == lastAttack && step == lastStep) return;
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
            }

            private void TuneStrike()
            {
                if (light == null) return;
                bool finish = ComboIndex == 3 && CurrentMove == ObjectCombatMove.Normal;
                light.damage = damage + (finish ? tuning.finisherBonus : 0);
                light.range = baseReach + (finish ? .16f : 0);
                light.knockback = baseKnockback + (finish ? .35f : 0);
            }

            private void AimChase()
            {
                if (tuning.chaseDistance <= 0 || CurrentMove == ObjectCombatMove.Plunge) return;
                var ownBounds = actor.BodyCollider.bounds;
                chaseFacing = actor.IsFacingRight ? 1 : -1;
                if (CurrentMove == ObjectCombatMove.Counter && counterTarget && !counterTarget.IsDead && counterTarget.BodyCollider)
                {
                    var bounds = counterTarget.BodyCollider.bounds;
                    float gap = Mathf.Abs(bounds.center.x - ownBounds.center.x) - bounds.extents.x - ownBounds.extents.x;
                    if (gap < 3.6f && Mathf.Abs(bounds.center.y - ownBounds.center.y) < 1.75f)
                        chaseRemaining = Mathf.Clamp(gap - .7f, 0, 1.35f);
                    return;
                }
                if (!controller.IsGrounded) return;
                float closest = float.PositiveInfinity;
                var center = ownBounds.center;
                int count = Physics2D.OverlapCircle(center, light.range + tuning.chaseDistance + ownBounds.extents.x,
                    ContactFilter2D.noFilter, controller.attackContacts);
                for (int i = 0; i < count; i++)
                {
                    var collider = controller.attackContacts[i];
                    var target = collider.GetComponentInParent<ObjectActor2D>();
                    if (!target || target.Kind != ObjectKind.Monster || target.IsDead || !target.BodyCollider) continue;
                    var bounds = target.BodyCollider.bounds;
                    if (Mathf.Abs(bounds.center.y - center.y) > (bounds.extents.y + ownBounds.extents.y) * .65f) continue;
                    float forward = (bounds.center.x - center.x) * chaseFacing;
                    if (forward <= 0) continue;
                    Vector2 delta = bounds.center - center;
                    if (controller.RaycastTerrain(center, delta.normalized, delta.magnitude, light.obstacleMask)) continue;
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
                if (IsPlunging) DrivePlunge();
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
                bool counter = CurrentMove == ObjectCombatMove.Counter;
                if (chaseRemaining > 0 && attack == LightSlot && (counter || controller.MoveInput * chaseFacing >= 0))
                {
                    float distance = Mathf.Min(chaseRemaining, (counter ? 14f : 4.5f) * Time.fixedDeltaTime);
                    var filter = new ContactFilter2D();
                    filter.SetLayerMask(actor.Data.player.groundMask);
                    filter.useTriggers = false;
                    int count = body.Cast(Vector2.right * chaseFacing, filter, obstacles, distance + .02f);
                    for (int i = 0; i < count; i++)
                        if (Mathf.Abs(obstacles[i].normal.x) > .5f)
                            distance = Mathf.Min(distance, Mathf.Max(0, obstacles[i].distance - .02f));
                    extra = chaseFacing * distance / Time.fixedDeltaTime;
                    chaseRemaining -= distance;
                    if (counter) lastSpeed = 0;
                }
                body.linearVelocity = GuideChase(new Vector2(lastSpeed + extra, velocity.y));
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
                EndChase();
                shiftHeld = false;
                if (lastAttack == LightSlot && light != null)
                {
                    light.damage = damage;
                    light.range = baseReach;
                    light.knockback = baseKnockback;
                }
                BufferAttack(-1);
                dodgeUntil = -1;
                chaseRemaining = lastSpeed = 0;
                lastAttack = lastStep = -1;
            }

            public void Dispose()
            {
                RestoreStandingSize();
                ResetAction();
                motion.RestoreHeight();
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
            private Transform adjustedArt;
            private Vector3 authoredPosition, adjustedPosition;
            private float introRollDuration;
            private bool moveAllowed;
            public bool IntroMoveAllowed
            {
                get => moveAllowed;
                set { moveAllowed = value; if (!value) RestoreOpeningArt(); }
            }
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
            private void RestoreOpeningArt()
            {
                motion.RestoreHeight();
                // A timeline may already have replaced our pose. Leave its authored keys intact.
                if (adjustedArt && adjustedArt.localPosition == adjustedPosition)
                    adjustedArt.localPosition = authoredPosition;
                adjustedArt = null;
            }

            public void DrawMotion()
            {
                RestoreOpeningArt();
                var renderer = actor.SpriteRenderer;
                var profile = actor.Data.player.motion;
                bool grounded = IsGrounded;
                motion.Draw(renderer, profile, grounded, verticalSpeed, IntroMoveAllowed,
                    rollTime > .0001f ? 1 - rollTime / Mathf.Max(.01f, introRollDuration) : -1);
                if (!IntroMoveAllowed || !grounded || !renderer || !renderer.sprite ||
                    renderer.transform == actor.transform || profile == null || profile.soleAdjustment <= 0) return;

                // The intro uses a kinematic player and its own physics scene. Sample the
                // snow under each painted foot, including the sloped road into the village.
                var art = renderer.transform;
                if (!art.parent) return;
                var points = motion.Footprint(renderer.sprite);
                var left = new Vector2(0, float.PositiveInfinity);
                var right = left;
                foreach (var point in points)
                {
                    var local = point;
                    if (renderer.flipX) local.x = -local.x;
                    if (renderer.flipY) local.y = -local.y;
                    if (local.y >= 0) continue;
                    Vector2 world = art.TransformPoint(local);
                    if (local.x < 0 && world.y < left.y) left = world;
                    if (local.x >= 0 && world.y < right.y) right = world;
                }
                float gap = float.PositiveInfinity;
                if (!float.IsInfinity(left.y)) gap = left.y - OpeningFloor(left.x);
                if (!float.IsInfinity(right.y)) gap = Mathf.Min(gap, right.y - OpeningFloor(right.x));
                if (float.IsInfinity(gap)) return;
                float offset = Mathf.Clamp(-gap, -profile.soleAdjustment, profile.soleAdjustment);
                adjustedArt = art;
                authoredPosition = art.localPosition;
                adjustedPosition = authoredPosition + motion.FootOffset(renderer, offset, profile.soleAdjustment);
                art.localPosition = adjustedPosition;
            }

        private float introHorizontal, introFacing = 1, rollFacing, rollTime, shiftTime, verticalSpeed;
        private float previousIntroX, introFootDistance;
        private float jumpBuffer, ledgeTime;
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
            if (!IntroMoveAllowed) jumpBuffer = ledgeTime = 0;
            else
            {
                ledgeTime = grounded ? LedgeGrace : Mathf.Max(0, ledgeTime - dt);
                jumpBuffer = jumpRequested ? Mathf.Max(dt, data.player.combat.inputBuffer) : Mathf.Max(0, jumpBuffer - dt);
            }
            bool takeOff = jumpBuffer > 0 && ledgeTime > 0;
            if (travelled > .001f) {
                if (lastTravel && !moved) { movedCallback?.Invoke(); moved = true; }
                if (lastDash) { ++IntroDashCount; if (!dashed) dashedCallback?.Invoke(); dashed = true; }
                if (IntroMoveAllowed && grounded && !takeOff && rollTime <= 0 && travelled < 1) {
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
                introAnimator.SetBool("IsGrounded",grounded && !takeOff);
                bool rollClip = rolling && data.player.motion?.roll;
                introAnimator.SetBool("IsRunning",sprinting || (rolling && !rollClip));
                introAnimator.SetFloat("MoveSpeed",rollClip ? Mathf.Abs(introHorizontal)*speed : distance/dt);
            }
            if (rollTime > 0 && !data.player.motion?.roll) introVisual.Rotate(0,0,-rollFacing*dt*1800);
            else introVisual.localRotation = Quaternion.identity;
            if (takeOff) {
                jumpBuffer = ledgeTime = 0;
                verticalSpeed = data.player.jumpForce; signal?.Invoke("Player.Jump",introBody.gameObject);
            }
            jumpRequested = false;
            float height = introBody.position.y;
            if (grounded && verticalSpeed <= 0 && floor - nextFloor < .24f) height = nextFloor;
            if (height > nextFloor+.001f || verticalSpeed > 0) {
                float gravity = cfg.gravity * data.player.gravityScale;
                verticalSpeed -= gravity * (verticalSpeed < 0f ? data.player.fallGravityMultiplier : 1f) * dt;
                height = Mathf.Max(nextFloor,height+verticalSpeed*dt);
                if (height <= nextFloor)
                {
                    verticalSpeed = 0;
                    introFootDistance = 0;
                    signal?.Invoke("Player.Land",introBody.gameObject);
                }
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
            jumpBuffer = ledgeTime = 0;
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
            public bool IsGrappling => boardTravel?.kind == MobilityKind.Grapple;
            public bool ReleasedThisFrame => releasedFrame == Time.frameCount;
            public bool HookObstructed => Time.time < obstructionUntil;
            private float obstructionUntil;
            internal float PullSpeedY { get; private set; }
            private int releasedFrame = -1;
            private Vector2 lastStandingPosition;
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
        private float boardGravity;
        private int boardSpriteOrder;
        private CapsuleCollider2D boardCapsule;
        private Vector2 boardCapsuleSize;
        private Bounds boardStandingBounds;

        public bool Begin(MobilityPoint selected, LineRenderer line)
        {
            if (selected == null || IsTraveling || !actor || actor.IsDead || !actor.Body || !actor.BodyCollider ||
                (allowed != null && !allowed())) return false;
            chainUntil = 0;
            obstructionUntil = 0;
            Vector2 pos = actor.Body.position;
            var shape = actor.BodyCollider.bounds;
            float sole = pos.y - shape.min.y;
            Vector2 target = selected.destination + Vector2.up * (sole + .065f);
            if (!BoardSpaceOpen(target, shape)) return false;
            boardTravel = selected;
            tether = line;
            boardOrigin = lastStandingPosition = pos;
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
                actor.grounded = actor.wasGrounded = false;
                actor.GroundHit = default;
                actor.SetLocomotionAnimation(0, false);
                if (Mathf.Abs(boardWaypoint.x - pos.x) > .1f) actor.SetFacing(boardWaypoint.x - pos.x);
                PullSpeedY = (boardWaypoint - pos).normalized.y * actor.Settings.grappleSpeed;
                if (tether)
                {
                    tether.positionCount = 9;
                    DrawTether();
                    tether.enabled = true;
                }
            }
            return true;
        }

        // Read edges even while the motor owns movement. Holding the original key still chains.
        public bool TryReleaseInput()
        {
            var keys = Keyboard.current;
            if (!IsGrappling || travelPaused || keys == null || Time.timeScale <= 0 || !actor ||
                actor.IsDead || actor.Status.IsParalyzed || (allowed != null && !allowed())) return false;
            var settings = actor.Settings;
            bool drop = WasPressedThisFrame(keys, settings.boardAbilityKey);
            if (!drop && !WasPressedThisFrame(keys, settings.jumpKey)) return false;

            // The jump key carries a little of the actual ascent, never a new midair jump.
            float lift = drop || boardElapsed <= 0 ? 0 : Mathf.Clamp(PullSpeedY * .36f, 0, settings.jumpForce * .55f);
            releasedFrame = Time.frameCount;
            EndBoardTravel(false);
            actor.Body.linearVelocity = Vector2.up * lift;
            actor.jumpAscending = lift > 0;
            actor.RefreshGrounded();
            return true;
        }

        internal void DrawTether()
        {
            if (!IsGrappling || !tether) return;
            // Render from the interpolated sprite each frame, including frames without a physics tick.
            Vector2 anchor = tether.transform.position;
            var bounds = actor.SpriteRenderer.bounds;
            float grip = Mathf.Min(.36f, bounds.extents.x * .83f);
            Vector2 hand = (Vector2)bounds.center + Vector2.right * (actor.IsFacingRight ? grip : -grip);
            Vector2 span = anchor - hand;
            float slack = Mathf.Min(.18f, span.magnitude * .05f) * (1 - Mathf.Clamp01(boardElapsed / .13f));
            Vector2 normal = Vector2.Perpendicular(span.normalized);
            int segments = tether.positionCount - 1;
            for (int i = 0; i <= segments; ++i)
            {
                float t = (float)i / segments;
                float wave = Mathf.Sin(t * Mathf.PI) * Mathf.Sin(t * Mathf.PI * 2 - boardElapsed * 28);
                tether.SetPosition(i, Vector2.Lerp(hand, anchor, t) + normal * (slack * wave));
            }
        }

        private bool BoardSolid(Collider2D collider)
        {
            return collider && !collider.isTrigger && !collider.GetComponentInParent<ObjectActor2D>();
        }

        private bool BoardSpaceOpen(Vector2 centre, Bounds shape, bool crossing = false)
        {
            // The authored destination describes feet. Test the whole capsule before committing to a tunnel.
            var size = (Vector2)shape.size - Vector2.one * .025f;
            var filter = new ContactFilter2D { useTriggers = false };
            int count = Physics2D.OverlapCapsule(centre, size, CapsuleDirection2D.Vertical, 0, filter, boardOverlaps);
            for (int i = 0; i < count; i++)
            {
                var surface = boardOverlaps[i];
                if (!BoardSolid(surface)) continue;
                // Passing up through a moss foothold must not count as being trapped in rock.
                if (crossing && surface.usedByEffector && surface.TryGetComponent<PlatformEffector2D>(out var platform) &&
                    platform.useOneWay && centre.y - shape.extents.y < surface.bounds.max.y) continue;
                return false;
            }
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
            // A menu also suspends explicit physics steps in a local scene.
            if (travelPaused) return;
            if ((allowed != null && !allowed()) || IsGrappling && actor.Status.IsParalyzed)
            { EndBoardTravel(false); return; }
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
            float step = Mathf.Max(.1f, settings.grappleSpeed) * Time.fixedDeltaTime;
            Vector2 to = Vector2.MoveTowards(from, boardWaypoint, step);
            Vector2 delta = to - from;
            if (!BoardStepClear(delta))
            {
                // A hook at a platform lip can be fired from just below it. Slide toward the open
                // side under a ceiling, or upward alongside a wall, using the same capsule sweep.
                // Keep the pull speed along the free axis instead of slowing to a crawl at a lip.
                var across = new Vector2(Mathf.Clamp(boardWaypoint.x - from.x, -step, step), 0);
                var up = new Vector2(0, Mathf.Clamp(boardWaypoint.y - from.y, -step, step));
                if (across.sqrMagnitude > .0001f && BoardStepClear(across)) to = from + across;
                else if (up.sqrMagnitude > .0001f && BoardStepClear(up)) to = from + up;
                else
                {
                    obstructionUntil = Time.time + .8f;
                    EndBoardTravel(false);
                    return;
                }
            }
            PullSpeedY = (to.y - from.y) / Time.fixedDeltaTime;
            if (Mathf.Abs(to.x - from.x) > .01f) actor.SetFacing(to.x - from.x);
            body.position = to;
            body.linearVelocity = Vector2.zero;
            // A narrow slit may fit the tucked body only. Never rewind a manual release to launch.
            if (boardCapsule && BoardSpaceOpen(to, boardStandingBounds, true)) lastStandingPosition = to;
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
                if (!BoardSolid(hit.collider) || Vector2.Dot(hit.normal, direction) >= -.05f ||
                    hit.distance >= delta.magnitude + .015f) continue;
                if (hit.collider.usedByEffector && hit.collider.TryGetComponent<PlatformEffector2D>(out var platform) && platform.useOneWay)
                {
                    Vector2 up = Quaternion.AngleAxis(platform.rotationalOffset, Vector3.forward) * platform.transform.up;
                    if (Vector2.Dot(direction, up) >= 0) continue;
                }
                return false;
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
            tether = null;
            if (!actor || !actor.Body) return;
            var body = actor.Body;
            bool burrow = point.kind == MobilityKind.Burrow;
            if (boardCapsule)
            {
                if (!BoardSpaceOpen(body.position, boardStandingBounds, !reached))
                {
                    reached = false;
                    actor.transform.position = lastStandingPosition;
                    body.position = lastStandingPosition;
                }
                boardCapsule.size = boardCapsuleSize;
                boardCapsule = null;
            }
            if (burrow) actor.SpriteRenderer.sortingOrder = boardSpriteOrder;
            // The interpolated transform can lag behind the last physics step. Re-enabling
            // simulation from that transform must not undo a pull or move a manual drop.
            Vector2 exit = burrow ? (reached ? boardTarget : boardOrigin) : body.position;
            bool simulate = (allowed == null || allowed()) && !actor.IsDead;
            if (body.simulated != simulate) body.simulated = simulate;
            actor.transform.position = exit;
            body.position = exit;
            body.gravityScale = boardGravity;
            if (!body.simulated) return;
            actor.ControlsEnabled = !actor.Status.IsParalyzed;
            if (!reached) return;
            if (burrow)
            {
                body.linearVelocity = Vector2.up * Mathf.Min(4.5f, actor.Data.player.jumpForce * .48f);
                int damage = actor.Data.player.burrowDamage;
                foreach (var enemy in UnityEngine.Object.FindObjectsByType<EnemyActor2D>())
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
                bool landed = grounded && !priorGrounded && airborne > .065f && actor.Body.linearVelocity.y <= 1f;
                if (landed)
                {
                    // Ground contact is already audible. Measure a new stride from
                    // here instead of playing the remainder of the takeoff step.
                    distance = 0;
                    signal?.Invoke("Player.Land",actor.gameObject);
                }
                if (grounded) airborne=0;
                priorGrounded=grounded;
                if (!grounded || landed || travelled>=1.75f || actor.Combat.IsDodging) return;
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
            projectiles.Add(new OwnedProjectile(instance,attack,direction,Combat.Step,Combat.LinkBonus));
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
            private readonly List<RaycastHit2D> hits = new List<RaycastHit2D>(8);
            private Vector2 velocity;
            private readonly float expires;
            private readonly int step;
            public OwnedProjectile(GameObject instance,ObjectPlayerAttack settings,float direction,int step,int bonus)
            {
                this.instance=instance;this.settings=settings.Clone();
                this.step=step;
                this.settings.damage+=bonus;
                velocity=Vector2.right*direction*settings.projectileSpeed;expires=Time.time+settings.projectileLifetime;
            }
            public void Dispose() { if(instance) UnityEngine.Object.Destroy(instance); }
            public bool Tick(PlayerActor2D owner)
            {
                if (!instance) return false;
                if (!owner || owner.IsDead || Time.time >= expires) { Dispose();return false; }
                velocity+=Physics2D.gravity*settings.projectileGravity*Time.fixedDeltaTime;
                Vector2 delta=velocity*Time.fixedDeltaTime;
                Physics2D.CircleCast(instance.transform.position,settings.projectileRadius,delta.normalized,
                    ContactFilter2D.noFilter,hits,delta.magnitude);
                foreach(var hit in hits)
                {
                    if(!hit.collider || hit.transform.IsChildOf(owner.transform)) continue;
                    var target=hit.collider.GetComponentInParent<ObjectActor2D>();
                    if(target)
                    {
                        if(target==owner || target.IsDead || target.Kind==ObjectKind.Player) continue;
                        Vector2 source = instance.transform.position;
                        // The hand can already be inside an enemy on the first cast. Report
                        // the entry side so the throw never pulls that enemy back over the hero.
                        if (hit.distance == 0f && target is EnemyActor2D enemy && enemy.UsesCampaignCombat &&
                            enemy.BodyCollider && (enemy.Body.position.x - source.x) * velocity.x <= 0f)
                        {
                            var bounds = enemy.BodyCollider.bounds;
                            source.x = velocity.x > 0f ? bounds.min.x : bounds.max.x;
                        }
                        if (target.TryReceiveDamage(new ObjectDamageRequest(settings.damage + CombatMotor.ExposureBonus(target),
                            owner.gameObject,source, settings.targetInvulnerabilitySeconds,settings.knockback,ObjectDamageCause.Attack)))
                            owner.Combat.ConfirmHit(target, step);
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
                Time.timeScale <= 0 || Mobility.ReleasedThisFrame ||
                Status.IsParalyzed || !ControlsEnabled || IsAttacking || IsDead || targets == null) return MobilityInputResult.None;
            Vector2 position = Body.position;
            float feet = BodyCollider.bounds.min.y;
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
                // At a shared ledge the nearest bud can be the one we just climbed.
                if (!burrow && !point.releaseInAir && Mathf.Abs(feet - point.destination.y) < .15f &&
                    Mathf.Abs(position.x - point.destination.x) < 1.2f) continue;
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
