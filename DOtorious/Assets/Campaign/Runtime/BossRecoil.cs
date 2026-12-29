using JYW.Game.ObjectMaker;
using UnityEngine;

namespace Dotorious.Campaign
{
    // A defeated actor is deactivated by the combat system before the end of
    // this frame. Continue the pose on the sprite used by the authored story.
    internal sealed class BossRecoil
    {
        private readonly SpriteRenderer art;
        private readonly Vector3 origin, scale;
        private readonly Vector2 foot, destination;
        private readonly float direction, started;
        private readonly bool machine, lookRight;
        private readonly bool facesRight;
        private readonly Color settled;
        private const float Duration = .53f;

        internal BossRecoil(SpriteRenderer image, ObjectActor2D boss, ObjectActor2D hero,
            Camera camera, bool retreat, float bridge)
        {
            art = image;
            var source = boss.SpriteRenderer;
            machine = retreat;
            facesRight = boss.Data.facesRightByDefault;
            art.flipX = source.flipX;
            art.flipY = source.flipY;
            scale = source.transform.lossyScale;
            art.transform.localScale = scale;
            origin = art.transform.position;
            foot = new Vector2(art.bounds.center.x, art.bounds.min.y);
            settled = retreat ? new Color(1, .92f, .84f) : new Color(.78f, .75f, .71f);
            started = Time.unscaledTime;
            float from = hero.transform.position.x;
            float side = Mathf.Abs(foot.x - from) > .06f ? Mathf.Sign(foot.x - from) : hero.IsFacingRight ? 1f : -1f;
            float gap = Mathf.Max(2.1f, art.bounds.extents.x + hero.BodyCollider.bounds.extents.x + .7f);
            float reach = camera.orthographicSize * camera.aspect - art.bounds.extents.x - .16f;
            float center = camera.transform.position.x;
            var terrain = LayerMask.GetMask("Ground");
            float body = boss.BodyCollider.bounds.size.x;
            float width = body > .1f ? .95f * body : art.bounds.size.x * .61f;
            Vector2 best = foot;
            float optimum = float.NegativeInfinity;
            // At a wall the opposite side can be the only viable landing.
            // Score only positions supported by the actual level geometry.
            void Try(float x)
            {
                if (Mathf.Abs(x-center) > reach) return;
                var hit = Physics2D.Raycast(new Vector2(x, foot.y + .65f), Vector2.down, 10, terrain);
                if (!hit.collider || hit.distance <= .001f || hit.collider.isTrigger || hit.normal.y < .65f) return;
                // A vertical bank may catch the far foot while the centre ray hits a flat tile.
                if (Physics2D.OverlapBox(hit.point + new Vector2(0, .14f), new Vector2(width, .2f), 0, terrain)) return;
                float distance = Mathf.Abs(x - from);
                float displacement = Mathf.Abs(x - foot.x);
                float rating = Mathf.Min(gap, distance) * 3f - Mathf.Abs(displacement - 1.05f) * .48f
                               - Mathf.Abs(hit.point.y - foot.y) - (side * (x - from) < 0 ? .47f : 0);
                if (rating <= optimum) return;
                optimum = rating;
                best = hit.point;
            }
            Try(foot.x);
            Try(from + side * gap);
            Try(from - side * gap);
            for (int i = 1; i <= 7; ++i)
            {
                Try(foot.x + side * i * .4f);
                Try(foot.x - side * i * .4f);
            }
            destination = best;
            direction = destination.x == foot.x ? side : Mathf.Sign(destination.x - foot.x);
            lookRight = (machine ? bridge : from) > destination.x;
        }

        internal bool Tick()
        {
            if (!art) return false;
            float elapsed = Time.unscaledTime - started;
            float t = Mathf.Clamp01((elapsed - .055f) / .315f);
            float land = Mathf.Clamp01((elapsed - .37f) / (Duration - .37f));
            float recoil = Mathf.Sin(t * Mathf.PI);
            float crouch = Mathf.Sin(land * Mathf.PI);
            float collapse = machine ? 0 : .19f * Mathf.SmoothStep(0, 1, t);
            // A short hop, then a weighted landing. Hold the exact foot contact
            // as the figure kneels, even for off-center sprite pivots.
            float x = Mathf.Lerp(foot.x, destination.x, 1 - (1 - t) * (1 - t));
            float y = Mathf.Lerp(foot.y, destination.y, t * t) + .43f * recoil;
            if (t > .55f) art.flipX = lookRight != facesRight;
            art.transform.localScale = new Vector3(scale.x * (1 + .035f * crouch),
                scale.y * (1 - collapse - .092f * crouch), scale.z);
            art.transform.SetPositionAndRotation(origin, Quaternion.Euler(0, 0, -direction * 11f * recoil));
            Bounds contour = art.bounds;
            art.transform.position = origin + new Vector3(x - contour.center.x, y - contour.min.y);
            art.color = Color.Lerp(Color.white, settled, t);
            return elapsed < Duration;
        }
    }
}
