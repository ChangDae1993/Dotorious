using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    public sealed partial class EnemyActor2D
    {
        private const float FanSpread = .24f;
        private enum ShotTone { Ember, Venom, Thunder, Thorn }

        private ShotTone Ammunition => !campaignCombat ? ShotTone.Ember : Data.objectId switch
        {
            "Poison" => ShotTone.Venom,
            "Phalloid" => ShotTone.Thunder,
            "Sabel" => ShotTone.Thorn,
            _ => ShotTone.Ember
        };

        private static Color Tone(ShotTone kind) => kind switch
        {
            ShotTone.Venom => new Color(.82f, .29f, .97f),
            ShotTone.Thunder => new Color(1f, .74f, .11f),
            ShotTone.Thorn => new Color(.32f, .96f, .7f),
            _ => new Color(1f, .36f, .07f)
        };

        public sealed partial class TellMotor
        {
            private LineRenderer branches;

            private LineRenderer Branches(int points)
            {
                if (!branches)
                {
                    branches = Instantiate(stroke, actor.transform);
                    branches.name = "Ranged attack";
                    branches.useWorldSpace = true;
                    branches.transform.localScale = Vector3.one;
                }
                branches.sortingOrder = stroke.sortingOrder;
                branches.positionCount = points;
                branches.enabled = true;
                return branches;
            }

            private Vector3 ShotEnd(Vector3 origin, float slope, float length)
            {
                var heading = new Vector3(actor.IsFacingRight ? 1f : -1f, slope, 0f);
                var hit = brain.RaycastTerrain(origin, heading.normalized, length * heading.magnitude,
                    brain.Data.movement.groundMask);
                return origin + heading * (hit ? hit.distance / heading.magnitude : length);
            }

            private void DrawFan(Vector3 start, float phase)
            {
                float reach = brain.StrikeReach;
                var fan = Branches(3);
                fan.SetPosition(0, ShotEnd(start, brain.shotSlope + FanSpread, reach));
                fan.SetPosition(1, start);
                fan.SetPosition(2, ShotEnd(start, brain.shotSlope - FanSpread, reach));
                var color = Color.Lerp(Tone(brain.Ammunition), Color.white, phase * .62f);
                color.a = .32f + .39f * phase;
                fan.startColor = fan.endColor = color;
                fan.widthMultiplier = .32f + phase * .21f;
            }

            private void DrawBeam()
            {
                shown = false;
                stroke.enabled = false;
                Vector3 start = brain.beamOrigin;
                Vector3 end = brain.BeamEnd;
                float t = 1f - Mathf.Clamp01(brain.stateTimer / Mathf.Max(.01f, brain.chargeTime));
                float fade = 1f - Mathf.SmoothStep(0f, 1f, t);
                bool crossed = brain.Data.objectId == "Ratatoskr";
                int steps = crossed ? 1 : 18;
                ShowLine(steps + 1);
                var echo = Branches(steps + 1);
                for (int i = 0; i <= steps; ++i)
                {
                    float u = i / (float)steps;
                    var point = Vector3.Lerp(start, end, u);
                    float spread = crossed ? (.5f - u) * (.25f + t) :
                        Mathf.Sin(u * Mathf.PI) * Mathf.Sin(i * 14.7f + t * 11f) * .13f;
                    lane.SetPosition(i, point + Vector3.up * spread);
                    echo.SetPosition(i, point - Vector3.up * spread);
                }
                lane.widthMultiplier = 1.2f + fade * 1.1f;
                lane.startColor = lane.endColor = new Color(1f, .97f, .81f, fade);
                echo.widthMultiplier = crossed ? lane.widthMultiplier : 3f;
                echo.startColor = echo.endColor = new Color(1f, crossed ? .46f : .75f, .12f, fade * .91f);
            }

            private void DrawLanding()
            {
                shown = true;
                stroke.enabled = false;
                ShowLine(8);
                float phase = brain.TelegraphProgress;
                var center = (brain.landingStart + brain.landingEnd) * .5f;
                var tip = center + Vector3.up * (.07f + .72f * (1f - phase));
                lane.SetPosition(0, brain.landingStart);
                lane.SetPosition(1, brain.landingEnd);
                lane.SetPosition(2, center);
                lane.SetPosition(3, center + Vector3.up * .96f);
                lane.SetPosition(4, tip);
                lane.SetPosition(5, tip + new Vector3(-.16f, .18f, 0f));
                lane.SetPosition(6, tip);
                lane.SetPosition(7, tip + new Vector3(.16f, .18f, 0f));
                lane.startColor = new Color(1f, .34f, .14f, .67f);
                lane.endColor = Color.Lerp(ready, imminent, phase * phase);
                lane.widthMultiplier = .68f + .58f * phase;
            }

            private void DrawSweep()
            {
                bool dive = brain.activeAttackPattern == ObjectAttackPattern.LeapStrike;
                if (dive && actor.Body.linearVelocity.y > 0f) { Hide(); return; }
                bool slam = brain.activeAttackPattern == ObjectAttackPattern.HeavySmash;
                bool dash = brain.activeAttackPattern == ObjectAttackPattern.Charge;
                bool reverse = brain.activeAttackPattern == ObjectAttackPattern.RapidCombo && brain.strikesLeft == 1;
                float time = 1f - Mathf.Clamp01(brain.stateTimer / Mathf.Max(.01f, brain.chargeTime));
                float fade = 1f - Mathf.SmoothStep(0f, 1f, time);
                if (dive) fade = Mathf.Clamp01(2f * (1f - time));
                var bounds = actor.BodyCollider.bounds;
                Vector3 center = bounds.center;
                float reach = brain.StrikeReach;
                float side = brain.IsFacingRight ? 1f : -1f;
                var wall = brain.RaycastTerrain(center, Vector2.right * side, reach, brain.Data.movement.groundMask);
                if (wall) reach = wall.distance;
                if (reach < .18f) { Hide(); return; }
                shown = false;
                stroke.enabled = false;
                ShowLine(13);
                for (int i = 0; i <= 12; ++i)
                {
                    float u = i / 12f;
                    float outward = .12f + .88f * Mathf.Sin(u * Mathf.PI * .5f);
                    float y = slam || dive ? Mathf.Lerp(.72f, -.83f, u * u) :
                        dash ? (.5f - u) * 1.15f : (reverse ? -1f : 1f) * (u - .53f);
                    float x = dash ? .52f + Mathf.Sin(u * Mathf.PI) * .48f : outward;
                    lane.SetPosition(i, center + new Vector3(side * reach * x, y * bounds.extents.y, 0f));
                }
                lane.startColor = new Color(1f, .24f, .06f, fade * .38f);
                lane.endColor = new Color(1f, .97f, .71f, fade);
                lane.widthMultiplier = (.75f + .62f * fade) * (dash ? .7f : 1f);
            }

            private void DrawCounterBreak(Bounds bounds)
            {
                float t = 1f - brain.counterRecoil / RecoilSeconds;
                if (t >= .88f) return;
                var ring = Branches(23);
                // Keep the shock wave behind both faces. The hit spark and the
                // player's counter slash are already drawn in the foreground.
                if (actor.SpriteRenderer) ring.sortingOrder = actor.SpriteRenderer.sortingOrder - 1;
                var center = bounds.center + Vector3.right * (brain.recoilSide * bounds.extents.x * .36f);
                float radius = .62f + .93f * Mathf.Sqrt(t);
                for (int i = 0; i < ring.positionCount; ++i)
                {
                    float angle = Mathf.Lerp(-2.45f, 2.45f, i / 22f);
                    float edge = radius + (i % 4 == 1 ? .095f * (1f - t) : 0f);
                    ring.SetPosition(i, center + new Vector3(brain.recoilSide * Mathf.Cos(angle) * edge,
                        Mathf.Sin(angle) * edge, 0f));
                }
                ring.widthMultiplier = .9f * (1f - t);
                ring.startColor = new Color(.23f, 1f, .87f, 1f - t);
                ring.endColor = new Color(1f, 1f, .91f, 1f - t);
            }
        }


        // Warnings, visible attacks and hit tests all use the same ground samples.
        // The marks belong to this enemy, so stun, death and room exits cancel them.
        private sealed class BossField
        {
            private const float BladeRadius = .39f;
            private const float ImpactSeconds = .17f;
            private readonly EnemyActor2D owner;
            private readonly Mark[] marks = new Mark[3];
            private Hazard hazard;
            private int count;
            private float radius, height, distanceTime, lastSample;
            private Vector2 muzzle, floor;
            private float face;
            private Color tint;
            private bool Rolling => hazard is Hazard.Saw or Hazard.ReturningSaw or Hazard.Tremor or Hazard.TwinGears;

            public float WarningSeconds { get; private set; }
            public float ActiveSeconds { get; private set; }

            private Vector2? arena;
            public BossField(EnemyActor2D enemy) => owner = enemy;

            public void Arm(Hazard move, ObjectActor2D hero)
            {
                Hide();
                hazard = move;
                count = 0;
                lastSample = 0f;
                var bounds = owner.BodyCollider.bounds;
                face = owner.IsFacingRight ? 1 : -1;
                floor = new Vector2(bounds.center.x, bounds.min.y);
                muzzle = (Vector2)bounds.center + Vector2.right * (bounds.extents.x * .7f * face);
                float x = hero.Body.position.x;
                // The boss's movement limits include room for its cloak and weapon.
                // The hero can stand closer to the wall than that. Aim at the floor
                // under the hero, without allowing a mark beyond the playable room.
                arena = (hero as PlayerActor2D)?.TravelBounds ?? owner.TravelBounds;
                if (arena is Vector2 limits) x = Mathf.Clamp(x, limits.x, limits.y);
                tint = move switch
                {
                    Hazard.Feathers => new Color(.72f, .49f, 1f),
                    Hazard.Storm => new Color(1f, .82f, .15f),
                    Hazard.Spore => new Color(.86f, .38f, 1f),
                    Hazard.Vines => new Color(.96f, .63f, .32f),
                    Hazard.Crosscut => new Color(.28f, 1f, .75f),
                    Hazard.Spears => new Color(.98f, .72f, .32f),
                    Hazard.TwinGears => new Color(1f, .32f, .22f),
                    _ => new Color(1f, .5f, .12f)
                };
                radius = .67f;
                height = 1.45f;
                WarningSeconds = .76f;
                ActiveSeconds = 0f;
                switch (move)
                {
                    case Hazard.Saw:
                    case Hazard.ReturningSaw:
                        WarningSeconds = move == Hazard.Saw ? .68f : .61f;
                        distanceTime = move == Hazard.Saw ? .94f : .8f;
                        ActiveSeconds = distanceTime * (move == Hazard.Saw ? 1f : 2f);
                        Roll(floor, face, Mathf.Clamp(Mathf.Abs(x - floor.x) + 1.8f, 4.65f, 6.6f));
                        break;
                    case Hazard.Tremor:
                        distanceTime = ActiveSeconds = .92f;
                        Roll(floor, -1f, 6.45f);
                        Roll(floor, 1f, 6.45f);
                        break;
                    case Hazard.TwinGears:
                        WarningSeconds = .88f;
                        distanceTime = ActiveSeconds = .79f;
                        if (Ground(x, out var pivot))
                        {
                            // Leave the cross-up behind the caster clear. The near
                            // gear starts at its feet if the fight is at close range.
                            Roll(pivot, -face, Mathf.Min(3.3f, Mathf.Abs(x - floor.x) - .42f), true);
                            Roll(pivot, face, 3.3f, true);
                        }
                        break;
                    case Hazard.Furnace:
                        WarningSeconds = .8f;
                        height = 1.15f;
                        MarkAt(x);
                        MarkAt(x - face * 2.75f, .22f);
                        break;
                    case Hazard.Cluster:
                        // The rifleman brackets the target. The bomber walks the
                        // detonation along the floor. The fortress fires a salvo.
                        if (owner.Data.objectId == "Tan")
                        {
                            MarkAt(x - face * 2.65f);
                            MarkAt(x, .2f);
                            MarkAt(x + face * 2.65f, .4f);
                        }
                        else
                        {
                            MarkAt(x);
                            MarkAt(x + face * 2.7f);
                            if (owner.Data.objectId == "Ratatoskr") MarkAt(x - face * 2.7f);
                        }
                        break;
                    case Hazard.Grenade:
                        radius = .96f;
                        MarkAt(x);
                        break;
                    case Hazard.Feathers:
                    case Hazard.Spears:
                        radius = move == Hazard.Feathers ? .48f : .53f;
                        height = 2.6f;
                        MarkAt(x);
                        MarkAt(x - face * 2.2f, move == Hazard.Feathers ? .12f : 0f);
                        MarkAt(x + face * 2.2f, move == Hazard.Feathers ? .24f : 0f);
                        break;
                    case Hazard.Vines:
                        height = 1.05f;
                        radius = .82f;
                        MarkAt(x);
                        MarkAt(x + face * 3f, .32f);
                        break;
                    case Hazard.Storm:
                        radius = .56f;
                        height = 3.8f;
                        WarningSeconds = .84f;
                        MarkAt(x);
                        MarkAt(x - 2.5f, .26f);
                        MarkAt(x + 2.5f, .26f);
                        break;
                    case Hazard.Crosscut:
                        radius = 1.02f;
                        height = 2.05f;
                        MarkAt(x);
                        break;
                    case Hazard.Spore:
                        radius = .83f;
                        height = .88f;
                        MarkAt(x);
                        MarkAt(x - face * 2.9f, .36f);
                        break;
                }
                // Missing ground is a miss, never an invisible fallback attack.
                ActiveSeconds = Mathf.Max(.24f, ActiveSeconds);
            }

            private bool Ground(float x, out Vector2 point)
            {
                point = default;
                if (arena is Vector2 bounds && (x < bounds.x || x > bounds.y)) return false;
                var hit = owner.RaycastTerrain(new Vector2(x, floor.y + 1.05f), Vector2.down,
                    2.4f, owner.Data.movement.groundMask);
                if (!hit || hit.normal.y < .6f) return false;
                Vector2 toPoint = hit.point + Vector2.up * .34f - muzzle;
                if (owner.RaycastTerrain(muzzle, toPoint.normalized, toPoint.magnitude, owner.Data.movement.groundMask)) return false;
                point = hit.point + Vector2.up * .035f;
                return true;
            }

            private void MarkAt(float x, float delay = 0f)
            {
                if (!Ground(x, out var center)) return;
                Add(center, center, delay);
                ActiveSeconds = Mathf.Max(ActiveSeconds, delay + ImpactSeconds + .14f);
            }

            private void Roll(Vector2 start, float direction, float span, bool inward = false)
            {
                // Ground waves end at ledges and low obstacles, even when the
                // character's line of sight passes over the obstacle.
                if (span < .4f) return;
                var wall = owner.RaycastTerrain(start + Vector2.up * BladeRadius, Vector2.right * direction,
                    span + BladeRadius, owner.Data.movement.groundMask);
                if (wall) span = Mathf.Max(0f, wall.distance - BladeRadius);
                Vector2 end = start;
                int samples = Mathf.CeilToInt(span / .22f);
                for (int i = 1; i <= samples; i++)
                {
                    if (!Ground(start.x + direction * (span * i / samples), out var next) ||
                        Mathf.Abs(next.y - start.y) > .15f) break;
                    end = next;
                }
                if (Mathf.Abs(end.x - start.x) < .4f) return;
                start += Vector2.up * BladeRadius;
                end += Vector2.up * BladeRadius;
                if (inward) Add(end, start);
                else Add(start, end);
            }

            private void Add(Vector2 start, Vector2 end, float delay = 0f)
            {
                var mark = marks[count] ??= new Mark(owner);
                mark.start = start;
                mark.end = end;
                mark.delay = delay;
                ++count;
            }

            private Vector2 Center(Mark mark, float elapsed)
            {
                float t = Mathf.Clamp01(elapsed / distanceTime);
                if (hazard == Hazard.ReturningSaw && elapsed > distanceTime)
                    t = Mathf.Clamp01(2f - elapsed / distanceTime);
                return Vector2.Lerp(mark.start, mark.end, t);
            }

            public bool TryContact(ObjectActor2D victim, float elapsed)
            {
                if (!victim || !victim.BodyCollider || !victim.Body.simulated) return false;
                float previous = lastSample;
                lastSample = elapsed;
                var bounds = victim.BodyCollider.bounds;
                for (int i = 0; i < count; ++i)
                {
                    var mark = marks[i];
                    Vector2 source = mark.start;
                    if (Rolling)
                    {
                        // Sweep between displayed poses so a slow frame cannot tunnel.
                        Vector2 from = Center(mark, previous), to = Center(mark, elapsed);
                        source = Vector2.Lerp(from, to, Mathf.InverseLerp(from.x, to.x, bounds.center.x));
                        if ((victim.BodyCollider.ClosestPoint(source) - source).sqrMagnitude > BladeRadius * BladeRadius) continue;
                    }
                    else
                    {
                        if (elapsed < mark.delay || previous > mark.delay + ImpactSeconds) continue;
                        if (bounds.min.x > source.x + radius || bounds.max.x < source.x - radius ||
                            bounds.min.y > source.y + height || bounds.max.y < source.y) continue;
                    }
                    if (!owner.ClearLineTo(victim)) return false;
                    var p = owner.activeSettings;
                    int damage = Mathf.Max(owner.Data.core.attackPower, p.damage);
                    victim.TryReceiveDamage(new ObjectDamageRequest(damage, owner.gameObject, source,
                        p.targetInvulnerabilitySeconds, p.knockback, ObjectDamageCause.Attack, ObjectImpactKind.Heavy));
                    // Rolling through a blade or a staggered salvo is one successful
                    // dodge, even if another part would overlap later in the action.
                    return true;
                }
                return false;
            }

            private sealed class Mark
            {
                public Vector2 start, end;
                public float delay;
                public readonly LineRenderer ground;
                public readonly SpriteRenderer icon, burst;

                public Mark(EnemyActor2D owner)
                {
                    if (owner.tellPrefab)
                    {
                        ground = Instantiate(owner.tellPrefab, owner.transform).GetComponent<LineRenderer>();
                        ground.gameObject.name = "Attack boundary";
                        ground.useWorldSpace = true;
                        ground.enabled = false;
                    }
                    icon = Sprite("Attack", 17);
                    burst = Sprite("Impact", 19);

                    SpriteRenderer Sprite(string label, int order)
                    {
                        var image = new GameObject(label).AddComponent<SpriteRenderer>();
                        image.transform.SetParent(owner.transform, false);
                        image.sortingOrder = order;
                        image.enabled = false;
                        return image;
                    }
                }

                public void Hide()
                {
                    if (ground) ground.enabled = false;
                    if (icon) icon.enabled = false;
                    if (burst) burst.enabled = false;
                }
            }

            public void Hide()
            {
                for (int i = 0; i < count; ++i) marks[i].Hide();
            }

            public void Draw()
            {
                if (!owner.UsingField || !owner.BrainEnabled || owner.IsDead)
                {
                    Hide();
                    return;
                }
                float elapsed = owner.Winding ? -owner.stateTimer : ActiveSeconds - owner.stateTimer;
                for (int i = 0; i < count; ++i)
                {
                    var mark = marks[i];
                    float t = elapsed - mark.delay;
                    float progress = Mathf.Clamp01(1f + t / (WarningSeconds + mark.delay));
                    if (Rolling) DrawWave(mark, t, progress);
                    else if (t < 0f) DrawWarning(mark, progress, i);
                    else if (t < ImpactSeconds + .14f) DrawImpact(mark, t, i);
                    else mark.Hide();
                }
            }

            private void DrawWave(Mark mark, float time, float progress)
            {
                var center = Center(mark, time);
                float side = Mathf.Sign(mark.end.x - mark.start.x);
                bool returning = hazard == Hazard.ReturningSaw;
                float turn = returning && time > distanceTime ? -side : side;
                if (time < 0f)
                {
                    Vector2 from = mark.start - Vector2.up * .28f, to = mark.end - Vector2.up * .28f;
                    var line = mark.ground;
                    if (line)
                    {
                        line.enabled = true;
                        line.positionCount = returning ? 14 : 7;
                        line.widthMultiplier = .49f + progress * .42f;
                        line.startColor = tint;
                        line.endColor = Color.Lerp(tint, Color.white, progress * progress);
                        void Arrow(int n, Vector2 start, Vector2 tip, float sign)
                        {
                            // A moving chevron in each lane stays visible even when
                            // the axle and the player obscure both ends of the path.
                            Vector2 head = Vector2.Lerp(start, tip, .3f + progress * .41f);
                            float arrowSize = Mathf.Min(.21f, Mathf.Abs(tip.x - start.x) * .14f);
                            line.SetPosition(n, start);
                            line.SetPosition(n + 1, head);
                            line.SetPosition(n + 2, head + new Vector2(-sign * arrowSize, .105f));
                            line.SetPosition(n + 3, head);
                            line.SetPosition(n + 4, head + new Vector2(-sign * arrowSize, -.105f));
                            line.SetPosition(n + 5, head);
                            line.SetPosition(n + 6, tip);
                        }
                        Arrow(0, from, to, side);
                        if (returning) Arrow(7, to + Vector2.up * .23f, from + Vector2.up * .23f, -side);
                    }
                }
                else if (mark.ground) mark.ground.enabled = false;
                float wind = .62f + .38f * progress;
                float spin = -side * (progress * progress * 290f + Vector2.Distance(center, mark.start) * 162f);
                if (hazard == Hazard.Tremor)
                {
                    Show(mark.icon, Shape.Shard, center, time < 0f ? .48f * wind : .85f, .94f * wind, -turn * 17f);
                    Show(mark.burst, Shape.Shard, center - new Vector2(turn * .38f, .13f), .55f, .62f, -turn * 23f);
                }
                else
                {
                    var wheel = hazard == Hazard.TwinGears ? Shape.Gear : Shape.Saw;
                    Show(mark.icon, wheel, center, BladeRadius * 2.21f * wind, BladeRadius * 2.21f * wind, spin);
                    Show(mark.burst, Shape.Sparks, center - new Vector2(turn * .13f, .28f),
                        -turn * .86f, .34f + .15f * Mathf.Sin(62f * time), 0f, progress);
                }
            }

            private void DrawWarning(Mark mark, float t, int index)
            {
                DrawRing(mark, t, 1f);
                var spot = mark.start;
                var orb = mark.icon;
                mark.burst.enabled = false;
                float fall = t * t * t;
                switch (hazard)
                {
                    case Hazard.Grenade:
                    case Hazard.Cluster:
                    case Hazard.Spore:
                        var pos = Vector2.Lerp(muzzle, spot + Vector2.up * .24f, t) + Vector2.up * (5.6f * t * (1f - t));
                        bool spore = hazard == Hazard.Spore;
                        Show(orb, spore ? Shape.Spore : Shape.Bomb, pos, .66f, .66f, -face * (spore ? 140f : 315f) * t);
                        break;
                    case Hazard.Feathers:
                    case Hazard.Spears:
                        float lean = hazard == Hazard.Feathers ? .28f * (index == 1 ? -1 : index == 2 ? 1 : 0) : -.12f * face;
                        var drop = spot + new Vector2(lean * (1f - fall), .43f + 2.12f * (1f - fall));
                        Show(orb, hazard == Hazard.Feathers ? Shape.Feather : Shape.Spear, drop, .47f, 1.03f,
                            -lean * 30f, .65f + .35f * t);
                        break;
                    case Hazard.Storm:
                        Show(orb, Shape.Lightning, spot + Vector2.up * height * (1f - t * .5f), .45f, t * height, 0, .32f + .3f * t);
                        break;
                    case Hazard.Crosscut:
                        float dx = 1.62f - fall * 1.32f;
                        DrawApparition(orb, spot, -dx, t);
                        DrawApparition(mark.burst, spot, dx, t);
                        break;
                    default:
                        Show(orb, hazard == Hazard.Vines ? Shape.Vine : Shape.Flame,
                            spot + Vector2.up * (.1f + fall * .18f), radius * 1.25f, .24f + fall * .29f, 0f, .35f + t * .5f);
                        break;
                }
            }

            private void DrawApparition(SpriteRenderer image, Vector2 spot, float offset, float progress)
            {
                var art = owner.SpriteRenderer;
                if (!art || !art.sprite) return;
                float scale = 1.72f / Mathf.Max(.01f, art.sprite.bounds.size.y);
                image.sprite = art.sprite;
                image.enabled = true;
                image.flipX = offset < 0f;
                image.color = new Color(.24f, 1f, .81f, .15f + .58f * progress);
                image.transform.localScale = Vector3.one * scale;
                image.transform.SetPositionAndRotation(spot + new Vector2(offset,
                    .16f - art.sprite.bounds.min.y * scale), Quaternion.identity);
            }

            private void DrawRing(Mark mark, float progress, float fade)
            {
                var ring = mark.ground;
                if (!ring) return;
                ring.enabled = true;
                const int steps = 28;
                ring.positionCount = steps + 1;
                ring.widthMultiplier = .6f + .32f * progress;
                Color warning = Color.Lerp(tint, Color.white, progress * progress * .8f);
                warning.a = fade;
                ring.startColor = warning;
                ring.endColor = new Color(tint.r, tint.g, tint.b, fade * .87f);
                for (int i = 0; i <= steps; ++i)
                {
                    float a = i * (2f * Mathf.PI / steps);
                    ring.SetPosition(i, mark.start + new Vector2(Mathf.Cos(a) * radius, .045f + Mathf.Sin(a) * .096f));
                }
            }

            private void DrawImpact(Mark mark, float time, int index)
            {
                float fade = 1f - Mathf.InverseLerp(ImpactSeconds * .7f, ImpactSeconds + .14f, time);
                float pulse = 1f + .12f * Mathf.Sin(35f * time + index);
                var center = mark.start + Vector2.up * (height * .48f);
                float w = radius * 2.17f;
                DrawRing(mark, 1f, fade);
                switch (hazard)
                {
                    case Hazard.Crosscut:
                        Show(mark.icon, Shape.Cut, center, .86f, 3.1f, 44f, fade);
                        Show(mark.burst, Shape.Cut, center, .86f, 3.1f, -44f, fade);
                        break;
                    case Hazard.Storm:
                        Show(mark.icon, Shape.Lightning, center, w, height, 0f, fade);
                        Show(mark.burst, Shape.Lightning, center, -w * .65f, height, 0f, fade * pulse * .68f);
                        break;
                    case Hazard.Feathers:
                    case Hazard.Spears:
                        var shape = hazard == Hazard.Feathers ? Shape.Feather : Shape.Spear;
                        Show(mark.icon, shape, center, w * .63f, height, 0f, fade);
                        Show(mark.burst, shape, center + Vector2.right * .14f, w * .4f, height, -9f, fade * .58f);
                        break;
                    case Hazard.Spore:
                        Show(mark.icon, Shape.Spore, center, w * .8f, height * pulse, 0f, fade);
                        Show(mark.burst, Shape.Spore, center + new Vector2(.3f, .07f), w * .65f, height * .8f, -50f, fade * .76f);
                        break;
                    default:
                        var effect = hazard == Hazard.Vines ? Shape.Vine : Shape.Flame;
                        Show(mark.icon, effect, center, w, height * 1.14f, 0f, fade);
                        Show(mark.burst, effect, center, -w * .77f, height * pulse, 0f, fade * .64f);
                        break;
                }
            }

            private static void Show(SpriteRenderer image, Shape shape, Vector2 position, float width,
                float height, float angle, float alpha = 1f)
            {
                image.enabled = alpha > .01f;
                if (!image.enabled) return;
                image.sprite = GetSprite(shape);
                image.flipX = false;
                image.color = new Color(1f, 1f, 1f, alpha);
                image.transform.SetPositionAndRotation(position, Quaternion.Euler(0, 0, angle));
                image.transform.localScale = new Vector3(width, height, 1f);
            }

            // Small shared sprites keep the effect in the same plane and sorting
            // layer as the actors. The palette is fixed, with no random frame jitter.
            private enum Shape { Saw, Gear, Sparks, Bomb, Flame, Spore, Lightning, Feather, Spear, Vine, Shard, Cut }
            private static readonly Sprite[] sprites = new Sprite[(int)Shape.Cut + 1];

            private static Sprite GetSprite(Shape shape)
            {
                int id = (int)shape;
                if (sprites[id]) return sprites[id];
                const int size = 96;
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; ++y)
                    for (int x = 0; x < size; ++x)
                        pixels[y * size + x] = Paint(shape, (x + .5f) * (2f / size) - 1f, (y + .5f) * (2f / size) - 1f);
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "Boss " + shape, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                    size, 0, SpriteMeshType.FullRect);
                sprite.hideFlags = HideFlags.HideAndDontSave;
                sprite.name = texture.name;
                return sprites[id] = sprite;
            }

            private static Color Paint(Shape shape, float x, float y)
            {
                float r = Mathf.Sqrt(x * x + y * y);
                float u = (y + 1f) * .5f;
                float ax = Mathf.Abs(x);
                Color ink = new Color(.18f, .075f, .09f);
                Color bronze = new Color(.75f, .36f, .12f);
                Color ember = new Color(1f, .33f, .05f);
                Color gold = new Color(1f, .75f, .28f);
                Color white = new Color(1f, .97f, .82f);
                switch (shape)
                {
                    case Shape.Gear:
                        float theta = Mathf.Atan2(y, x);
                        float tooth = Mathf.Abs(Mathf.Repeat(theta * 10f / (2f * Mathf.PI), 1f) - .5f);
                        float rim = tooth < .25f ? .96f : .75f;
                        if (r > rim) return Color.clear;
                        if (r > rim - .055f || r > .75f && tooth > .19f || r > .49f && r < .55f)
                            return ink;
                        if (r > rim - .12f || r > .57f && r < .64f) return gold;
                        if (r > .49f) return Color.Lerp(bronze, gold, .34f * (y + 1f));
                        if (r > .24f) return Mathf.Cos(theta * 5f) < .06f ? Color.clear : ink;
                        return r > .17f ? bronze : Color.Lerp(white, ember, r * 5f);
                    case Shape.Saw:
                        float a = Mathf.Atan2(y, x);
                        float edge = .75f + .23f * Mathf.Repeat(a * 13f / (2f * Mathf.PI), 1f);
                        if (r > edge) return Color.clear;
                        if (r > edge - .052f || r < .66f && r > .57f || r < .32f && r > .25f) return ink;
                        if (r > edge - .125f) return white;
                        if (r > .66f) return Color.Lerp(bronze, white, .46f + .43f * Mathf.Sin(2f * a));
                        if (r > .49f) return gold;
                        if (r > .35f && Mathf.Cos(7f * a) > .6f) return ink;
                        if (r > .25f) return Color.Lerp(new Color(.39f, .15f, .12f), bronze, .5f + y);
                        return Color.Lerp(white, ember, r * 4.2f);
                    case Shape.Sparks:
                        float ray = Mathf.Sin(Mathf.Atan2(y + .38f, x + .88f) * 37f);
                        return y > -.45f && x > -.72f && ray > .72f + (.2f * x) ?
                            Color.Lerp(white, gold, x + .4f) : Color.clear;
                    case Shape.Spore:
                    case Shape.Bomb:
                        bool bomb = shape == Shape.Bomb;
                        if (bomb && y > .48f)
                        {
                            float spark = Mathf.Abs(x - .13f) + Mathf.Abs(y - .84f);
                            if (spark < .114f) return white;
                            if (spark < .34f)
                            {
                                float spikes = Mathf.Cos(6f * Mathf.Atan2(y - .84f, x - .13f));
                                if (spark < .2f + spikes * .123f) return gold;
                            }
                            if (y < .64f && ax < .215f)
                                return ax > .17f || y > .6f ? ink : x < 0 ? gold : bronze;
                            if (Mathf.Abs(x - .14f * Mathf.Sin(y * 10f)) < .063f) return ember;
                        }
                        float ball = Mathf.Sqrt(x * x + (y + .13f) * (y + .13f));
                        if (ball > .75f) return Color.clear;
                        if (ball > .68f) return bomb ? ink : new Color(.29f, .075f, .39f);
                        float light = 1f - Mathf.Sqrt((x + .25f) * (x + .25f) + (y - .15f) * (y - .15f));
                        if (bomb)
                        {
                            // Rivets and a curved brass hoop rotate with the fuse.
                            float band = y - .24f * x + .21f - .23f * x * x;
                            if (Mathf.Abs(band) < .155f)
                            {
                                float stud = Mathf.Abs(Mathf.Repeat(x * 2.65f + .5f, 1f) - .5f);
                                if (stud + Mathf.Abs(band) * 2f < .17f) return white;
                                if (Mathf.Abs(band) > .11f) return ink;
                                return Color.Lerp(bronze, gold, light + band * 3f);
                            }
                            if (light > .86f) return white;
                            if (ball > .62f && x - y < .1f) return gold;
                            return Color.Lerp(new Color(.12f,.08f,.13f), new Color(.64f,.63f,.7f), light * light);
                        }
                        float spot = Mathf.Sin(16f * x + y * 4f) * Mathf.Cos(14f * y + x * x * 9f);
                        if (spot > .67f) return gold;
                        if (spot > .42f) return new Color(.51f, .14f, .53f);
                        return Color.Lerp(new Color(.47f,.12f,.79f), white, light);
                    case Shape.Lightning:
                        float zig = Mathf.PingPong(u * 8.4f, 1f) - .5f;
                        float bolt = Mathf.Abs(x - zig * .7f - .08f * Mathf.Sin(31f * y));
                        if (bolt < .084f) return Color.white;
                        return new Color(1f, .62f, .07f, Mathf.Clamp01(1.29f - bolt * 3.6f));
                    case Shape.Cut:
                        float d = ax / Mathf.Max(.01f, 1f - y * y);
                        if (d < .18f) return white;
                        return new Color(.17f, 1f, .73f, Mathf.Clamp01(1f - d));
                    case Shape.Feather:
                        // A curved quill with split vanes, visibly distinct
                        // from Skara's straight, tasselled spearheads.
                        float spine = .4f * u - .34f * Mathf.Sin(u * Mathf.PI);
                        float feather = Mathf.Abs(x - spine);
                        float quill = .022f + .049f * u;
                        if (feather < quill) return white;
                        if (u > .88f) return feather < quill + .044f ? ink : Color.clear;
                        float barb = Mathf.Repeat(13f * u + 1.57f * feather + (x < spine ? .3f : 0f), 1f);
                        float width = Mathf.Sin(Mathf.PI * u / .88f) * (x < spine ? .62f : .82f);
                        float edgeGap = width - feather - .34f * Mathf.Pow(barb, 7f);
                        if (edgeGap < 0f) return Color.clear;
                        if (edgeGap < .061f) return new Color(.12f, .055f, .22f);
                        if (edgeGap < .14f) return new Color(.92f,.75f,1f);
                        float sheen = .42f * u + .43f * barb + .15f * Mathf.Sin(8f * x);
                        return Color.Lerp(new Color(.18f,.09f,.34f), new Color(.83f,.57f,1f), sheen);
                    case Shape.Spear:
                        if (u < .43f)
                        {
                            float span = u < .31f ? u * 2.02f : .63f - (u - .31f) * 4.2f;
                            if (ax > span) return Color.clear;
                            if (ax > span - .068f) return ink;
                            if (ax < .045f || ax > span - .14f) return white;
                            return x > 0 ? Color.Lerp(gold, white, u) : Color.Lerp(bronze, gold, ax);
                        }
                        if (u < .51f && ax < .235f) return ax > .18f || u < .45f ? ink : gold;
                        if (ax < .132f) return x > .04f && x < .095f ? bronze : ink;
                        if (u < .81f && x > 0f && Mathf.Abs(x - 2f * (u - .44f)) < .55f * (.84f - u))
                            return x < .25f ? gold : new Color(.94f, .18f, .07f);
                        return Color.clear;
                    case Shape.Vine:
                        float root = ax - .44f - .21f * Mathf.Sin(10f * u + (x > 0f ? .62f : 0f));
                        float stem = .22f - .19f * u;
                        float thorn = Mathf.Repeat(u * 3.8f, 1f);
                        float spike = .32f * (1f - Mathf.Abs(thorn - .78f) * 4.65f);
                        if (root > stem && root < stem + spike)
                            return root > stem + spike - .04f ? ink : gold;
                        if (Mathf.Abs(root) > stem) return Color.clear;
                        if (Mathf.Abs(root) > stem * .78f) return ink;
                        float bark = .34f - .44f * root / stem + .2f * Mathf.Sin(y * 16f + root * 58f);
                        return Color.Lerp(new Color(.37f,.11f,.09f), new Color(1f,.72f,.36f), bark);
                    case Shape.Shard:
                        float ridge = x - .26f * u + .066f * Mathf.Sin(u * 8f);
                        float face = Mathf.Min(.81f - .37f * u, (1f - u) * 1.85f) - Mathf.Abs(ridge);
                        face += .04f * Mathf.Sin(u * 41f) + .023f * Mathf.Sin(28f * x);
                        if (face < 0f)
                        {
                            float chip = Mathf.Abs(x + .64f) + Mathf.Abs(y - .64f);
                            if (chip < .14f) return x < -.64f ? gold : bronze;
                            return Color.clear;
                        }
                        if (face < .061f || y < -.88f) return ink;
                        if (face < .13f && ridge < 0f) return gold;
                        float vein = Mathf.Abs(ridge + .11f * Mathf.PingPong(8f * u, 1f) - .3f * u);
                        if (vein < .026f) return white;
                        if (vein < .091f) return ember;
                        if (u - ridge * .42f > .66f) return Color.Lerp(bronze, gold, u * .8f);
                        if (ridge > .12f) return Color.Lerp(ink, new Color(.43f,.21f,.12f), u);
                        return Color.Lerp(new Color(.38f,.16f,.12f), bronze, .53f - ridge);
                    default:
                        float flame = 1f - Mathf.Abs(x + .06f * Mathf.Sin(13f * u))
                            - u * (1.54f - .42f * Mathf.Cos(12f * x + .38f * Mathf.Sin(14f * u)));
                        if (flame < -.12f) return Color.clear;
                        var color = Color.Lerp(ember, white, flame * 1.65f);
                        color.a = Mathf.Clamp01(.5f + flame * 5f);
                        return color;
                }
            }
        }
    }
}
