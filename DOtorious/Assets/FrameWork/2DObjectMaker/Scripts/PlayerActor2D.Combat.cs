using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JYW.Game.ObjectMaker
{
    public sealed partial class PlayerActor2D
    {
        // Active frames own the feedback. A buffered but interrupted attack never emits a strike.
        public event Action<int, int, ObjectCombatMove> StrikeStarted;
        public event Action PerfectDodged;

        private void NotifyPerfectDodge() => PerfectDodged?.Invoke();

        public sealed partial class CombatMotor
        {
            private ObjectCombatMove bufferedMove;
            private ObjectActor2D counterTarget, chaseTarget;
            private EnemyActor2D gateRecoil;
            private float gateSide, gateRecoilUntil;
            private float counterUntil = -1f, chaseUntil = -1f, followUntil = -1f;
            private int airSustains;
            private bool confirmed, aerialPlunge, dodgedThisRoll;
            public ObjectCombatMove CurrentMove { get; private set; }
            public bool IsPlunging { get; private set; }
            public float CounterRemaining => Mathf.Max(0, counterUntil - Time.time);
            public bool CounterReady => CounterRemaining > 0;
            private const float ChaseDuration = .32f;
            public bool ChaseReady => chaseUntil > Time.time && controller.IsGrounded && FindChaseTarget();
            public float ChaseRemainingFraction => ChaseReady ? Mathf.Clamp01((chaseUntil - Time.time) / ChaseDuration) : 0f;
            public bool IsChasing => chaseTarget && !chaseTarget.IsDead && Time.time < followUntil && !controller.IsGrounded;
            public bool CanFollowUp => confirmed && !IsPlunging && controller.IsAttacking;
            internal int Step { get; private set; }
            internal int LinkBonus { get; private set; }
            internal float LinkSafeAt { get; private set; }
            internal int BasicIndex => LightSlot;
            // A stationary, script-driven actor may have no ground probe or gravity.
            private bool Airborne => !controller.IsGrounded && actor.Body.bodyType == RigidbodyType2D.Dynamic;

            internal bool LaunchPressed(Keyboard keys)
            {
                int index = LightSlot;
                return index >= 0 && keys.upArrowKey.isPressed && controller.IsGrounded &&
                    WasPressedThisFrame(keys, controller.Settings.attacks[index].key);
            }

            internal ObjectCombatMove CommandFor(int index, Keyboard keys)
            {
                if (index != LightSlot) return ObjectCombatMove.Normal;
                if (CounterReady) return ObjectCombatMove.Counter;
                if (keys.downArrowKey.isPressed) return ObjectCombatMove.Plunge;
                if (Airborne) return ObjectCombatMove.AirStrike;
                return controller.IsGrounded && keys.upArrowKey.isPressed ? ObjectCombatMove.Launcher : ObjectCombatMove.Normal;
            }

            private ObjectCombatMove BufferedCommand()
            {
                if (bufferedAttack != LightSlot) return bufferedMove;
                if (CounterReady) return ObjectCombatMove.Counter;
                // The feet may cross a ledge during the input buffer. Retain a deliberate down strike.
                if (bufferedMove == ObjectCombatMove.Plunge) return bufferedMove;
                if (Airborne) return ObjectCombatMove.AirStrike;
                return bufferedMove == ObjectCombatMove.Launcher && controller.IsGrounded
                    ? ObjectCombatMove.Launcher : ObjectCombatMove.Normal;
            }

            internal bool ValidMove(int index, ObjectCombatMove move)
            {
                if (move == ObjectCombatMove.Normal) return true;
                if (index != LightSlot) return false;
                return move switch
                {
                    ObjectCombatMove.Launcher => controller.IsGrounded,
                    ObjectCombatMove.AirStrike => !controller.IsGrounded,
                    ObjectCombatMove.Counter => CounterReady,
                    ObjectCombatMove.Plunge => true,
                    _ => false
                };
            }

            internal bool CanCancelInto(int index, ObjectCombatMove move)
            {
                if (IsDodging && move == ObjectCombatMove.Counter)
                    return CounterReady && Time.time >= rollStarted + .065f;
                if (!CanFollowUp) return false;
                if (index != controller.CurrentAttackIndex) return true;
                // Neutral repeat presses keep the three-hit string. Direction changes branch out of it.
                return move != CurrentMove && move != ObjectCombatMove.Normal;
            }

            internal bool IsSkillLink(int index) =>
                CanFollowUp && controller.CurrentAttackIndex == LightSlot && index != LightSlot && index != DodgeSlot;

            internal void StartStep(ObjectCombatMove move, bool link)
            {
                if (gateRecoil) FaceAfterGateRecoil(move);
                ++Step;
                CurrentMove = move;
                confirmed = false;
                chaseUntil = -1f;
                if (move != ObjectCombatMove.AirStrike) EndChase();
                LinkBonus = link ? 1 : 0;
                lastAttack = -1;
                if (light == null && LightSlot >= 0)
                    ApplyLoadout(actor.Data.core.defense, actor.Data.player.attacks[LightSlot].damage);
                TuneStrike();
                if (IsDodging) dodgedThisRoll = false;
                if (move == ObjectCombatMove.Counter)
                {
                    counterUntil = -1f;
                    FaceCounterTarget();
                }
                aerialPlunge = IsPlunging = move == ObjectCombatMove.Plunge && Airborne;
                if (IsPlunging)
                {
                    controller.ClearJumpWindow();
                    controller.jumpAscending = false;
                    DrivePlunge();
                }
            }

            internal void FaceCounterTarget()
            {
                // A charge can cross the roll during the short wind-up. Commit to the
                // attacker's side on the first active frame, then keep the strike locked.
                if (CurrentMove == ObjectCombatMove.Counter && counterTarget && !counterTarget.IsDead)
                    actor.SetFacing(counterTarget.Body.position.x - actor.Body.position.x);
            }

            // A counter can send Sabel through the hero when the wall blocks her recoil.
            // Only the next neutral punch or throw can turn. Never steer a running attack.
            internal void RememberGateRecoil(EnemyActor2D enemy, float wallSide)
            {
                if (Mathf.Abs(controller.MoveInput) > .001f || actor.IsFacingRight != (wallSide > 0f)) return;
                gateRecoil = enemy;
                gateSide = wallSide;
                gateRecoilUntil = Time.time + .45f;
            }

            internal void ForgetGateRecoil() => gateRecoil = null;

            private void FaceAfterGateRecoil(ObjectCombatMove move)
            {
                EnemyActor2D enemy = gateRecoil;
                ForgetGateRecoil();
                var key = controller.Settings.attacks[controller.CurrentAttackIndex].key;
                if (move != ObjectCombatMove.Normal || (key != Key.Z && key != Key.X) ||
                    Time.time > gateRecoilUntil || guarding || Airborne ||
                    Mathf.Abs(controller.MoveInput) > .001f || Mathf.Abs(actor.Body.linearVelocity.x) > .25f ||
                    actor.IsFacingRight != (gateSide > 0f) || !enemy.isActiveAndEnabled ||
                    enemy.IsDead || !enemy.IsExposed || !enemy.Body || !enemy.Body.simulated) return;
                Vector2 gap = enemy.Body.position - actor.Body.position;
                if (Mathf.Abs(gap.y) > .65f || Mathf.Abs(gap.x) > 1.15f) return;
                if (gap.x * gateSide < -.01f) actor.SetFacing(gap.x);
                else gateRecoil = enemy; // An early link can start before she has crossed.
            }

            internal void EndStep()
            {
                confirmed = IsPlunging = aerialPlunge = false;
                CurrentMove = ObjectCombatMove.Normal;
                LinkBonus = 0;
                if (guarding) EndGuard();
            }

            internal void BreakChain()
            {
                ForgetGateRecoil();
                counterUntil = chaseUntil = -1f;
                counterTarget = null;
                EndChase();
            }

            internal int PoseStep(int step, int count)
            {
                if (CurrentMove == ObjectCombatMove.Launcher) return Mathf.Min(2, count - 1);
                if (CurrentMove == ObjectCombatMove.Counter) return Mathf.Min(1, count - 1);
                return step;
            }

            internal int PoseAttack(int index)
            {
                if (CurrentMove != ObjectCombatMove.Plunge) return index;
                // Borrow the equipped hammer's overhead motion without changing its cooldown or binding.
                int hammer = actor.Data.player.attacks.FindIndex(a => a != null && a != light &&
                    a.pattern == ObjectPlayerAttackPattern.Melee);
                return hammer >= 0 ? hammer : index;
            }

            internal float Windup(float normal) => CurrentMove switch
            {
                ObjectCombatMove.Launcher => .065f,
                ObjectCombatMove.Counter => .025f,
                ObjectCombatMove.AirStrike => .035f,
                ObjectCombatMove.Plunge => aerialPlunge ? 0 : .115f,
                _ => normal
            };

            internal float Recovery(float normal) => CurrentMove switch
            {
                ObjectCombatMove.Launcher => .17f,
                ObjectCombatMove.Plunge => .20f,
                ObjectCombatMove.Counter => .13f,
                _ => normal
            };

            // Called before defense absorbs the hit. Only an actual hostile contact in the early
            // part of one roll earns a counter. A lingering attack cannot refresh the window.
            public bool TryPerfectDodge(ObjectDamageRequest incoming)
            {
                if (!CanAct || incoming.Amount <= 0 || !incoming.Source ||
                    (incoming.Cause != ObjectDamageCause.Attack && incoming.Cause != ObjectDamageCause.Contact))
                    return false;
                if (CurrentMove == ObjectCombatMove.Counter && Time.time < controller.attackStepStartedAt + .13f)
                    return true;
                if (!IsDodging || !guarding || Time.time >= guardUntil || Time.time - rollStarted > .09f)
                    return false;
                var enemy = incoming.Source.GetComponentInParent<EnemyActor2D>();
                if (!enemy) return false;
                if (!dodgedThisRoll)
                {
                    dodgedThisRoll = true;
                    counterTarget = enemy;
                    counterUntil = Time.time + .85f;
                    controller.NotifyPerfectDodge();
                }
                return true;
            }

            internal void ConfirmHit(ObjectActor2D target, int step)
            {
                // A thrown acorn may arrive several swings later. It must never cancel an unrelated move.
                if (step != Step || !controller.IsAttacking || confirmed) return;
                confirmed = true;
                LinkSafeAt = Time.time + actor.Data.player.attacks[controller.CurrentAttackIndex].targetInvulnerabilitySeconds;
                if (CurrentMove == ObjectCombatMove.Launcher)
                {
                    chaseTarget = target;
                    chaseUntil = Time.time + ChaseDuration;
                }
                if (CurrentMove == ObjectCombatMove.AirStrike && airSustains < 2 && !controller.IsGrounded)
                {
                    ++airSustains;
                    if (target == chaseTarget) followUntil = Mathf.Max(followUntil, Time.time + .24f);
                    Vector2 v = actor.Body.linearVelocity;
                    actor.Body.linearVelocity = new Vector2(v.x, Mathf.Max(v.y, 2.25f));
                }
            }

            private static bool CanChase(ObjectActor2D target) => target && target.isActiveAndEnabled &&
                !target.IsDead && target is EnemyActor2D enemy && enemy.AllowsChase;

            private ObjectActor2D FindChaseTarget()
            {
                if (CanChase(chaseTarget)) return chaseTarget;
                // One sweep may also hit a boss or finish a weaker guard before lifting
                // another. Check the actual victims of this swing, never a nearby bystander.
                foreach (var target in controller.damagedThisStep)
                    if (CanChase(target)) return target;
                return null;
            }

            internal void BeginChase()
            {
                chaseTarget = FindChaseTarget();
                chaseUntil = -1f;
                followUntil = Time.time + .42f;
                if (CurrentMove == ObjectCombatMove.Launcher)
                    controller.FinishAttack(actor.Data.player.attacks[LightSlot]);
                if (LightSlot >= 0) controller.nextAttackAt[LightSlot] = Time.time;
                BufferAttack(-1);
            }

            private void EndChase()
            {
                followUntil = -1f;
                chaseTarget = null;
            }

            private Vector2 GuideChase(Vector2 velocity)
            {
                if (!IsChasing) return velocity;
                Vector2 delta = chaseTarget.Body.position - actor.Body.position;
                if (Mathf.Abs(delta.x) > 3f || Mathf.Abs(delta.y) > 3.5f) return velocity;
                // Opposite input breaks away. Otherwise settle within punching distance without
                // crossing the target or forcing movement through a wall.
                float side = delta.x < 0 ? -1 : 1;
                if (controller.MoveInput * side < -.1f)
                {
                    EndChase();
                    return velocity;
                }
                float distance = Mathf.Abs(delta.x);
                velocity.x = side * Mathf.Clamp((distance - .78f) * 10f, 0, 6.25f);
                // A low beam can stop the ascent almost immediately. Briefly arrest the fall
                // without changing gravity, teleporting or disabling collision with the beam.
                if (velocity.y < .3f) velocity.y = .3f;
                return velocity;
            }

            private void DrivePlunge()
            {
                var v = actor.Body.linearVelocity;
                actor.Body.linearVelocity = new Vector2(v.x, -17.5f);
            }

            internal bool Descend(ObjectPlayerAttack attack)
            {
                if (controller.IsGrounded)
                {
                    IsPlunging = false;
                    controller.phaseEndsAt = Time.time;
                    return false;
                }
                if (Time.time - controller.attackStepStartedAt > 2f)
                {
                    controller.CancelAttack();
                    return true;
                }
                // Along the descent, the boots drive airborne enemies down. The same target
                // cannot take a second hit from the landing shockwave.
                controller.DamageBox(actor.Body.position + Vector2.down * .55f, new Vector2(1.45f, 1.45f), attack);
                return true;
            }

            internal void Swing(Vector2 end, ObjectPlayerAttack attack)
            {
                Vector2 start = actor.Body.position;
                float height = attack.hitboxHeight;
                float direction = controller.attackDirection;
                switch (CurrentMove)
                {
                    case ObjectCombatMove.Launcher:
                        start.y += .45f;
                        end += new Vector2(direction * .20f, .45f);
                        height = Mathf.Max(height, 2.15f);
                        break;
                    case ObjectCombatMove.AirStrike:
                        start.x -= direction * .22f;
                        end.x += direction * .18f;
                        height = Mathf.Max(height, 1.7f);
                        break;
                    case ObjectCombatMove.Counter:
                        end.x += direction * .58f;
                        height = Mathf.Max(height, 1.7f);
                        break;
                    case ObjectCombatMove.Plunge:
                        controller.DamageBox(start + Vector2.down * .30f,
                            new Vector2(aerialPlunge ? 4.3f : 3.1f, 1.6f), attack);
                        return;
                }
                controller.DamageBox((start + end) * .5f, new Vector2(Mathf.Abs(end.x - start.x), height), attack);
            }

            internal bool BehindSwing(float offset) => CurrentMove switch
            {
                ObjectCombatMove.Plunge => false,
                ObjectCombatMove.AirStrike => offset < -.22f,
                _ => offset < 0
            };

            internal static int ExposureBonus(ObjectActor2D target) =>
                target is EnemyActor2D enemy && enemy.IsExposed ? 1 : 0;

            internal ObjectDamageRequest HitRequest(ObjectPlayerAttack attack, ObjectActor2D target)
            {
                int bonus = CurrentMove switch
                {
                    ObjectCombatMove.Counter => target is EnemyActor2D enemy ? enemy.CounterPower : 3,
                    ObjectCombatMove.Plunge => aerialPlunge ? 2 : 1,
                    ObjectCombatMove.Launcher or ObjectCombatMove.AirStrike => 1,
                    _ => LinkBonus
                };
                bool finish = CurrentMove == ObjectCombatMove.Counter || CurrentMove == ObjectCombatMove.Plunge ||
                    ComboIndex == 3;
                bool heavy = CurrentMove == ObjectCombatMove.Launcher || attack.pattern == ObjectPlayerAttackPattern.GrowingThrust ||
                    attack.pattern == ObjectPlayerAttackPattern.Melee && ComboIndex == 0;
                return new ObjectDamageRequest(attack.damage + bonus + ExposureBonus(target), actor.gameObject, actor.Body.position,
                    attack.targetInvulnerabilitySeconds, attack.knockback, ObjectDamageCause.Attack,
                    finish ? ObjectImpactKind.Finisher : heavy ? ObjectImpactKind.Heavy : ObjectImpactKind.Light, CurrentMove);
            }
        }
    }
}
