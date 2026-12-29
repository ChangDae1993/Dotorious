using System.Collections.Generic;
using JYW.Game.ObjectMaker;
using UnityEngine;

namespace Dotorious.Campaign
{
    // EventSO still owns the village roots and the interaction windows. Only their
    // painted children move here. A departing sprite has no trigger or dialogue.
    internal sealed class CampaignNpcPresentation
    {
        private sealed class Figure
        {
            public SpriteRenderer Art;
            private readonly SpriteRenderer[] layers;
            private readonly Color[] colors;
            private readonly Vector3 rest, size;
            private readonly float sole;
            private float age, distance, lastX;
            public Vector2 Foot { get; private set; }
            public bool Shown => age > 0;
            public bool Talking;
            public bool Still;

            public Figure(SpriteRenderer art)
            {
                Art = art;
                rest = art.transform.localPosition;
                size = art.transform.localScale;
                sole = art.sprite.bounds.min.y;
                Foot = Anchor;
                lastX = Foot.x;
                layers = art.GetComponentsInChildren<SpriteRenderer>(true);
                colors = new Color[layers.Length];
                for (int i = 0; i < layers.Length; i++) colors[i] = layers[i].color;
                Tint(0);
            }

            private Vector2 Anchor => Art.transform.parent.TransformPoint(rest + Vector3.up * (sole * size.y));

            private void Tint(float opacity, float glow = 1, float shadow = 1)
            {
                for (int i = 0; i < layers.Length; i++)
                {
                    if (!layers[i]) continue;
                    var color = colors[i];
                    color.a *= opacity;
                    if (layers[i] != Art) color.a *= color.r > .5f ? glow : shadow;
                    layers[i].color = color;
                }
            }

            public void Restore()
            {
                if (!Art) return;
                Art.transform.localPosition = rest;
                Art.transform.localScale = size;
                Tint(1);
            }

            // Clone the sprite and its two lighting layers, never the event root.
            // The original can now be disabled on its exact authored frame.
            public void CarryOver(Transform parent)
            {
                var copy = Object.Instantiate(Art, parent, true);
                copy.name = Art.name + " · departure";
                Art = copy;
                var next = copy.GetComponentsInChildren<SpriteRenderer>(true);
                for (int i = 0; i < layers.Length; i++) layers[i] = next[i];
            }

            public void StartWalking() => age = 0;

            // Squash and recovery pivot at the painted soles, including the shadow.
            public void Pose(Vector2 foot, float scale, float strength)
            {
                float dx = Mathf.Abs(foot.x - lastX);
                lastX = foot.x;
                distance += dx;
                float stride = Mathf.Sin(distance * 7.2f);
                float breath = Mathf.Sin(Time.time * 3.4f) * .009f;
                float height = scale * (1 + Mathf.Lerp(breath, stride * .027f, strength));
                var tr = Art.transform;
                tr.localScale = new Vector3(scale, height, size.z);
                tr.position = new Vector3(foot.x, foot.y - sole * height, tr.position.z);
                Foot = foot;
            }

            public void Arrive(float seconds, float approach, bool walking)
            {
                age += Time.deltaTime;
                float t = Mathf.SmoothStep(0, 1, age / seconds);
                Vector2 aim = Anchor;
                aim.x += approach * (1 - t);
                if (!Still)
                {
                    float speed = Mathf.Abs(aim.x - lastX) / Mathf.Max(.001f, Time.deltaTime);
                    Pose(aim, size.y, walking ? Mathf.Clamp01(speed * .35f) : 0);
                }
                Tint(t, Talking ? .2f : 1);
            }

            public void Follow(Vector2 foot, float speed, float shade, float hop)
            {
                age += Time.deltaTime;
                float t = Mathf.SmoothStep(0, 1, age / .3f);
                float scale = Mathf.Lerp(size.y, 1.25f / Art.sprite.bounds.size.y, t);
                Pose(foot, scale, Mathf.Clamp01(speed * .4f));
                // Offset the painting only. The next recorded footstep is still
                // measured on the floor, so crossing the chest never adds drift.
                if (hop > 0) Art.transform.position += Vector3.up * hop;
                Tint(Talking ? 1 : t, (1 - t) * .2f, shade);
            }

            public void Leave()
            {
                age = 0;
                for (int i = 0; i < layers.Length; i++) colors[i] = layers[i].color;
            }

            public bool Depart(float direction, bool sprint = false)
            {
                if (!Art) return true;
                age += Time.deltaTime;
                float t = Mathf.Clamp01(age / .38f);
                if (t >= 1)
                {
                    Object.Destroy(Art.gameObject);
                    return true;
                }
                if (sprint)
                {
                    // DOT dashes past this spot at the end of the tutorial. The
                    // resident turns at the gate and runs on ahead to the ledge.
                    Pose(Foot + Vector2.right * (Time.deltaTime * (9 - 4 * t)), size.y, 1);
                }
                else Art.transform.position += Vector3.right * (direction * Time.deltaTime * (2.2f - t));
                Tint(1 - Mathf.SmoothStep(0, 1, t));
                return false;
            }
        }

