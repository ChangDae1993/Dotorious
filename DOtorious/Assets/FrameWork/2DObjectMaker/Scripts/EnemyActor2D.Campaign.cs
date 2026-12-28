using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    public sealed partial class EnemyActor2D
    {
        // Opt in when the campaign binds the prefab. The ObjectMaker preview and its
        // rule editor must continue to play the exact authored pattern and timing.
        private bool campaignCombat, boss, machine, launched, drivenDown;
        internal bool UsesCampaignCombat => campaignCombat;
        private float stagger, airTime, recoveryLock, chargeSpeed, chargeTime, shotSlope, travelLeft;
        private float arrival, cooldownDuration;
        private int attacksStarted, strikesLeft, phaseTurns;
        private bool phaseRetreat;
        private bool PhasePending => !machine && IsEnraged && phaseTurns == 0;
        private Transform posedVisual;
        private Quaternion restPose;
        private bool Reacting => launched || stagger > 0f;
        private bool Winding => state == ObjectBrainState.AttackPrepare && ActiveRule != null;
        private bool Committed => phaseRetreat || Winding || state == ObjectBrainState.AttackActive || Special?.OwnsAction == true;

        public bool IsTelegraphing => !IsDead && (Winding || Special?.IsWarning == true);
        public bool GuardsFront => boss && !machine && BrainEnabled && IsTelegraphing;
        public ObjectAttackPattern? TelegraphPattern => Winding && Special?.IsWarning != true ? activeAttackPattern : null;
        public float TelegraphProgress => !IsTelegraphing ? 0f : Special?.IsWarning == true
            ? Special.Progress : Mathf.Clamp01(1f - stateTimer / Mathf.Max(.01f, windupDuration));
        public float ExposureRemaining => !campaignCombat || IsDead ? 0f : stagger > 0f ? stagger :
            state == ObjectBrainState.AttackRecover ? Mathf.Max(0f, stateTimer) : 0f;
        public bool IsExposed => ExposureRemaining > 0f;
        public bool IsEnraged => boss && !IsDead && CurrentHealthRatio <= .5f;

        public void EnableCampaignCombat()
        {
            campaignCombat = true;
            machine = Data.objectId == "Machine";
            boss = machine || Data.role == "보스";
            // Keep the facing of the machine from the cinematic until the first playable beat.
            arrival = machine ? .18f : 0f;
        }

        private void RestoreCombatPose()
        {
            if (posedVisual) posedVisual.localRotation = restPose;
            posedVisual = null;
        }

        private void UpdateCombatPose()
        {
            // Strike.anim owns the scale. Lean only the foot-pivoted artwork, never
            // the actor, its ground probe, the warning or its damage collider.
            var visual = SpriteRenderer ? SpriteRenderer.transform : null;
            if (posedVisual != visual) RestoreCombatPose();
            if (!BrainEnabled || IsDead || !visual || visual == transform || !visual.IsChildOf(transform))
            {
                RestoreCombatPose();
                return;
            }
            if (Time.deltaTime <= 0f) return;
            float tilt = 0f;
            bool special = Special?.OwnsAction == true;
            bool ranged = !special && Ranged(activeAttackPattern);
            bool slam = !special && activeAttackPattern == ObjectAttackPattern.HeavySmash;
            if (IsTelegraphing)
            {
                float weight = Mathf.SmoothStep(0f, 1f, TelegraphProgress * 1.25f);
                tilt = (ranged ? 3.5f : slam ? 9f : 6f) * weight;
            }
            else if (state == ObjectBrainState.AttackActive || special)
                tilt = ranged ? 2f : slam ? -10f : -7f;
            else if (IsExposed)
                tilt = (stagger > 0f ? -8f : -4f) * Mathf.SmoothStep(0f, 1f, ExposureRemaining / .28f);
            if (!posedVisual)
            {
                if (tilt == 0f) return;
                posedVisual = visual;
                restPose = visual.localRotation;
            }
            var goal = restPose * Quaternion.Euler(0, 0, IsFacingRight ? tilt : -tilt);
            visual.localRotation = Quaternion.RotateTowards(visual.localRotation, goal,
                Time.deltaTime * (tilt == 0f ? 75f : 240f));
            if (tilt == 0f && visual.localRotation == restPose) RestoreCombatPose();
        }

        private bool ClearLineTo(ObjectActor2D victim)
        {
            Vector2 delta = victim.Body.position - body.position;
            return delta.sqrMagnitude < .0001f ||
                !RaycastTerrain(body.position, delta.normalized, delta.magnitude, Data.movement.groundMask);
        }

        private bool AnotherEnemyCommitted(ObjectActor2D victim)
        {
            if (!victim) return false;
            // Actors in a different encounter or behind the next screen cannot reserve an attack.
            // The short tail lets the player read a second warning after the first strike.
            for (int i = 0; i < PhysicalActors.Count; ++i)
            {
                if (!(PhysicalActors[i] is EnemyActor2D other) || !other || other == this ||
                    !other.campaignCombat || other.IsDead || !other.isActiveAndEnabled ||
                    !other.BrainEnabled || other.target != victim || !other.body || !other.body.simulated) continue;
                if ((other.Committed || other.recoveryLock > 0) &&
                    (other.body.position - victim.Body.position).sqrMagnitude < 100f) return true;
            }
            return false;
        }

        private static bool Ranged(ObjectAttackPattern pattern) =>
            pattern is ObjectAttackPattern.SingleProjectile or ObjectAttackPattern.TripleProjectile or ObjectAttackPattern.SniperBeam;

        private bool CanCommit(ObjectAIRule rule, float distance)
        {
            if (!target || target.IsDead || !target.Body || !target.Body.simulated) return false;
            Vector2 delta = target.Body.position - body.position;
            var settings = rule.settings;
            float height = settings.hitboxHeight * .5f;
            if (machine) distance = 5.45f;
            else if (PhasePending) distance = Mathf.Max(2.65f, distance);
            else if (settings.attackPattern == ObjectAttackPattern.LeapStrike) distance = Mathf.Max(2.65f, distance);
            if (Ranged(settings.attackPattern)) height = Mathf.Max(height, 2.45f);
            return Mathf.Abs(delta.x) <= distance && Mathf.Abs(delta.y) <= height &&
                ClearLineTo(target) && !AnotherEnemyCommitted(target);
        }

        private bool CanUsePhaseAttack(ObjectAIRule rule)
        {
            // Ratatoskr's low-health rule has priority over the aimed shot. Without a
            // range check he rushes an empty lane forever, even after losing his target.
            if (rule.settings.attackPattern == ObjectAttackPattern.Charge &&
                activeAttackPattern == ObjectAttackPattern.Charge) return false;
            return CanCommit(rule, rule.settings.attackRange);
        }

        private void SpaceApproach(ref float direction, ref float speed)
        {
            if (!target || !target.Body || boss || !AnotherEnemyCommitted(target)) return;
            float delta = target.Body.position.x - body.position.x;
            // A supporting enemy holds the flank instead of standing inside the attacker.
            float separation = activeSettings.followPattern == ObjectAIFollowPattern.KeepAttackDistance ? 3.8f : 2.15f;
            if (Mathf.Abs(delta) < separation - .35f)
            {
                direction = -Mathf.Sign(delta);
                speed *= .65f;
            }
            else if (Mathf.Abs(delta) <= separation) speed = 0;
        }

        private void CommitAttack(ObjectAttackPattern pattern)
        {
            attackLocksRules = true;
            ++attacksStarted;
            bool repeat = false;
            if (machine)
            {
                float gap = Mathf.Abs(target.Body.position.x - body.position.x);
                bool rush = gap > 1.85f || IsEnraged && (attacksStarted & 1) == 0;
                pattern = rush ? ObjectAttackPattern.Charge : ObjectAttackPattern.HeavySmash;
                repeat = IsEnraged;
            }
            else if (IsEnraged)
            {
                // This is reached through a NEW rule, so it never steals an ongoing
                // attack, recovery or the full stagger earned by a successful counter.
                if (PhasePending)
                {
                    FaceTarget();
                    phaseRetreat = true;
                    BeginState(ObjectBrainState.AttackCooldown, .27f);
                    return;
                }
                repeat = (++phaseTurns & 1) == 1;
                if (repeat) pattern = PhaseOpener(pattern, Mathf.Abs(target.Body.position.x - body.position.x));
            }
            strikesLeft = pattern == ObjectAttackPattern.RapidCombo ? 2 : repeat ? 1 : 0;
            PrepareStrike(pattern, false);
        }

        private static ObjectAttackPattern PhaseOpener(ObjectAttackPattern original, float gap) => original switch
        {
            ObjectAttackPattern.SingleProjectile => ObjectAttackPattern.TripleProjectile,
            ObjectAttackPattern.TripleProjectile => ObjectAttackPattern.SingleProjectile,
            ObjectAttackPattern.SniperBeam or ObjectAttackPattern.Charge => ObjectAttackPattern.Charge,
            ObjectAttackPattern.LeapStrike => ObjectAttackPattern.LeapStrike,
            _ => gap > 2.2f ? ObjectAttackPattern.Charge : ObjectAttackPattern.HeavySmash
        };

        private ObjectAttackPattern PhaseFollowUp(float gap)
        {
            if (machine) return gap > 2.2f ? ObjectAttackPattern.Charge : ObjectAttackPattern.HeavySmash;
            if (!boss) return activeAttackPattern;
            return activeSettings.attackPattern switch
            {
                ObjectAttackPattern.SingleProjectile or ObjectAttackPattern.TripleProjectile => activeSettings.attackPattern,
                ObjectAttackPattern.SniperBeam => ObjectAttackPattern.SniperBeam,
                ObjectAttackPattern.Charge => Data.objectId == "Ratatoskr" ?
                    ObjectAttackPattern.SniperBeam : ObjectAttackPattern.SingleProjectile,
                ObjectAttackPattern.LeapStrike => ObjectAttackPattern.HeavySmash,
                ObjectAttackPattern.HeavySmash when activeAttackPattern == ObjectAttackPattern.Charge =>
                    ObjectAttackPattern.HeavySmash,
                _ => gap > 2.1f ? ObjectAttackPattern.Charge : ObjectAttackPattern.HitAndRun
            };
        }

        private void FinishPhaseRetreat()
        {
            phaseRetreat = false;
            StopHorizontalMovement();
            float gap = Mathf.Abs(target.Body.position.x - body.position.x);
            var next = PhaseOpener(activeSettings.attackPattern, gap);
            if (!ClearLineTo(target) || gap > (Ranged(next) ? activeSettings.attackRange : 5.5f) ||
                Mathf.Abs(target.Body.position.y - body.position.y) > (Ranged(next) ? 2.45f : 1.6f))
            {
                CompleteAction(false);
                return;
            }
            phaseTurns = 1;
            strikesLeft = 1;
            PrepareStrike(next, false);
        }

        private void PrepareStrike(ObjectAttackPattern pattern, bool followUp)
        {
            activeAttackPattern = pattern;
            FaceTarget();
            StopHorizontalMovement();
            Vector2 delta = target.Body.position - body.position;
            // The muzzle and the projectile follow the exact same direction, fixed at the tell.
            shotSlope = Mathf.Clamp(delta.y / Mathf.Max(.6f, Mathf.Abs(delta.x)), -.55f, .55f);
            var p = activeSettings;
            windupDuration = Mathf.Max(.36f, p.prepareSeconds);
            chargeTime = p.activeSeconds;
            chargeSpeed = 0f;
            switch (pattern)
            {
                case ObjectAttackPattern.Charge:
                    windupDuration = machine ? (IsEnraged ? .62f : .8f) : Mathf.Max(.5f, windupDuration);
                    chargeTime = machine ? .5f : Mathf.Max(.3f, p.activeSeconds);
                    chargeSpeed = machine ? 8.4f : Mathf.Max(5.6f, Data.core.moveSpeed * p.speedMultiplier * p.dashSpeedMultiplier);
                    if (phaseTurns > 0)
                    {
                        chargeTime = .44f;
                        chargeSpeed = Mathf.Clamp((Mathf.Abs(delta.x) + .5f) / chargeTime, 5.5f, 10f);
                    }
                    break;
                case ObjectAttackPattern.HeavySmash:
                    windupDuration = Mathf.Max(.6f, p.prepareSeconds * 1.4f);
                    break;
                case ObjectAttackPattern.LeapStrike:
                    // Strike on descent. The original apex impulse is retained.
                    chargeTime = Mathf.Max(.45f, 2f * p.jumpForce /
                        Mathf.Max(1f, body.mass * body.gravityScale * Mathf.Abs(Physics2D.gravity.y)));
                    chargeSpeed = Mathf.Min(3.8f, Mathf.Abs(delta.x) / chargeTime);
                    windupDuration = Mathf.Max(.52f, p.prepareSeconds);
                    break;
                case ObjectAttackPattern.HitAndRun:
                    chargeSpeed = 3f;
                    break;
            }
            if (followUp)
                windupDuration = pattern == ObjectAttackPattern.RapidCombo ? .19f :
                    pattern == ObjectAttackPattern.Charge ? .55f : .46f;
            travelLeft = chargeSpeed * chargeTime;
            BeginState(ObjectBrainState.AttackPrepare, windupDuration);
        }

        private float StrikeReach => ReachOf(activeAttackPattern);
        private float ReachOf(ObjectAttackPattern pattern) => pattern switch
        {
            ObjectAttackPattern.Charge => 1.25f,
            ObjectAttackPattern.HeavySmash => activeSettings.attackRange * 1.35f,
            ObjectAttackPattern.LeapStrike => activeSettings.attackRange * .8f,
            _ => activeSettings.attackRange
        };

        private void TickCommittedAttack()
        {
            if (!target || target.IsDead || !target.Body)
            {
                CompleteAction(false);
                return;
            }
            switch (state)
            {
                case ObjectBrainState.AttackPrepare:
                    if (stateTimer > 0f) return;
                    if (activeAttackPattern == ObjectAttackPattern.LeapStrike) ApplyJump(activeSettings.jumpForce);
                    BeginState(ObjectBrainState.AttackActive, chargeTime);
                    break;
                case ObjectBrainState.AttackActive:
                    if (!attackApplied) Strike();
                    if (stateTimer > 0f || IsDead) return;
                    StopHorizontalMovement();
                    if (strikesLeft > 0 && ClearLineTo(target))
                    {
                        Vector2 gap = target.Body.position - body.position;
                        var next = PhaseFollowUp(Mathf.Abs(gap.x));
                        float reach = machine ? 5.45f : next == ObjectAttackPattern.Charge ? 5.5f :
                            ReachOf(next) + (next == ObjectAttackPattern.HitAndRun ? activeSettings.activeSeconds * 3f : 0f);
                        if (Mathf.Abs(gap.x) <= reach && Mathf.Abs(gap.y) <= (Ranged(next) ? 2.45f : 1.6f))
                        {
                            --strikesLeft;
                            PrepareStrike(next, true);
                            return;
                        }
                    }
                    recoveryLock = Ranged(activeAttackPattern) ? .38f : .2f;
                    BeginState(ObjectBrainState.AttackRecover, machine ? .85f : activeSettings.recoverySeconds);
                    break;
                case ObjectBrainState.AttackRecover:
                    if (stateTimer <= 0f)
                    {
                        // Keep the entire punish window. Only the idle time AFTER it is
                        // replaced by the machine backing out for a new committed pass.
                        cooldownDuration = machine ? (IsEnraged ? .22f : .48f) :
                            phaseTurns > 0 ? Mathf.Min(.55f, activeSettings.cooldownSeconds) : activeSettings.cooldownSeconds;
                        BeginState(ObjectBrainState.AttackCooldown, cooldownDuration);
                    }
                    break;
                case ObjectBrainState.AttackCooldown:
                    if (phaseRetreat)
                    {
                        if (stateTimer <= 0f) FinishPhaseRetreat();
                        return;
                    }
                    if (PhasePending) { CompleteAction(false); return; }
                    if (machine && IsEnraged) stateTimer = Mathf.Min(stateTimer, .22f);
                    if (stateTimer <= 0f) CompleteAction(false);
                    break;
            }
        }

        private void Strike()
        {
            var p = activeSettings;
            switch (activeAttackPattern)
            {
                case ObjectAttackPattern.Charge:
                    attackApplied = ApplyMeleeAttack(p, 1.35f, StrikeReach / Mathf.Max(.01f, p.attackRange), 1.4f);
                    return;
                case ObjectAttackPattern.LeapStrike:
                    if (body.linearVelocity.y <= 0f) attackApplied = ApplyMeleeAttack(p, 1.5f, .8f, 1.5f);
                    return;
                case ObjectAttackPattern.HitAndRun:
                    attackApplied = ApplyMeleeAttack(p, 1f, 1f, 1f);
                    return;
                case ObjectAttackPattern.RapidCombo:
                    ApplyComboHit(p);
                    break;
                case ObjectAttackPattern.SingleProjectile:
                case ObjectAttackPattern.TripleProjectile:
                    SpawnProjectile(p, shotSlope);
                    if (activeAttackPattern == ObjectAttackPattern.TripleProjectile)
                    {
                        SpawnProjectile(p, shotSlope + .24f);
                        SpawnProjectile(p, shotSlope - .24f);
                    }
                    break;
                case ObjectAttackPattern.SniperBeam:
                    Vector2 delta = target.Body.position - body.position;
                    if (delta.x * (IsFacingRight ? 1f : -1f) >= 0 &&
                        Mathf.Abs(delta.y - Mathf.Abs(delta.x) * shotSlope) <= p.hitboxHeight * .5f && ClearLineTo(target))
                        ApplySniperAttack(p);
                    break;
                default:
                    PerformAttack(activeAttackPattern, p);
                    break;
            }
            attackApplied = true;
        }

        private bool MoveDuringAttack()
        {
            if (!attackLocksRules || activeSettings == null) return false;
            float speed = 0f;
            if (state == ObjectBrainState.AttackActive)
            {
                speed = Mathf.Min(chargeSpeed, travelLeft / Time.fixedDeltaTime);
                travelLeft = Mathf.Max(0f, travelLeft - speed * Time.fixedDeltaTime);
            }
            if (state == ObjectBrainState.AttackCooldown && target && target.Body)
            {
                float gap = Mathf.Abs(target.Body.position.x - body.position.x);
                if (phaseRetreat) speed = gap < 2.95f ? -5.8f : 0f;
                else if (machine && stateTimer <= .22f && gap < 3.5f) speed = -4.4f;
                else if (cooldownDuration - stateTimer < .2f &&
                    (activeAttackPattern == ObjectAttackPattern.HitAndRun || Ranged(activeAttackPattern) && gap < 2.2f))
                    speed = -4f;
                if (speed < 0f && !phaseRetreat) FaceTarget();
            }
            if (speed == 0f) { StopHorizontalMovement(); return true; }
            float vx = IsFacingRight ? speed : -speed;
            // Do not turn an attack around when a wall or the end of a platform is reached.
            if ((state != ObjectBrainState.AttackActive || activeAttackPattern != ObjectAttackPattern.LeapStrike) &&
                ProbeMoveBlock(Mathf.Sign(vx), activeSettings, false) != ObjectMoveBlockReason.None) vx = 0;
            body.linearVelocity = new Vector2(vx, body.linearVelocity.y);
            SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, Mathf.Abs(vx));
            return true;
        }

        private bool ReactToMove(ObjectDamageRequest request)
        {
            bool counter = request.Move == ObjectCombatMove.Counter;
            if (boss && !counter)
            {
                // A boss commits through ordinary pokes. A launcher can extend an existing
                // opening once without pulling a heavy boss into an aerial loop.
                if (request.Move != ObjectCombatMove.Launcher || !IsExposed || stagger > 0f)
                    return true;
            }
            else if (request.Move == ObjectCombatMove.Normal)
                return Reacting;

            if (!boss && request.Move == ObjectCombatMove.AirStrike && !launched && Mathf.Abs(body.linearVelocity.y) < .05f)
                return false;
            float opening = ExposureRemaining;
            Special?.Interrupt();
            CompleteAction(false);
            pendingCombos?.Clear();
            BeginState(ObjectBrainState.Hit, 0f);
            hitStopRemaining = 0;
            if (Animator) Animator.speed = 1f;
            float side = body.position.x >= request.SourcePosition.x ? 1f : -1f;
            if (counter || boss)
            {
                StopHorizontalMovement();
                stagger = counter ? (boss ? 1.25f : .8f) : opening + .25f;
                launched = drivenDown = false;
            }
            else
            {
                launched = true;
                drivenDown = request.Move == ObjectCombatMove.Plunge;
                airTime = 0f;
                stagger = 0f;
                body.linearVelocity = request.Move switch
                {
                    ObjectCombatMove.Launcher => new Vector2(side * 1.5f, 9f),
                    ObjectCombatMove.Plunge => new Vector2(side * .25f, -14f),
                    _ => new Vector2(side * .6f, 1.9f)
                };
            }
            return true;
        }

        private bool TickReaction()
        {
            float dt = Time.deltaTime;
            if (arrival > 0f)
            {
                arrival -= dt;
                return true;
            }
            recoveryLock = Mathf.Max(0f, recoveryLock - dt);
            if (launched)
            {
                airTime += dt;
                if (airTime < 2.5f && (body.linearVelocity.y > .01f ||
                    !RaycastTerrain(body.position, Vector2.down, bodyCollider.bounds.extents.y + .075f,
                        Data.movement.groundMask))) return true;
                launched = false;
                stagger = drivenDown ? .48f : .16f;
                StopHorizontalMovement();
            }
            if (stagger <= 0f) return false;
            stagger = Mathf.Max(0f, stagger - dt);
            if (stagger <= 0f) CompleteAction(false);
            return true;
        }

        private void RecoverFromSpecial()
        {
            if (!campaignCombat || IsDead || Reacting) return;
            CompleteAction(false);
            StopHorizontalMovement();
            recoveryLock = .25f;
            stagger = .7f;
            BeginState(ObjectBrainState.AttackRecover, stagger);
        }
    }
}
