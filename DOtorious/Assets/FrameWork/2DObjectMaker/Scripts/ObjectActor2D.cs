using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using JYW.FrameWork;

namespace JYW.Game.ObjectMaker
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(Collider2D))]
    public class ObjectActor2D : MonoBehaviour, IObjectDamageable
    {
        [SerializeField] private ObjectDefinitionSO definition;
        // Prefab makers store a complete configuration on the component itself.
        [SerializeField] private ObjectDefinitionData embeddedData;
        [NonSerialized] private ObjectDefinitionSO embeddedDefinition;
        private ActorAudio playback;
        protected virtual ObjectKind? PrefabKind => null;
        public bool UsesPrefabData => PrefabKind.HasValue;
        public ObjectDefinitionData PrefabData => Data;
        protected ActorAudio Playback => playback ??= new ActorAudio(this);
        [SerializeField] private Rigidbody2D body;
        [SerializeField] private Collider2D bodyCollider;
        [SerializeField] private Transform visualRoot;
        [SerializeField] private SpriteRenderer spriteRenderer;
        [SerializeField] private Animator animator;

        // 새 직렬화 필드는 기존 Prefab 연결 순서를 보존하기 위해 끝에 추가합니다.
        [SerializeField] private ObjectAudioController2D audioController;

        private int currentHealth;
        private float invulnerableUntil;
        private bool initialized;
        private bool dead;
        private bool facingRight;
        private string currentAnimatorState = string.Empty;
        private Coroutine blinkCoroutine;
        private Color originalColor = Color.white;
        private SpriteRenderer[] facingRenderers = Array.Empty<SpriteRenderer>();
        private RuntimeAnimatorController parameterSource;
        private AnimatorControllerParameter[] animatorParameters = Array.Empty<AnimatorControllerParameter>();
        // A disabled actor component can still have a simulated body. Keep physical
        // actors until destruction, independently from the enabled gameplay registry.
        private static readonly List<ObjectActor2D> physicalActors = new List<ObjectActor2D>();
        private readonly List<Collider2D> solidBodyColliders = new List<Collider2D>();
        private readonly List<RaycastHit2D> terrainRayHits = new List<RaycastHit2D>();
        protected static IReadOnlyList<ObjectActor2D> PhysicalActors => physicalActors;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPhysicalActors() => physicalActors.Clear();

        private void RegisterPhysicalActor()
        {
            if (!UsesPrefabData) return;
            if (!physicalActors.Contains(this)) physicalActors.Add(this);
            RefreshActorBodyCollisions();
        }

        private void CollectSolidBodyColliders()
        {
            solidBodyColliders.Clear();
            if (!body || !body.simulated || !gameObject.activeInHierarchy) return;
            body.GetAttachedColliders(solidBodyColliders, false);
            for (int i = solidBodyColliders.Count - 1; i >= 0; i--)
            {
                var collider = solidBodyColliders[i];
                if (!collider || !collider.enabled || collider.isTrigger || !collider.gameObject.activeInHierarchy)
                    solidBodyColliders.RemoveAt(i);
            }
        }

        protected void RefreshActorBodyCollisions()
        {
            if (!UsesPrefabData) return;
            CollectSolidBodyColliders();
            if (solidBodyColliders.Count == 0) return;
            for (int i = physicalActors.Count - 1; i >= 0; i--)
            {
                var other = physicalActors[i];
                if (!other) { physicalActors.RemoveAt(i); continue; }
                if (other == this || Kind == other.Kind ||
                    Kind != ObjectKind.Player && other.Kind != ObjectKind.Player) continue;
                other.CollectSolidBodyColliders();
                foreach (var ownCollider in solidBodyColliders)
                    foreach (var otherCollider in other.solidBodyColliders)
                        if (!Physics2D.GetIgnoreCollision(ownCollider, otherCollider))
                            Physics2D.IgnoreCollision(ownCollider, otherCollider);
            }
        }

        protected bool OverlapsSolidBody(ObjectActor2D other)
        {
            CollectSolidBodyColliders();
            other.CollectSolidBodyColliders();
            foreach (var ownCollider in solidBodyColliders)
                foreach (var otherCollider in other.solidBodyColliders)
                    if (ownCollider.bounds.Intersects(otherCollider.bounds) &&
                        ownCollider.Distance(otherCollider).isOverlapped) return true;
            return false;
        }

        protected RaycastHit2D RaycastTerrain(Vector2 origin, Vector2 direction, float distance, LayerMask mask)
        {
            var filter = new ContactFilter2D { useTriggers = false };
            filter.SetLayerMask(mask);
            int count = Physics2D.Raycast(origin, direction, filter, terrainRayHits, distance);
            for (int i = 0; i < count; i++)
                if (terrainRayHits[i].collider && !terrainRayHits[i].collider.GetComponentInParent<ObjectActor2D>())
                    return terrainRayHits[i];
            return default;
        }

        public event Action<ObjectDamageResult> Damaged;
        public event Action<ObjectActor2D> Died;

        public ManagedObjectWorld ManagedWorld { get; internal set; }
        public ObjectDefinitionSO Definition
        {
            get
            {
                if (!UsesPrefabData) return definition;
                if (!embeddedDefinition)
                {
                    embeddedDefinition = ObjectDefinitionSO.CreateFor(PrefabKind.Value);
                    embeddedDefinition.hideFlags = HideFlags.HideAndDontSave;
                    embeddedDefinition.UseDataReference(Data);
                }
                return embeddedDefinition;
            }
        }
        public ObjectDefinitionData Data
        {
            get
            {
                if (!UsesPrefabData) return definition != null ? definition.Data : null;
                if (embeddedData == null)
                    embeddedData = definition ? definition.Data.Clone() : ObjectDefinitionData.CreateSG001();
                embeddedData.kind = PrefabKind.Value;
                return embeddedData;
            }
        }

        public void SetPrefabData(ObjectDefinitionData source)
        {
            if (!UsesPrefabData) throw new InvalidOperationException("Use a PlayerActor2D or EnemyActor2D prefab.");
            embeddedData = source != null ? source.Clone() : ObjectDefinitionData.CreateSG001();
            embeddedData.kind = PrefabKind.Value;
            embeddedData.Sanitize();
            definition = null;
            if (embeddedDefinition) embeddedDefinition.UseDataReference(embeddedData);
            RefreshFromDefinition(true);
        }
        public ObjectKind Kind => Data != null ? Data.kind : ObjectKind.Neutral;
        public Rigidbody2D Body => body;
        public Collider2D BodyCollider => bodyCollider;
        public SpriteRenderer SpriteRenderer => spriteRenderer;
        public Animator Animator => animator;
        public ObjectAudioController2D AudioController
        {
            get
            {
                if (audioController == null)
                    audioController = GetComponent<ObjectAudioController2D>();
                if (audioController == null && Application.isPlaying && !UsesPrefabData)
                    audioController = gameObject.AddComponent<ObjectAudioController2D>();
                return audioController;
            }
        }
        public int CurrentHealth => currentHealth;
        public int MaxHealth => Data != null ? Data.core.maxHealth : 1;
        public float CurrentHealthRatio => MaxHealth > 0
            ? Mathf.Clamp01((float)currentHealth / MaxHealth)
            : 0f;
        public bool IsDead => dead;
        public bool IsFacingRight => facingRight;
        public string CurrentAnimatorState => currentAnimatorState;

        protected virtual void Awake()
        {
            if (!FrameWorkFeatureGate.IsEnabled(FrameWorkModule.ObjectMaker))
            {
                enabled = false;
                return;
            }

            ResolveActorReferences();
            RefreshFromDefinition(true);
            RegisterPhysicalActor();
        }

        protected virtual void OnEnable()
        {
            ObjectMakerRegistry.Register(this);
            RegisterPhysicalActor();
        }

        protected virtual void OnDisable()
        {
            ObjectMakerRegistry.Unregister(this);
            playback?.StopAll();
            managedBlinkStart = -1f;
            if (blinkCoroutine != null)
            {
                StopCoroutine(blinkCoroutine);
                blinkCoroutine = null;
            }

            RestoreVisualColor();
        }

        protected virtual void OnValidate()
        {
            ResolveActorReferences();
        }

        public void UseDefinition(ObjectDefinitionSO source)
        {
            if (!source) throw new ArgumentNullException(nameof(source));
            if (UsesPrefabData) { SetPrefabData(source.Data); return; }
            if (definition == source) return;
            definition = source;
            RefreshFromDefinition(true);
        }

        public void Configure(
            ObjectDefinitionSO sourceDefinition,
            Rigidbody2D sourceBody,
            Collider2D sourceCollider,
            Transform sourceVisualRoot,
            SpriteRenderer sourceRenderer,
            Animator sourceAnimator)
        {
            if (UsesPrefabData && sourceDefinition) SetPrefabData(sourceDefinition.Data);
            else definition = sourceDefinition;
            body = sourceBody;
            bodyCollider = sourceCollider;
            visualRoot = sourceVisualRoot;
            spriteRenderer = sourceRenderer;
            animator = sourceAnimator;
            ResolveActorReferences();
        }

        public void RefreshFromDefinition(bool resetHealth)
        {
            ResolveActorReferences();
            if (Data == null)
                return;

            Data.Sanitize();
            if (spriteRenderer != null)
                originalColor = spriteRenderer.color;

            if (animator != null)
            {
                animator.runtimeAnimatorController = Data.animatorController;
                animator.applyRootMotion = false;
                SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, 0f);
                SetAnimatorBool(ObjectAnimatorGraph2D.AttackingParameter, false);
                SetAnimatorInteger(ObjectAnimatorGraph2D.PlayerAttackParameter, 0);
                SetAnimatorInteger(ObjectAnimatorGraph2D.PlayerComboParameter, 0);
                SetAnimatorInteger(ObjectAnimatorGraph2D.EnemyRuleParameter, 0);
                SetAnimatorInteger(ObjectAnimatorGraph2D.EnemyAttackPhaseParameter, 0);
            }

            facingRight = Data.facesRightByDefault;
            ApplyFacing();

            if (resetHealth || !initialized)
            {
                currentHealth = Data.core.maxHealth;
                invulnerableUntil = float.NegativeInfinity;
                dead = false;
            }

            initialized = true;
        }

        public void ExtendInvulnerability(float seconds) => invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + seconds);

        public bool TryReceiveDamage(ObjectDamageRequest request)
        {
            if (dead || Data == null)
                return false;
            if (this is PlayerActor2D hero && hero.Combat.TryPerfectDodge(request))
                return false;
            if (Time.time < invulnerableUntil)
                return false;

            int appliedDamage = Mathf.Max(0, request.Amount - Data.core.defense);
            // Armor softens the machine and elite attacks. The first hat must not
            // permanently neutralize every light enemy. Preserve dodge protection.
            if (appliedDamage == 0 && request.Amount > 0 && Data.core.defense != int.MaxValue &&
                this is PlayerActor2D && request.Cause is ObjectDamageCause.Attack or ObjectDamageCause.Contact &&
                request.Source && request.Source.GetComponentInParent<EnemyActor2D>() is { UsesCampaignCombat: true })
                appliedDamage = 1;
            if (appliedDamage <= 0)
                return false;

            // A committed boss braces against pokes from its front. A cross-up,
            // directional strike, heavy skill or the last blow of Z still gets through.
            bool guarded = this is EnemyActor2D { GuardsFront: true } &&
                           request.Move == ObjectCombatMove.Normal && request.Impact == ObjectImpactKind.Light &&
                           request.Cause == ObjectDamageCause.Attack && request.Source &&
                           request.Source.GetComponentInParent<PlayerActor2D>() &&
                           (request.SourcePosition.x - transform.position.x) * (IsFacingRight ? 1f : -1f) >= 0;
            if (guarded) appliedDamage = (appliedDamage + 1) / 2;
            invulnerableUntil = Time.time + Mathf.Max(0f, request.InvulnerabilitySeconds);
            currentHealth = Mathf.Max(0, currentHealth - appliedDamage);
            // Sample the near surface before recoil displaces it or death disables the body.
            Vector2 contact = bodyCollider && bodyCollider.enabled
                ? bodyCollider.ClosestPoint(request.SourcePosition) : (Vector2)transform.position;
            ApplyKnockback(request);
            StartBlink();

            bool isDead = currentHealth <= 0;
            var result = new ObjectDamageResult(request, appliedDamage, currentHealth, isDead, contact, guarded);
            SetAnimatorTrigger(ObjectAnimatorGraph2D.HitParameter);
            if (!isDead)
                { if (UsesPrefabData) Playback.PlayOneShot(Data.hit.sound); else AudioController?.PlayOneShot(Data.hit.sound); }
            if (isDead)
            {
                try
                {
                    Damaged?.Invoke(result);
                }
                finally
                {
                    Die();
                }
            }
            else
            {
                Damaged?.Invoke(result);
            }

            return true;
        }

        public void RestoreFullHealth()
        {
            if (Data == null)
                return;

            currentHealth = Data.core.maxHealth;
            invulnerableUntil = float.NegativeInfinity;
            dead = false;
            if (bodyCollider != null)
                bodyCollider.enabled = true;
        }

        public void ForceDeath(GameObject source = null)
        {
            if (dead || Data == null)
                return;
            currentHealth = 0;
            Die();
        }

        public void ForceDestroy(GameObject source = null)
        {
            if (!dead && Data != null)
            {
                currentHealth = 0;
                Die();
                return;
            }

            if (gameObject.activeSelf)
                gameObject.SetActive(false);
            Destroy(gameObject);
        }

        public void SetFacing(float horizontalDirection)
        {
            if (Mathf.Abs(horizontalDirection) < 0.001f)
                return;

            facingRight = horizontalDirection > 0f;
            ApplyFacing();
        }

        public bool PlayMotion(ObjectMotionCondition condition, bool forceRestart = false)
        {
            if (Data == null || animator == null || animator.runtimeAnimatorController == null)
                return false;

            ObjectMotionBinding binding = FindMotion(condition);
            if (binding == null || string.IsNullOrWhiteSpace(binding.animatorState))
                return false;

            return PlayAnimatorState(
                binding.animatorState.Trim(),
                forceRestart || binding.restartWhenEntered,
                binding.crossFadeSeconds);
        }

        public bool PlayAnimatorState(
            string state,
            bool forceRestart = false,
            float crossFadeSeconds = 0.05f)
        {
            if (animator == null || animator.runtimeAnimatorController == null ||
                string.IsNullOrWhiteSpace(state))
                return false;

            state = state.Trim();
            int stateHash = Animator.StringToHash(state);
            if (!animator.HasState(0, stateHash))
                return false;

            bool restart = forceRestart ||
                           !string.Equals(currentAnimatorState, state, StringComparison.Ordinal);
            if (!restart)
                return true;

            currentAnimatorState = state;
            if (crossFadeSeconds > 0f)
                animator.CrossFadeInFixedTime(state, crossFadeSeconds, 0, 0f);
            else
                animator.Play(state, 0, 0f);
            return true;
        }

        public void SetAnimatorFloat(string parameter, float value)
        {
            if (HasAnimatorParameter(parameter, AnimatorControllerParameterType.Float))
                animator.SetFloat(parameter, value);
        }

        public void SetAnimatorBool(string parameter, bool value)
        {
            if (HasAnimatorParameter(parameter, AnimatorControllerParameterType.Bool))
                animator.SetBool(parameter, value);
        }

        public void SetAnimatorTrigger(string parameter)
        {
            if (HasAnimatorParameter(parameter, AnimatorControllerParameterType.Trigger))
                animator.SetTrigger(parameter);
        }

        public void ResetAnimatorTrigger(string parameter)
        {
            if (HasAnimatorParameter(parameter, AnimatorControllerParameterType.Trigger))
                animator.ResetTrigger(parameter);
        }

        public void SetAnimatorInteger(string parameter, int value)
        {
            if (HasAnimatorParameter(parameter, AnimatorControllerParameterType.Int))
                animator.SetInteger(parameter, value);
        }

        public void SetLocomotionAnimation(float absoluteSpeed, bool grounded)
        {
            SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, Mathf.Abs(absoluteSpeed));
            SetAnimatorBool(ObjectAnimatorGraph2D.GroundedParameter, grounded);
        }

        public void SetPlayerAttackAnimation(bool attacking, int attackIndex, int comboIndex)
        {
            SetAnimatorBool(ObjectAnimatorGraph2D.AttackingParameter, attacking);
            SetAnimatorInteger(
                ObjectAnimatorGraph2D.PlayerAttackParameter,
                attacking ? Mathf.Max(0, attackIndex) + 1 : 0);
            SetAnimatorInteger(
                ObjectAnimatorGraph2D.PlayerComboParameter,
                attacking ? Mathf.Max(0, comboIndex) + 1 : 0);
        }

        public void SetEnemyRuleAnimation(int ruleIndex, ObjectEnemyAnimatorPhase phase)
        {
            SetAnimatorInteger(
                ObjectAnimatorGraph2D.EnemyRuleParameter,
                ruleIndex >= 0 ? ruleIndex + 1 : 0);
            SetAnimatorInteger(
                ObjectAnimatorGraph2D.EnemyAttackPhaseParameter,
                (int)phase);
        }

        private void Die()
        {
            if (dead)
                return;

            dead = true;
            if (Data.destruction.disableCollisionsImmediately && bodyCollider != null)
                bodyCollider.enabled = false;

            if (body != null)
                body.linearVelocity = Vector2.zero;

            SetAnimatorBool(ObjectAnimatorGraph2D.AttackingParameter, false);
            SetAnimatorInteger(ObjectAnimatorGraph2D.EnemyRuleParameter, 0);
            SetAnimatorInteger(ObjectAnimatorGraph2D.EnemyAttackPhaseParameter, 0);
            ResetAnimatorTrigger(ObjectAnimatorGraph2D.HitParameter);
            SetAnimatorTrigger(ObjectAnimatorGraph2D.DeadParameter);
            if (UsesPrefabData) Playback.PlayDetachedOneShot(Data.destruction.sound);
            else AudioController?.PlayDetachedOneShot(Data.destruction.sound);
            GameObject effect = Data.destruction.effectPrefab;
            if (effect != null && ManagedWorld == null)
                Instantiate(effect, transform.position, transform.rotation);

            try
            {
                ManagedWorld?.Death(this);
                Died?.Invoke(this);
            }
            finally
            {
                // Destroy() is finalized at the end of the frame. Disable the root first so
                // the body can never remain visible while an independent death effect plays.
                if (gameObject.activeSelf)
                    gameObject.SetActive(false);
                Destroy(gameObject);
            }
        }

        protected void ResolveActorReferences()
        {
            if (body == null)
                body = GetComponent<Rigidbody2D>();
            if (bodyCollider == null)
                bodyCollider = GetComponent<Collider2D>();
            if (visualRoot == null && transform.childCount > 0)
                visualRoot = transform.GetChild(0);
            if (spriteRenderer == null)
                spriteRenderer = GetComponentInChildren<SpriteRenderer>(true);
            if (animator == null)
                animator = GetComponentInChildren<Animator>(true);
            if (audioController == null)
                audioController = GetComponent<ObjectAudioController2D>();
            facingRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        }

        private void ApplyFacing()
        {
            if (Data == null)
                return;

            bool flipX = facingRight != Data.facesRightByDefault;
            bool applied = false;
            if (facingRenderers != null)
            {
                for (int i = 0; i < facingRenderers.Length; i++)
                {
                    SpriteRenderer renderer = facingRenderers[i];
                    if (renderer == null)
                        continue;
                    renderer.flipX = flipX;
                    applied = true;
                }
            }

            if (!applied && spriteRenderer != null)
                spriteRenderer.flipX = flipX;
        }

        private ObjectMotionBinding FindMotion(ObjectMotionCondition condition)
        {
            if (Data == null || Data.motions == null)
                return null;

            for (int i = 0; i < Data.motions.Count; i++)
            {
                ObjectMotionBinding candidate = Data.motions[i];
                if (candidate != null && candidate.condition == condition)
                    return candidate;
            }

            return null;
        }

        private bool HasAnimatorParameter(
            string parameter,
            AnimatorControllerParameterType expectedType)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null ||
                string.IsNullOrWhiteSpace(parameter))
                return false;

            if (parameterSource != animator.runtimeAnimatorController)
            {
                parameterSource = animator.runtimeAnimatorController;
                animatorParameters = animator.parameters;
            }
            var parameters = animatorParameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type == expectedType &&
                    string.Equals(parameters[i].name, parameter, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private void ApplyKnockback(ObjectDamageRequest request)
        {
            if (body == null || Data == null)
                return;

            float knockback = request.Knockback > 0f
                ? request.Knockback
                : Data.hit.knockback;
            if (knockback <= 0f)
                return;

            float dx = body.position.x - request.SourcePosition.x;
            float direction = Mathf.Abs(dx) > .001f ? Mathf.Sign(dx) : facingRight ? -1f : 1f;
            if (UsesPrefabData && body.simulated && bodyCollider && bodyCollider.enabled)
            {
                var filter = new ContactFilter2D { useTriggers = false };
                filter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
                float skin = Physics2D.defaultContactOffset;
                int count = bodyCollider.Cast(Vector2.right * direction, filter, terrainRayHits, knockback + skin);
                for (int i = 0; i < count; i++)
                {
                    var obstacle = terrainRayHits[i];
                    if (!obstacle.collider || obstacle.normal.x * direction >= -.05f ||
                        obstacle.collider.GetComponentInParent<ObjectActor2D>() ||
                        Physics2D.GetIgnoreCollision(bodyCollider, obstacle.collider)) continue;
                    knockback = Mathf.Max(0f, obstacle.distance - skin);
                    break;
                }
            }
            body.position += Vector2.right * direction * knockback;
        }

        private float managedBlinkStart = -1f;

        internal void TickManagedBlink()
        {
            if (managedBlinkStart < 0f) return;
            float elapsed = Time.realtimeSinceStartup - managedBlinkStart;
            var settings = Data.hit;
            if (elapsed >= settings.blinkSeconds)
            {
                managedBlinkStart = -1f;
                RestoreVisualColor();
                return;
            }
            int segment = Mathf.FloorToInt(elapsed * Mathf.Max(1, settings.blinkCount) * 2f / settings.blinkSeconds);
            // The original art should remain readable during the impact freeze.
            if (UsesPrefabData && segment == 0 && spriteRenderer)
            {
                var tint = Kind == ObjectKind.Player ? new Color(1f, .47f, .38f) : new Color(1f, .78f, .48f);
                spriteRenderer.color = originalColor * tint;
            }
            else SetVisualAlpha((segment & 1) != 0 ? 1f : UsesPrefabData ? .48f : .2f);
        }

        private void StartBlink()
        {
            if (spriteRenderer == null || Data == null || Data.hit.blinkSeconds <= 0f)
                return;

            if (ManagedWorld != null || UsesPrefabData)
            {
                if (managedBlinkStart < 0f) originalColor = spriteRenderer.color;
                managedBlinkStart = Time.realtimeSinceStartup;
                TickManagedBlink();
                return;
            }
            if (blinkCoroutine != null)
            {
                StopCoroutine(blinkCoroutine);
                RestoreVisualColor();
            }
            blinkCoroutine = StartCoroutine(BlinkRoutine());
        }

        private IEnumerator BlinkRoutine()
        {
            int count = Mathf.Max(1, Data.hit.blinkCount);
            float segment = Data.hit.blinkSeconds / (count * 2f);
            originalColor = spriteRenderer.color;

            for (int i = 0; i < count; i++)
            {
                SetVisualAlpha(0.2f);
                yield return WaitRealtime(segment);
                RestoreVisualColor();
                yield return WaitRealtime(segment);
            }

            blinkCoroutine = null;
        }

        private static IEnumerator WaitRealtime(float seconds)
        {
            float end = Time.realtimeSinceStartup + Mathf.Max(0f, seconds);
            while (Time.realtimeSinceStartup < end)
                yield return null;
        }

        private void SetVisualAlpha(float alpha)
        {
            if (spriteRenderer == null)
                return;
            Color color = originalColor;
            color.a *= Mathf.Clamp01(alpha);
            spriteRenderer.color = color;
        }

        protected virtual void OnDestroy()
        {
            physicalActors.Remove(this);
            playback?.StopAll();
            if (embeddedDefinition)
            {
                if (Application.isPlaying) Destroy(embeddedDefinition);
                else DestroyImmediate(embeddedDefinition);
            }
        }

        private void RestoreVisualColor()
        {
            if (spriteRenderer != null)
                spriteRenderer.color = originalColor;
        }

    protected sealed class ActorAudio
    {
        private AudioSource oneShotSource;
        private AudioSource behaviorLoopSource;

        private ObjectActor2D actor;

        internal void TakeOwnership(ObjectActor2D owner)
        {
            actor = owner;
            StopBehavior();
            StopAllCoroutines();
            if (oneShotSource) oneShotSource.Stop();
        }

        private Coroutine delayedBehavior;
        private int behaviorGeneration;

        public AudioSource OneShotSource => oneShotSource;
        public AudioSource BehaviorLoopSource => behaviorLoopSource;
        public AudioClip LastOneShotClip { get; private set; }
        public int OneShotPlayCount { get; private set; }
        public AudioClip ActiveBehaviorClip =>
            behaviorLoopSource != null && behaviorLoopSource.isPlaying
                ? behaviorLoopSource.clip
                : null;

        public ActorAudio(ObjectActor2D owner) { actor = owner; }
        private GameObject gameObject => actor.gameObject;
        private Transform transform => actor.transform;
        private bool isActiveAndEnabled => actor && actor.isActiveAndEnabled;
        private Coroutine StartCoroutine(IEnumerator routine) => actor.StartCoroutine(routine);
        private void StopCoroutine(Coroutine routine) { if (routine != null && actor) actor.StopCoroutine(routine); }
        private readonly System.Collections.Generic.List<Coroutine> delayedShots = new System.Collections.Generic.List<Coroutine>();
        private void StopAllCoroutines()
        {
            foreach (var routine in delayedShots) StopCoroutine(routine);
            delayedShots.Clear();
        }

        public void StopAll()
        {
            StopBehavior();
            StopAllCoroutines();
            if (oneShotSource != null)
                oneShotSource.Stop();
        }

        public void Configure()
        {
            EnsureSources();
        }

        public void PlayOneShot(ObjectSoundCue2D cue)
        {
            if (actor && actor.ManagedWorld != null) return;
            if (cue == null || cue.audioClip == null)
                return;

            EnsureSources();
            LastOneShotClip = cue.audioClip;
            OneShotPlayCount++;
            float delay = Mathf.Max(0f, cue.delaySeconds);
            float volume = Mathf.Clamp01(cue.volume);
            if (delay <= 0f)
            {
                oneShotSource.PlayOneShot(cue.audioClip, volume);
                return;
            }

            delayedShots.Add(StartCoroutine(PlayOneShotAfterDelay(cue.audioClip, volume, delay)));
        }

        public void PlayBehavior(ObjectSoundCue2D cue)
        {
            if (actor && actor.ManagedWorld != null) return;
            StopBehavior();
            if (cue == null || cue.audioClip == null)
                return;

            if (!cue.isLoop)
            {
                PlayOneShot(cue);
                return;
            }

            EnsureSources();
            int generation = ++behaviorGeneration;
            float delay = Mathf.Max(0f, cue.delaySeconds);
            if (delay <= 0f)
            {
                StartBehaviorLoop(cue.audioClip, cue.volume, generation);
                return;
            }

            delayedBehavior = StartCoroutine(StartBehaviorAfterDelay(
                cue.audioClip,
                cue.volume,
                delay,
                generation));
        }

        public void StopBehavior()
        {
            behaviorGeneration++;
            if (delayedBehavior != null)
            {
                StopCoroutine(delayedBehavior);
                delayedBehavior = null;
            }

            if (behaviorLoopSource == null)
                return;
            behaviorLoopSource.Stop();
            behaviorLoopSource.clip = null;
        }

        public void PlayDetachedOneShot(ObjectSoundCue2D cue)
        {
            if (actor && actor.ManagedWorld != null) return;
            if (cue == null || cue.audioClip == null)
                return;

            var holder = new GameObject(gameObject.name + " Death Sound");
            holder.transform.position = transform.position;
            AudioSource source = holder.AddComponent<AudioSource>();
            ConfigureSource(source, false);
            source.clip = cue.audioClip;
            source.volume = Mathf.Clamp01(cue.volume);
            float delay = Mathf.Max(0f, cue.delaySeconds);
            source.PlayDelayed(delay);
            UnityEngine.Object.Destroy(holder, delay + Mathf.Max(0.01f, cue.audioClip.length) + 0.25f);
        }

        private IEnumerator PlayOneShotAfterDelay(
            AudioClip clip,
            float volume,
            float delay)
        {
            yield return new WaitForSeconds(delay);
            if (oneShotSource != null && clip != null)
                oneShotSource.PlayOneShot(clip, volume);
        }

        private IEnumerator StartBehaviorAfterDelay(
            AudioClip clip,
            float volume,
            float delay,
            int generation)
        {
            yield return new WaitForSeconds(delay);
            delayedBehavior = null;
            StartBehaviorLoop(clip, volume, generation);
        }

        private void StartBehaviorLoop(AudioClip clip, float volume, int generation)
        {
            if (generation != behaviorGeneration || clip == null || !isActiveAndEnabled)
                return;
            EnsureSources();
            behaviorLoopSource.clip = clip;
            behaviorLoopSource.volume = Mathf.Clamp01(volume);
            behaviorLoopSource.loop = true;
            behaviorLoopSource.Play();
        }

        private void EnsureSources()
        {
            if (oneShotSource == null)
                oneShotSource = gameObject.AddComponent<AudioSource>();
            if (behaviorLoopSource == null)
                behaviorLoopSource = gameObject.AddComponent<AudioSource>();
            ConfigureSource(oneShotSource, false);
            ConfigureSource(behaviorLoopSource, true);
        }

        private static void ConfigureSource(AudioSource source, bool loop)
        {
            if (source == null)
                return;
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
        }
    }
    }
}