        private Figure resident, wounded, villagerLeaving;
        private Figure guest, companion, leaving;
        private int guestOrder;
        private SpriteRenderer obstacle;
        private readonly List<Vector2> trail = new(24);
        private Vector2 velocity;
        private float standTime;

        public void BindVillage(GameObject residentRoot, GameObject keeperRoot)
        {
            Figure Find(GameObject root, string part)
            {
                var item = root ? root.transform.Find(part) : null;
                return item && item.TryGetComponent<SpriteRenderer>(out var art) && art.sprite ? new Figure(art) : null;
            }
            resident = Find(residentRoot, "Villager");
            wounded = Find(keeperRoot, "Keeper");
        }

        public void VillageTick()
        {
            if (resident != null && resident.Art)
            {
                var root = resident.Art.transform.parent;
                if (root.gameObject.activeInHierarchy)
                    resident.Arrive(.19f, 0, true);
                else if (resident.Shown && root.parent && root.parent.gameObject.activeInHierarchy)
                {
                    villagerLeaving = resident;
                    villagerLeaving.CarryOver(root.parent);
                    // The event parent had an X mirror. Face along the new stride.
                    villagerLeaving.Art.transform.localRotation = Quaternion.identity;
                    villagerLeaving.Art.flipX = false;
                    villagerLeaving.Leave();
                    resident = null;
                }
            }
            if (villagerLeaving != null && villagerLeaving.Depart(1, true)) villagerLeaving = null;
            // The injured keeper is kneeling by the well. Reveal a small lean out
            // of cover, without giving the wounded character a running stride.
            if (wounded != null && wounded.Art && wounded.Art.gameObject.activeInHierarchy)
                wounded.Arrive(.4f, .31f, false);
        }

        public void ReleaseVillage()
        {
            resident?.Restore();
            wounded?.Restore();
            if (villagerLeaving?.Art) Object.Destroy(villagerLeaving.Art.gameObject);
            resident = wounded = villagerLeaving = null;
        }

        public void ResetRoom()
        {
            guest = companion = leaving = null;
            obstacle = null;
            trail.Clear();
            velocity = Vector2.zero;
            standTime = 0;
        }

        public void PlaceGuest(SpriteRenderer art, Sprite keeper)
        {
            bool waiting = art.sprite == keeper || art.sprite.name == "Seedguard";
            if (!waiting && art.sprite.name is not ("Captives" or "Santorini" or "FrightenedMushroom"))
            {
                // Leave the interaction centres intact on both routes. Seat the
                // signposts on level soil and rest the cover against the slope.
                if (art.sprite.name == "Wanted") art.transform.position += new Vector3(.78f, -.138f, 0);
                if (art.sprite.name == "Ledger") art.transform.position += Vector3.down * .145f;
                obstacle = art;
                return;
            }
            // These two seated drawings have transparent rows below the painted feet.
            // Account for their source margins at the actual in-game scale.
            float margin = art.sprite.name switch
            {
                "Captives" => 4f / 311f,
                "FrightenedMushroom" => 5f / 325f,
                _ => 0
            };
            if (margin > 0) art.transform.position += Vector3.down * (art.bounds.size.y * margin);
            guest = new Figure(art) { Still = !waiting };
        }

        public void BeginTalk(Transform room, bool keepVisible)
        {
            if (guest == null || !guest.Art) return;
            if (!keepVisible) guest.CarryOver(room);
            // An optional conversation can start while an enemy (order 8)
            // stands in front of the speaker. Keep the speaker on DOT's plane
            // only while dialogue prevents the player from fighting.
            guestOrder = guest.Art.sortingOrder;
            guest.Art.sortingOrder = 9;
            guest.Talking = true;
        }

        public void EndTalk()
        {
            if (guest == null || !guest.Talking) return;
            if (guest.Art) guest.Art.sortingOrder = guestOrder;
            if (guest.Still)
            {
                guest.Talking = false;
                return;
            }
            SendOff(guest);
            guest = null;
        }

        private void SendOff(Figure figure)
        {
            if (leaving?.Art) Object.Destroy(leaving.Art.gameObject);
            leaving = figure;
            leaving.Leave();
        }

        public void ExitSection()
        {
            // A mandatory conversation normally finishes before this transition.
            // Retire any remaining visual separately from the next section's props.
            EndTalk();
            guest = null;
            obstacle = null;
        }

        public SpriteRenderer Joining => guest != null && guest.Talking ? guest.Art : null;
        public bool InParty => companion != null && companion.Art;

        public void Dismiss()
        {
            if (InParty) SendOff(companion);
            companion = null;
            trail.Clear();
            velocity = Vector2.zero;
            standTime = 0;
        }

        public void Join(SpriteRenderer art, Transform room, ObjectActor2D player)
        {
            // Section items are destroyed between parts of the same continuous map.
            // Keep the character and its history at room scope until the vault.
            art.transform.SetParent(room, true);
            art.name = "동행하는 씨앗지기";
            // Paint in front of interactable props (4) but behind DOT (9).
            art.sortingOrder = 5;
            if (Joining == art)
            {
                companion = guest;
                companion.StartWalking();
                guest = null;
            }
            else
            {
                companion = new Figure(art);
                var foot = Feet(player);
                float side = player.IsFacingRight ? -1.15f : 1.15f;
                companion.Pose(foot + Vector2.right * side, art.transform.localScale.y, 0);
            }
            trail.Add(companion.Foot);
        }

