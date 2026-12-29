using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    public sealed partial class EnemyActor2D
    {
        // Opt in when the campaign binds the prefab. The ObjectMaker preview and its
        // rule editor must continue to play the exact authored pattern and timing.
        private bool campaignCombat, boss, machine, launched, drivenDown;
        internal bool UsesCampaignCombat => campaignCombat;
        // A launcher can make contact without actually lifting the target, for example
        // under a low ceiling. Wait for displacement by the physics solver before chasing.
        private float launchOriginY;
        internal bool AllowsChase => !campaignCombat || (!boss && launched && !drivenDown &&
            body && body.simulated && body.bodyType == RigidbodyType2D.Dynamic && body.position.y > launchOriginY + .02f);
        private float stagger, airTime, recoveryLock, chargeSpeed, chargeTime, shotSlope, travelLeft;
        private float arrival, cooldownDuration;
        private float counterRecoil, recoilSide;
        private const float RecoilSeconds = .33f;
        private int attacksStarted, strikesLeft, phaseTurns;
        private bool phaseRetreat, phaseStarted;
        private bool PhasePending => IsEnraged && !phaseStarted;
        private float PhaseSeconds => machine ? .62f : .72f;
        private Transform posedVisual;
        private Quaternion restPose;
        private bool Reacting => launched || stagger > 0f;
        private bool Winding => state == ObjectBrainState.AttackPrepare && ActiveRule != null;
        private bool Committed => phaseRetreat || Winding || state == ObjectBrainState.AttackActive || Special?.OwnsAction == true;

        private float landingDelay;
        private Vector3 landingStart, landingEnd;
        private Vector2 beamOrigin, beamTip;
        private bool InFlight => boss && activeAttackPattern == ObjectAttackPattern.LeapStrike &&
            state == ObjectBrainState.AttackActive && chargeTime - stateTimer < landingDelay;
        public bool IsTelegraphing => !IsDead && (Winding || InFlight || Special?.IsWarning == true);
        public bool GuardsFront => boss && !machine && BrainEnabled && IsTelegraphing && !InFlight &&
            Special?.InFlight != true;
        public ObjectAttackPattern? TelegraphPattern => (Winding || InFlight) && Special?.IsWarning != true ?
            activeAttackPattern : null;
        public float TelegraphProgress
        {
            get
            {
                if (!IsTelegraphing) return 0f;
                if (Special?.IsWarning == true) return Special.Progress;
                float prep = Mathf.Clamp01(1f - stateTimer / Mathf.Max(.01f, windupDuration));
                if (!boss || activeAttackPattern != ObjectAttackPattern.LeapStrike) return prep;
                // The roll needs to meet the landing, not the moment of takeoff.
                return Winding ? .25f * prep : .25f + .75f *
                    Mathf.Clamp01((chargeTime - stateTimer) / Mathf.Max(.01f, landingDelay));
            }
        }

        private void MarkLanding(float first, float last)
        {
            var b = bodyCollider.bounds;
            var start = new Vector3(b.center.x, b.min.y + .13f, 0f);
            var dir = IsFacingRight ? Vector3.right : Vector3.left;
            var wall = RaycastTerrain(start, dir, last, Data.movement.groundMask);
            if (wall) last = wall.distance;
            landingStart = start + dir * Mathf.Clamp(first, 0f, Mathf.Max(0f, last - .38f));
            landingEnd = start + dir * last;
        }

        // Player hits can push the boss back in mid-air. Recoil must never
        // move the actual strike outside the lane that was shown to the hero.
        private bool InLandingLane(float x) => x >= Mathf.Min(landingStart.x, landingEnd.x) - .08f &&
            x <= Mathf.Max(landingStart.x, landingEnd.x) + .08f;

        public float ExposureRemaining => !campaignCombat || IsDead ? 0f : stagger > 0f ? stagger :
            state == ObjectBrainState.AttackRecover ? Mathf.Max(0f, stateTimer) : 0f;
        public bool IsExposed => ExposureRemaining > 0f;
        public bool IsEnraged => boss && !IsDead && CurrentHealthRatio <= .5f;
        public int CounterPower => !boss ? 3 : machine ? 9 : Data.objectId == "Ratatoskr" ? 26 :
            phaseStarted ? Mathf.Max(3, Mathf.RoundToInt(MaxHealth * .04f)) : 3;
        public int PhaseNumber => !boss ? 0 : phaseStarted ? 2 : 1;
        public bool IsChangingPhase => phaseRetreat && !IsDead;
        public float PhaseTransitionProgress => !phaseStarted ? 0f :
            IsChangingPhase ? Mathf.Clamp01(1f - stateTimer / PhaseSeconds) : 1f;
        public string AttackCue => !IsTelegraphing || !boss ? string.Empty :
            Special?.IsWarning == true ? specialAttack.technique switch
            {
                SpecialTechnique.CrowDive => "급강하",
                SpecialTechnique.GunnerMine => "시한 지뢰",
                SpecialTechnique.CaptainAlert => "지원병 호출",
                SpecialTechnique.HeavyCharge => "갑주 돌파",
                SpecialTechnique.BanditCharge => "그림자 습격",
                SpecialTechnique.FortressRage => Special.WarningEnraged ? "성채 돌파" : "화염포",
                _ => "특수 공격"
            } : !string.IsNullOrEmpty(currentStrike.caption) ? currentStrike.caption : activeAttackPattern switch
            {
                ObjectAttackPattern.Charge => machine ? "전기톱 돌진" : "돌진",
                ObjectAttackPattern.HeavySmash => machine ? "톱날 내리찍기" : "내려찍기",
                ObjectAttackPattern.HitAndRun => "기습",
                ObjectAttackPattern.LeapStrike => "도약 강습",
                ObjectAttackPattern.TripleProjectile => "세 갈래 사격",
                ObjectAttackPattern.SingleProjectile => "조준 사격",
                ObjectAttackPattern.SniperBeam => "관통 사격",
                _ => "근접 공격"
            };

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
            if (IsChangingPhase)
                tilt = 7.5f * Mathf.Sin(Mathf.PI * PhaseTransitionProgress);
            else if (IsTelegraphing)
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
            float angle = IsFacingRight ? tilt : -tilt;
            if (counterRecoil > 0f)
            {
                // The impact is from the hero's actual side, including a dodge
                // through the enemy. The feet and all physical probes stay planted.
                float t = 1f - counterRecoil / RecoilSeconds;
                angle = recoilSide * (6f + 15f * Mathf.Cos(3.5f * Mathf.PI * t) * (1f - t));
            }
            var goal = restPose * Quaternion.Euler(0, 0, angle);
            visual.localRotation = Quaternion.RotateTowards(visual.localRotation, goal,
                Time.deltaTime * (counterRecoil > 0f ? 510f : tilt == 0f ? 75f : 240f));
            if (tilt == 0f && visual.localRotation == restPose) RestoreCombatPose();
        }

        private bool ClearLineTo(ObjectActor2D victim)
        {
            Vector2 delta = victim.Body.position - body.position;
            return delta.sqrMagnitude < .0001f ||
                !RaycastTerrain(body.position, delta.normalized, delta.magnitude, Data.movement.groundMask);
        }

        // At full range even a single acorn can push a gunner backwards
        // enough to miss a stationary hero. Pin the shot to the announced
        // segment. A wall can shorten it but never reveal an unmarked lane.
        private Vector2 BeamEnd
        {
            get
            {
                Vector2 path = beamTip - beamOrigin;
                var wall = RaycastTerrain(beamOrigin, path.normalized, path.magnitude, Data.movement.groundMask);
                return wall ? wall.point : beamTip;
            }
        }

        private bool InSniperLane(float range)
        {
            if (!boss)
            {
                if (Vector2.Distance(transform.position, target.transform.position) > range) return false;
                if (!campaignCombat) return true;
                Vector2 offset = target.Body.position - body.position;
                return offset.x * (IsFacingRight ? 1f : -1f) >= 0f &&
                    Mathf.Abs(offset.y - Mathf.Abs(offset.x) * shotSlope) <= activeSettings.hitboxHeight * .5f &&
                    ClearLineTo(target);
            }
            if (!target.BodyCollider || !ClearLineTo(target)) return false;
            Vector2 ray = BeamEnd - beamOrigin;
            if (ray.sqrMagnitude < .001f) return false;
            Vector2 gap = (Vector2)target.BodyCollider.bounds.center - beamOrigin;
            float t = Vector2.Dot(gap, ray) / ray.sqrMagnitude;
            if (t < 0f) return false;
            Vector2 point = beamOrigin + ray * Mathf.Min(1f, t);
            return (target.BodyCollider.ClosestPoint(point) - point).sqrMagnitude <= .05f * .05f;
        }

        private PlayerActor2D rangedAttacker;
        private float pursuitUntil;

        private void NoticeIncomingShot(ObjectDamageRequest hit)
        {
            if (!boss || !BrainEnabled || !hit.Source || hit.Cause != ObjectDamageCause.Attack) return;
            // Acorns can travel farther than a boss's passive sight radius. Use
            // the real contact point, so a scripted remote hit isn't a sight cue.
            var shooter = hit.Source.GetComponentInParent<PlayerActor2D>();
            if (!shooter || shooter.IsDead || !shooter.Body || !shooter.Body.simulated ||
                Mathf.Abs(body.position.x - shooter.Body.position.x) < 5.8f ||
                Mathf.Abs(body.position.x - hit.SourcePosition.x) > bodyCollider.bounds.extents.x + 1.2f ||
                !ClearLineTo(shooter)) return;
            rangedAttacker = shooter;
            pursuitUntil = Time.time + 5f;
            if (target != shooter) ForceTarget(shooter);
        }

        private bool SeesRangedAttacker(ObjectActor2D candidate)
        {
            if (!boss || !candidate || candidate != rangedAttacker || !candidate.Body ||
                !candidate.Body.simulated || candidate.IsDead || Time.time >= pursuitUntil) return false;
            Vector2 gap = candidate.Body.position - body.position;
            return Mathf.Abs(gap.x) <= 22f && Mathf.Abs(gap.y) < 2.6f && ClearLineTo(candidate);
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
            else if (PhasePending || boss && phaseStarted && (phaseTurns & 1) == 0)
            {
                distance = Mathf.Max(5.65f, distance);
                height = Mathf.Max(2.45f, height);
            }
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
            if (!target || !target.Body) return;
            float delta = target.Body.position.x - body.position.x;
            if (boss)
            {
                if (Mathf.Abs(delta) > Data.attack.attackRange + .3f && SeesRangedAttacker(target))
                {
                    direction = Mathf.Sign(delta);
                    speed = Mathf.Max(speed, 3.85f);
                }
                return;
            }
            if (!AnotherEnemyCommitted(target)) return;
            // A supporting enemy holds the flank instead of standing inside the attacker.
            float separation = activeSettings.followPattern == ObjectAIFollowPattern.KeepAttackDistance ? 3.8f : 2.15f;
            if (Mathf.Abs(delta) < separation - .35f)
            {
                direction = -Mathf.Sign(delta);
                speed *= .65f;
            }
            else if (Mathf.Abs(delta) <= separation) speed = 0;
        }

        // Each entry owns one warning and one hit window. A follow-up is chosen
        // only after the first contact ends, so crossing behind can bait a miss.
        private enum Hazard
        {
            None, Saw, ReturningSaw, Furnace, Feathers, Grenade, Cluster,
            Vines, Spore, Storm, Crosscut, Spears, Tremor, TwinGears
        }

        private readonly struct BossStrike
        {
            public readonly ObjectAttackPattern pattern;
            public readonly string caption;
            public readonly Hazard hazard;
            public BossStrike(ObjectAttackPattern pattern, string caption = "", Hazard hazard = Hazard.None)
            {
                this.pattern = pattern;
                this.caption = caption;
                this.hazard = hazard;
            }
        }

        private BossStrike currentStrike;
        private BossField field;
        private bool UsingField => boss && currentStrike.hazard != Hazard.None &&
            (Winding || state == ObjectBrainState.AttackActive);

        private BossStrike SelectBossStrike(float gap, bool followUp)
        {
            const ObjectAttackPattern slam = ObjectAttackPattern.HeavySmash,
                dash = ObjectAttackPattern.Charge, cut = ObjectAttackPattern.HitAndRun,
                dive = ObjectAttackPattern.LeapStrike, single = ObjectAttackPattern.SingleProjectile,
                fan = ObjectAttackPattern.TripleProjectile, beam = ObjectAttackPattern.SniperBeam,
                area = ObjectAttackPattern.AreaPulse;
            bool second = phaseStarted;
            int turn = second ? phaseTurns : attacksStarted;
            bool alternate = (turn & 1) == 0;
            switch (Data.objectId)
            {
                case "Machine":
                    if (followUp) return new BossStrike(single, "되돌아오는 톱날", Hazard.ReturningSaw);
                    if (second && !alternate) return new BossStrike(area, "과열 분출", Hazard.Furnace);
                    if (second) return gap < 2.2f ? new BossStrike(slam, "톱날 내리찍기") : new BossStrike(dash, "전기톱 돌진");
                    if (turn % 3 == 2) return new BossStrike(single, "바닥 톱날", Hazard.Saw);
                    return gap < 1.85f ? new BossStrike(slam, "톱날 내리찍기") : new BossStrike(dash, "전기톱 돌진");
                case "Karaka":
                    if (followUp) return new BossStrike(dive, "갈고리 발톱");
                    if (!second && alternate && gap < 2.1f) return new BossStrike(cut, "날개 쓸기");
                    return second && !alternate ? new BossStrike(area, "검은 깃비", Hazard.Feathers) : new BossStrike(dive, "도약 강습");
                case "Bluffin":
                    if (followUp) return new BossStrike(fan, "산탄 사격");
                    if (second && !alternate) return new BossStrike(area, "쌍폭탄", Hazard.Cluster);
                    return !second && alternate ? new BossStrike(area, "포탄 투척", Hazard.Grenade) : new BossStrike(single, "화승총");
                case "Sabel":
                    if (followUp) return new BossStrike(single, "속박탄");
                    if (alternate) return new BossStrike(fan, "가시 일제 사격");
                    return second ? new BossStrike(area, "휘감는 뿌리", Hazard.Vines) : new BossStrike(single, "속박탄");
                case "Poison":
                    if (followUp) return new BossStrike(fan, "독성 산탄");
                    if (!second && alternate) return new BossStrike(single, "독침 사격");
                    return second && !alternate ? new BossStrike(single, "독포자 낙하", Hazard.Spore) : new BossStrike(fan, "독성 산탄");
                case "Phalloid":
                    if (followUp) return new BossStrike(beam, "마비 광선");
                    if (second && !alternate) return new BossStrike(area, "뇌전 지대", Hazard.Storm);
                    return !second && alternate ? new BossStrike(beam, "마비 광선") : new BossStrike(fan, "마비 포자");
                case "Tan":
                    if (followUp) return new BossStrike(single, "연막탄");
                    if (second && !alternate) return new BossStrike(area, "연쇄 폭격", Hazard.Cluster);
                    return !alternate ? new BossStrike(area, "폭탄 투척", Hazard.Grenade) : new BossStrike(fan, "파편 사격");
                case "Ramka":
                    if (followUp) return new BossStrike(gap > 2.1f ? dash : cut, "뿔 들이받기");
                    if (!second && alternate) return new BossStrike(slam, "지팡이 찍기");
                    return second && !alternate ? new BossStrike(slam, "그림자 협공", Hazard.Crosscut) : new BossStrike(cut, "기습");
                case "Skara":
                    if (followUp) return new BossStrike(dash, "나팔 돌격");
                    if (!second && alternate) return new BossStrike(dash, "진격");
                    return second && !alternate ? new BossStrike(area, "창병 일제 사격", Hazard.Spears) : new BossStrike(cut, "기습 돌파");
                case "Doryama":
                    if (followUp) return new BossStrike(slam, "철권 내리찍기");
                    if (!second && alternate) return new BossStrike(cut, "어깨 밀치기");
                    return second && !alternate ? new BossStrike(area, "대지 파쇄", Hazard.Tremor) : new BossStrike(slam, "철권 내리찍기");
                case "Ratatoskr":
                    if (followUp && currentStrike.pattern == ObjectAttackPattern.RapidCombo)
                        return strikesLeft == 2 ? new BossStrike(ObjectAttackPattern.RapidCombo, "되베기") :
                            new BossStrike(dash, "관통 돌파");
                    if (followUp) return new BossStrike(beam, "쌍검 섬광");
                    if (second && !alternate) return new BossStrike(area, "톱니바퀴 협공", Hazard.TwinGears);
                    if (second) return gap <= 2.15f ? new BossStrike(ObjectAttackPattern.RapidCombo, "쌍검 연무") :
                        new BossStrike(dash, "관통 돌파");
                    return alternate ? new BossStrike(area, "성채 폭격", Hazard.Cluster) : new BossStrike(beam, "쌍검 섬광");
                default:
                    return new BossStrike(activeSettings.attackPattern);
            }
        }

        private void CommitAttack(ObjectAttackPattern pattern)
        {
            attackLocksRules = true;
            ++attacksStarted;
            // The phase change is a separate, playable beat. A committed warning,
            // recovery and any earned counter window all finish before it starts.
            if (PhasePending)
            {
                phaseStarted = phaseRetreat = true;
                StartPhaseMove();
                BeginState(ObjectBrainState.AttackCooldown, PhaseSeconds);
                return;
            }
            if (boss && phaseStarted) ++phaseTurns;
            BeginSequence(pattern);
        }

        private void BeginSequence(ObjectAttackPattern pattern)
        {
            float gap = Mathf.Abs(target.Body.position.x - body.position.x);
            var strike = boss ? SelectBossStrike(gap, false) : new BossStrike(pattern);
            strikesLeft = strike.pattern == ObjectAttackPattern.RapidCombo ? 2 :
                phaseStarted && (phaseTurns & 1) == 1 ? 1 : 0;
            PrepareStrike(strike, false);
        }

        // Use the second phase to break close-range trading. A crow can cross
        // over a nearby hero. Grounded fighters respect their authored cliff probes.
        private bool crossing;
        private float phaseDistance;

        private void StartPhaseMove()
        {
            crossing = false;
            phaseDistance = 0f;
            FaceTarget();
            if (Data.objectId != "Karaka" || !bodyCollider || !target.Body) return;
            float gap = Mathf.Abs(target.Body.position.x - body.position.x);
            if (gap > 2.35f) return;
            float distance = gap + 2.3f;
            float sign = IsFacingRight ? 1 : -1;
            Bounds b = bodyCollider.bounds;
            float edge = b.center.x + sign * (distance + b.extents.x);
            if (TravelBounds is Vector2 limits && (edge < limits.x || edge > limits.y)) return;
            const float flight = .64f;
            float gravity = Mathf.Abs(Physics2D.gravity.y) * body.gravityScale;
            float clearance = gravity * flight * flight / 8f + .1f;
            // Check the floor along the whole arc first. Never jump across a pit
            // or beneath a low ceiling because the target switched sides.
            int steps = Mathf.CeilToInt(Mathf.Abs(edge - b.center.x) / .26f);
            for (int i = 0; i <= steps; ++i)
            {
                float x = Mathf.Lerp(b.center.x, edge, i / (float)steps);
                var top = new Vector2(x, b.max.y + clearance);
                var ground = RaycastTerrain(top, Vector2.down, b.size.y + clearance + .15f, Data.movement.groundMask);
                if (!ground || Mathf.Abs(ground.point.y - b.min.y) > .15f ||
                    RaycastTerrain(new Vector2(x, b.max.y), Vector2.up, clearance, Data.movement.groundMask)) return;
            }
            crossing = true;
            phaseDistance = travelLeft = distance;
            ApplyJump(.5f * gravity * body.mass * flight);
        }

        private float PhaseMovement(float gap)
        {
            float t = PhaseTransitionProgress;
            if (machine) return gap < 3.15f && t < .5f ? -5.8f : 0f;
            if (crossing)
            {
                float speed = Mathf.Min(phaseDistance / .64f, travelLeft / Time.fixedDeltaTime);
                travelLeft = Mathf.Max(0f, travelLeft - speed * Time.fixedDeltaTime);
                return speed;
            }
            bool heavy = Data.objectId == "Doryama";
            float travel = heavy ? .68f : .78f;
            if (t >= travel || gap >= (heavy ? 3.05f : 3.85f)) return 0f;
            return -(heavy ? 7.9f : 10.8f) * (.8f + .34f * Mathf.Sin(t / travel * Mathf.PI));
        }

        private void FinishPhaseRetreat()
        {
            phaseRetreat = false;
            StopHorizontalMovement();
            Vector2 gap = target.Body.position - body.position;
            if (!ClearLineTo(target) || Mathf.Abs(gap.x) > 6.25f || Mathf.Abs(gap.y) > 2.55f)
            {
                CompleteAction(false);
                return;
            }
            phaseTurns = 1;
            BeginSequence(activeSettings.attackPattern);
        }


        private void PrepareStrike(BossStrike strike, bool followUp)
        {
            currentStrike = strike;
            var pattern = activeAttackPattern = strike.pattern;
            FaceTarget();
            StopHorizontalMovement();
            Vector2 delta = target.Body.position - body.position;
            // The muzzle and the projectile follow the exact same direction, fixed at the tell.
            shotSlope = Mathf.Clamp(delta.y / Mathf.Max(.6f, Mathf.Abs(delta.x)), -.55f, .55f);
            var p = activeSettings;
            if (boss && pattern == ObjectAttackPattern.SniperBeam)
            {
                beamOrigin = BodyCollider.bounds.center;
                beamTip = beamOrigin + new Vector2(IsFacingRight ? 1f : -1f, shotSlope) * StrikeReach;
                beamTip = BeamEnd;
            }
            if (strike.hazard != Hazard.None)
            {
                field ??= new BossField(this);
                field.Arm(strike.hazard, target);
                windupDuration = field.WarningSeconds;
                chargeTime = field.ActiveSeconds;
                chargeSpeed = travelLeft = 0f;
                BeginState(ObjectBrainState.AttackPrepare, windupDuration);
                GameSignal?.Invoke("Enemy.BossTell", gameObject);
                return;
            }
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
                    if (boss)
                    {
                        // Solve the descending crossing of the target's hit height.
                        // Semi-implicit gravity advances the first step before travel.
                        float g = Mathf.Max(.1f, body.gravityScale * Mathf.Abs(Physics2D.gravity.y));
                        float rise = p.jumpForce / body.mass - .5f * g * Time.fixedDeltaTime;
                        float y = p.hitboxHeight * .5f + delta.y;
                        landingDelay = Mathf.Clamp((rise + Mathf.Sqrt(Mathf.Max(0f, rise * rise - 2f * g * y))) / g,
                            .28f, chargeTime - .08f);
                        MarkLanding(landingDelay * chargeSpeed, chargeTime * chargeSpeed + StrikeReach);
                    }
                    break;
                case ObjectAttackPattern.HitAndRun:
                    chargeSpeed = 3f;
                    break;
                case ObjectAttackPattern.RapidCombo when boss:
                    windupDuration = .61f;
                    chargeTime = .16f;
                    break;
            }
            if (followUp)
                windupDuration = pattern == ObjectAttackPattern.RapidCombo ? (boss ? .34f : .19f) :
                    pattern == ObjectAttackPattern.Charge ? .55f : .46f;
            travelLeft = chargeSpeed * chargeTime;
            BeginState(ObjectBrainState.AttackPrepare, windupDuration);
        }

        private float StrikeReach => ReachOf(activeAttackPattern);
        private float ReachOf(ObjectAttackPattern pattern) => pattern switch
        {
            ObjectAttackPattern.Charge => 1.25f,
            ObjectAttackPattern.RapidCombo when boss => 2.15f,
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
                        var next = boss ? SelectBossStrike(Mathf.Abs(gap.x), true) : currentStrike;
                        float reach = next.hazard != Hazard.None ? 6.25f :
                            next.pattern == ObjectAttackPattern.Charge ? 5.5f :
                            next.pattern == ObjectAttackPattern.LeapStrike ? 3.25f :
                            ReachOf(next.pattern) + (next.pattern == ObjectAttackPattern.HitAndRun ? activeSettings.activeSeconds * 3f : 0f);
                        float height = next.hazard != Hazard.None || Ranged(next.pattern) ? 2.45f : 1.6f;
                        if (Mathf.Abs(gap.x) <= reach && Mathf.Abs(gap.y) <= height)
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
                            boss ? Mathf.Min(.52f, activeSettings.cooldownSeconds) : activeSettings.cooldownSeconds;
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
            if (UsingField)
            {
                attackApplied = field.TryContact(target, chargeTime - stateTimer);
                return;
            }
            var p = activeSettings;
            switch (activeAttackPattern)
            {
                case ObjectAttackPattern.Charge:
                    attackApplied = ApplyMeleeAttack(p, machine ? 1f : 1.35f, StrikeReach / Mathf.Max(.01f, p.attackRange), 1.4f);
                    return;
                case ObjectAttackPattern.HeavySmash when machine:
                    attackApplied = ApplyMeleeAttack(p, 1.35f, 1.35f, 1.8f);
                    return;
                case ObjectAttackPattern.LeapStrike:
                    if (!InFlight && body.linearVelocity.y <= 0f && (!boss || InLandingLane(target.Body.position.x)))
                        attackApplied = ApplyMeleeAttack(p, 1.5f, .8f, 1.5f);
                    return;
                case ObjectAttackPattern.HitAndRun:
                    attackApplied = ApplyMeleeAttack(p, 1f, 1f, 1f);
                    return;
                case ObjectAttackPattern.RapidCombo when boss:
                    attackApplied = ApplyMeleeAttack(p, .7f, StrikeReach / Mathf.Max(.01f, p.attackRange), .5f, .27f);
                    return;
                case ObjectAttackPattern.RapidCombo:
                    ApplyComboHit(p);
                    break;
                case ObjectAttackPattern.SingleProjectile:
                case ObjectAttackPattern.TripleProjectile:
                    SpawnProjectile(p, shotSlope);
                    if (activeAttackPattern == ObjectAttackPattern.TripleProjectile)
                    {
                        SpawnProjectile(p, shotSlope + FanSpread);
                        SpawnProjectile(p, shotSlope - FanSpread);
                    }
                    break;
                case ObjectAttackPattern.SniperBeam:
                    ApplySniperAttack(p);
                    break;
                default:
                    PerformAttack(activeAttackPattern, p);
                    break;
            }
            attackApplied = true;
        }

        private const float RecoverySpace = .96f;
        private bool gateCounter;

        // The two bodies pass through one another during a roll or a charge. Only the
        // recovering boss should yield space after a cross-up, never the player's feet.
        private bool GiveGroundOnRecovery()
        {
            if (!boss || !IsExposed || !bodyCollider || !body.simulated || !target || target.IsDead ||
                !(target is PlayerActor2D hero) || !hero.Body || !hero.Body.simulated || !hero.BodyCollider ||
                hero.Combat.IsDodging || Mathf.Abs(hero.Body.linearVelocity.x) > .25f ||
                hero.Body.bodyType == RigidbodyType2D.Dynamic && !hero.IsGrounded) return false;

            Bounds b = bodyCollider.bounds, player = hero.BodyCollider.bounds;
            float delta = b.center.x - player.center.x;
            float gap = Mathf.Abs(delta);
            // Keep the shortest follow-up (the first punch) in range.
            float rest = Mathf.Clamp(.86f * (b.extents.x + player.extents.x), .82f, RecoverySpace);
            if (gap >= rest - .01f || Mathf.Abs(b.min.y - player.min.y) > .45f) return false;
            float side = gap > .01f ? Mathf.Sign(delta) : hero.IsFacingRight ? 1f : -1f;
            // A counter at Sabel's gate can leave both centres on the same spot.
            // Slip past only during recoil, and only if there is a clear landing.
            if (counterRecoil > 0f && Data.objectId == "Sabel" && gap < player.extents.x &&
                TravelBounds is Vector2 limits)
            {
                float near = body.position.x + side * (rest - gap);
                float far = body.position.x - side * (rest + gap);
                if ((near < limits.x || near > limits.y) && far >= limits.x && far <= limits.y &&
                    ClearRecoveryPath(b, -side, rest + gap))
                {
                    if (gateCounter)
                    {
                        gateCounter = false;
                        hero.Combat.RememberGateRecoil(this, side);
                    }
                    side = -side;
                }
            }
            float step = Mathf.Min(rest - side * delta, 5.2f * Time.fixedDeltaTime);
            if (!ClearRecoveryPath(b, side, step)) return false;
            body.linearVelocity = new Vector2(side * step / Time.fixedDeltaTime, body.linearVelocity.y);
            return true;
        }

        private bool ClearRecoveryPath(Bounds b, float side, float distance)
        {
            LayerMask terrain = Data.movement.groundMask;
            float reach = b.extents.x + distance + .02f;
            if (!RaycastTerrain(b.center, Vector2.down, b.extents.y + .18f, terrain) ||
                RaycastTerrain(b.center, Vector2.right * side, reach, terrain)) return false;
            // Check the leading foot along the whole path before crossing a broken bridge.
            for (float x = reach; x > b.extents.x; x -= .25f)
            {
                var support = RaycastTerrain(new Vector2(b.center.x + side * x, b.center.y),
                    Vector2.down, b.extents.y + .36f, terrain);
                if (!support || support.normal.y < .7f || Mathf.Abs(support.point.y - b.min.y) > .36f) return false;
            }
            return true;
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
                if (phaseRetreat) speed = PhaseMovement(gap);
                else if (machine && stateTimer <= .22f && gap < 3.5f) speed = -4.4f;
                else if (cooldownDuration - stateTimer < .2f &&
                    (activeAttackPattern == ObjectAttackPattern.HitAndRun || Ranged(activeAttackPattern) && gap < 2.2f))
                    speed = -4f;
                if (speed < 0f && !phaseRetreat) FaceTarget();
            }
            if (speed == 0f) { StopHorizontalMovement(); return true; }
            float vx = IsFacingRight ? speed : -speed;
            // Do not turn an attack around when a wall or the end of a platform is reached.
            if (!(phaseRetreat && crossing) &&
                (state != ObjectBrainState.AttackActive || activeAttackPattern != ObjectAttackPattern.LeapStrike) &&
                ProbeMoveBlock(Mathf.Sign(vx), activeSettings, false) != ObjectMoveBlockReason.None) vx = 0;
            body.linearVelocity = new Vector2(vx, body.linearVelocity.y);
            SetAnimatorFloat(ObjectAnimatorGraph2D.SpeedParameter, Mathf.Abs(vx));
            return true;
        }

        private bool ReactToMove(ObjectDamageRequest request)
        {
            NoticeIncomingShot(request);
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
                if (counter && boss)
                {
                    counterRecoil = RecoilSeconds;
                    recoilSide = -side;
                    gateCounter = Data.objectId == "Sabel" && target && request.Source == target.gameObject;
                }
                stagger = counter ? (boss ? 1.25f : .8f) : opening + .25f;
                launched = drivenDown = false;
            }
            else
            {
                launched = true;
                drivenDown = request.Move == ObjectCombatMove.Plunge;
                if (request.Move == ObjectCombatMove.Launcher) launchOriginY = body.position.y;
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
            counterRecoil = Mathf.Max(0f, counterRecoil - dt);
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