        // Collider bounds are unavailable while the story suspends body simulation.
        private static Vector2 Feet(ObjectActor2D player)
        {
            var body = player.BodyCollider;
            if (body is CapsuleCollider2D capsule)
                return body.transform.TransformPoint(body.offset + Vector2.down * (.5f * capsule.size.y));
            return new Vector2(player.transform.position.x, body.bounds.min.y);
        }

        private float StepOver(Vector2 foot)
        {
            if (!obstacle || !obstacle.enabled || !obstacle.gameObject.activeInHierarchy) return 0;
            Bounds b = obstacle.bounds;
            if (foot.y < b.min.y - .55f || foot.y >= b.max.y + .09f) return 0;
            float width = b.extents.x + .78f;
            float u = Mathf.Abs(foot.x - b.center.x) / width;
            return u >= 1 ? 0 : (b.max.y + .09f - foot.y) * (1 - u * u);
        }

        private bool Footing(ObjectActor2D player, Vector2 foot, float offset, out Vector2 spot)
        {
            var mask = player.Data.player.groundMask;
            var origin = foot + Vector2.up * .65f;
            var side = Vector2.right * offset;
            var floor = Physics2D.Raycast(origin + side, Vector2.down, 1.1f, mask);
            spot = floor.point;
            return floor.collider && floor.normal.y > .7f && StepOver(spot) == 0 &&
                !Physics2D.Raycast(origin, side.normalized, Mathf.Abs(offset) + .35f, mask).collider;
        }

        public void Tick(ObjectActor2D player, bool traveling, bool busy)
        {
            if (leaving != null && leaving.Depart(leaving.Art && leaving.Art.flipX ? -1 : 1)) leaving = null;
            if (guest != null && guest.Art)
            {
                float dx = player.transform.position.x - guest.Art.transform.position.x;
                if (!guest.Still && Mathf.Abs(dx) > .6f) guest.Art.flipX = dx < 0;
                guest.Arrive(.32f, guest.Art.flipX ? .22f : -.22f, true);
            }
            if (!InParty || player.IsDead || Time.deltaTime <= 0) return;
            var foot = Feet(player);
            // Room creation places the physics shapes after the sprites. Choose
            // a supported side on the first visible frame, once the map is live.
            if (!companion.Shown && !companion.Talking)
            {
                float side = player.IsFacingRight ? -1.15f : 1.15f;
                if (Footing(player, foot, side, out var spot) || Footing(player, foot, -side, out spot))
                {
                    companion.Pose(spot, companion.Art.transform.localScale.y, 0);
                    trail[0] = spot;
                }
            }
            var current = companion.Foot;
            if (trail.Count == 0 || Vector2.Distance(foot, trail[trail.Count - 1]) >= .10f) trail.Add(foot);
            const float gap = 1.35f;
            int first = trail.Count - 1;
            float distance = Vector2.Distance(foot, trail[first]);
            while (first > 0 && distance < gap)
            {
                distance += Vector2.Distance(trail[first], trail[first - 1]);
                first--;
            }
            if (first > 0) trail.RemoveRange(0, first);
            var target = trail[0];
            if (trail.Count > 1 && distance > gap)
                target = Vector2.MoveTowards(target, trail[1], distance - gap);

            bool resting = !traveling && player is PlayerActor2D hero &&
                (hero.IsGrounded || busy && !player.Body.simulated) && Mathf.Abs(player.Body.linearVelocity.x) < .1f;
            standTime = resting ? standTime + Time.deltaTime : 0;
            if (standTime > .11f)
            {
                // A glance behind shouldn't make the follower run through the hero.
                float side = current.x < foot.x ? -1.15f : 1.15f;
                if (Footing(player, foot, side, out var spot) || Footing(player, foot, -side, out spot) ||
                    Footing(player, foot, side * 1.45f, out spot) || Footing(player, foot, -side * 1.45f, out spot))
                {
                    target = spot;
                    trail.Clear();
                    trail.Add(spot);
                    trail.Add(foot);
                }
            }
            var next = Vector2.SmoothDamp(current, target, ref velocity, .095f, 18f);
            var support = Physics2D.Raycast(next + Vector2.up * .22f, Vector2.down, .44f, player.Data.player.groundMask);
            bool grounded = support && support.normal.y > .65f;
            if (grounded) next.y = support.point.y;
            if (Mathf.Abs(velocity.x) > .4f) companion.Art.flipX = velocity.x < 0;
            else if (resting && Mathf.Abs(foot.x - next.x) > .4f) companion.Art.flipX = foot.x < next.x;
            float hop = StepOver(next);
            companion.Follow(next, grounded ? Mathf.Abs(velocity.x) : 0, grounded ? Mathf.Clamp01(1 - hop * 4) : 0, hop);
        }
    }
}
