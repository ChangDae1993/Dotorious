using JYW.Game.ObjectMaker;
using UnityEngine;

namespace Dotorious.Campaign
{
    // Keep the actor hierarchy free of transient renderers. ObjectMaker mirrors every
    // renderer under the actor when facing changes, including an old pose left behind.
    [DisallowMultipleComponent, DefaultExecutionOrder(80)]
    internal sealed class HeroStrikeArt : MonoBehaviour
    {
        private enum Mark
        {
            Echo = -1,
            Jab, Cross, Uppercut, Launcher, Air, Dive, Landing, Counter,
            Hammer, Root, Throw, Dash, Roll, Parry, Leaf, Splinter, JadeSplinter, Count
        }

        private const int Frames = 6;
        // The new room is created before the previous one has been destroyed.
        // Reuse the sheet across that hand-off, then release it on leaving the campaign.
        private static readonly Sprite[,] frames = new Sprite[(int)Mark.Count, Frames];
        private static Texture2D atlas;
        private static int users;
        private readonly Trail[] pool = new Trail[12];
        private PlayerActor2D player;
        private SpriteRenderer body, sign, edge;
        private Material edgeMaterial;
        private float separation;
        internal System.Collections.Generic.IReadOnlyList<ObjectActor2D> Opponents { get; set; }
        private Transform effects;
        private int[][] poses;
        private Vector3 lastEcho;
        private float echoUntil, nextEcho;
        private bool perfect, diving;
        private int cursor;

        private sealed class Trail
        {
            public SpriteRenderer ink;
            public Mark mark;
            public Color tint;
            public float start, duration, follow;
        }

        private void Awake()
        {
            player = GetComponent<PlayerActor2D>();
            body = player.SpriteRenderer;
            effects = new GameObject("DOT • strikes").transform;
            effects.SetParent(transform.parent, false);
            if (!atlas) atlas = new Brush().Bake(frames);
            users++;
            sign = Layer("Guard");
            var shader = Resources.Load<Shader>("Campaign/CloseCombat");
            if (shader && shader.isSupported)
            {
                edge = Layer("Close combat");
                edgeMaterial = new Material(shader);
                edge.sharedMaterial = edgeMaterial;
            }
            for (int i = 0; i < pool.Length; i++) pool[i] = new Trail { ink = Layer("Stroke") };

            var attacks = player.Data.player.attacks;
            poses = new int[attacks.Count][];
            for (int i = 0; i < poses.Length; i++)
            {
                poses[i] = new int[attacks[i]?.comboSteps ?? 0];
                for (int step = 0; step < poses[i].Length; step++)
                    poses[i][step] = Animator.StringToHash("Base Layer." + ObjectAnimatorGraph2D.PlayerAttackState(i, step));
            }
        }

        private SpriteRenderer Layer(string label)
        {
            var item = new GameObject(label) { layer = body.gameObject.layer };
            item.transform.SetParent(effects, false);
            var renderer = item.AddComponent<SpriteRenderer>();
            renderer.sortingLayerID = body.sortingLayerID;
            renderer.enabled = false;
            return renderer;
        }

        private void OnEnable()
        {
            player.StrikeStarted += Strike;
            player.PerfectDodged += Parry;
        }

        private void OnDisable()
        {
            if (player)
            {
                player.StrikeStarted -= Strike;
                player.PerfectDodged -= Parry;
            }
            if (effects) Clear();
        }

        private void OnDestroy()
        {
            if (effects) Destroy(effects.gameObject);
            if (edgeMaterial) Destroy(edgeMaterial);
            if (--users != 0) return;
            foreach (var sprite in frames) if (sprite) Destroy(sprite);
            if (atlas) Destroy(atlas);
            atlas = null;
        }

        private void Clear()
        {
            foreach (var trail in pool) trail.ink.enabled = false;
            sign.enabled = diving = perfect = false;
            if (edge) edge.enabled = false;
            separation = 0;
            echoUntil = 0;
        }

        private Trail Begin(Mark mark, Vector3 position, bool right, float duration, float follow = 0)
        {
            Trail trail = pool[cursor];
            cursor = (cursor + 1) % pool.Length;
            trail.mark = mark;
            trail.start = Time.time;
            trail.duration = duration;
            trail.follow = follow;
            trail.tint = Color.white;
            var ink = trail.ink;
            ink.transform.SetPositionAndRotation(position, Quaternion.identity);
            ink.transform.localScale = Vector3.one;
            ink.sortingOrder = body.sortingOrder + 2;
            ink.flipX = !right;
            ink.flipY = false;
            // A camera can render as soon as the damage callback fires, before
            // LateUpdate. Do not expose the previous occupant of a recycled slot.
            ink.sprite = mark == Mark.Echo ? body.sprite : frames[(int)mark, 0];
            ink.color = Color.white;
            ink.enabled = true;
            return trail;
        }

        // DOT's six-cel clips have different windups. At the first damage sample use
        // the extended fist (or the open palm), then let the controller play recovery.
        private void ContactPose(Mark mark)
        {
            var animator = player.Animator;
            if (!animator || !animator.isActiveAndEnabled || !animator.runtimeAnimatorController) return;
            int index = animator.GetInteger(ObjectAnimatorGraph2D.PlayerAttackParameter) - 1;
            int step = animator.GetInteger(ObjectAnimatorGraph2D.PlayerComboParameter) - 1;
            if (index < 0 || index >= poses.Length || step < 0 || step >= poses[index].Length) return;
            int pose = poses[index][step];
            if (!animator.HasState(0, pose)) return;
            if (mark == Mark.Dive)
            {
                // The hammer's third cel is the overhead brace. Keep it until
                // actual ground contact, even if we hit an enemy during descent.
                var state = animator.GetCurrentAnimatorStateInfo(0);
                if (state.fullPathHash == pose && state.normalizedTime >= .34f && state.normalizedTime < .42f)
                    return;
            }
            bool third = mark is Mark.Jab or Mark.Air or Mark.Dive or Mark.Root or Mark.Dash;
            animator.Play(pose, 0, third ? .34f : .505f);
        }

        private void Update()
        {
            // Runs after the motor and before animation evaluation. On landing
            // StrikeStarted advances the same hammer clip directly to cel four.
            if (player.isActiveAndEnabled && player.Combat.IsPlunging && player.Body.simulated &&
                !player.IsDead && Time.timeScale > 0)
                ContactPose(Mark.Dive);
        }

        private void Strike(int index, int step, ObjectCombatMove move)
        {
            var attack = player.Data.player.attacks[index];
            Mark mark = move switch
            {
                ObjectCombatMove.Launcher => Mark.Launcher,
                ObjectCombatMove.AirStrike => step == 0 ? Mark.Air : step == 1 ? Mark.Cross : Mark.Uppercut,
                ObjectCombatMove.Plunge => Mark.Landing,
                ObjectCombatMove.Counter => Mark.Counter,
                _ => attack.pattern switch
                {
                    ObjectPlayerAttackPattern.GrowingThrust => Mark.Root,
                    ObjectPlayerAttackPattern.Projectile => Mark.Throw,
                    ObjectPlayerAttackPattern.Dash => attack.damage > 0 ? Mark.Dash : Mark.Roll,
                    _ => attack.comboSteps == 1 ? Mark.Hammer :
                         step == 0 ? Mark.Jab : step == 1 ? Mark.Cross : Mark.Uppercut
                }
            };

            float life = mark switch
            {
                Mark.Jab => .115f,
                Mark.Cross or Mark.Throw or Mark.Roll => .135f,
                Mark.Hammer or Mark.Uppercut or Mark.Launcher or Mark.Landing => .21f,
                _ => .17f
            };
            if (mark != Mark.Roll) ContactPose(mark);
            if (mark == Mark.Counter)
            {
                // The counter cancels the roll. Its forward cut takes over from
                // the backwards guard stroke, even in the middle of hit-stop.
                foreach (var trail in pool)
                    if (trail.mark is Mark.Parry or Mark.Roll) trail.ink.enabled = false;
            }
            bool roll = mark == Mark.Roll;
            bool fixedPoint = mark is Mark.Landing or Mark.Throw or Mark.Roll;
            var stroke = Begin(mark, transform.position, player.IsFacingRight, life,
                fixedPoint ? 0 : Mathf.Min(life * .64f, attack.activeSeconds));
            if (mark == Mark.Landing)
            {
                if (!diving) stroke.ink.transform.localScale = new Vector3(.74f, 1, 1);
                var floor = player.GroundHit;
                if (floor && floor.normal.y > .55f)
                {
                    Vector3 normal = floor.normal;
                    stroke.ink.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal);
                    stroke.ink.transform.position += (normal - Vector3.up) * (23f / 28);
                }
            }
            if (roll || mark == Mark.Dash) stroke.ink.sortingOrder = body.sortingOrder - 1;

            perfect = mark == Mark.Counter;
            echoUntil = 0;
            // The D skill already supplies its own authored moving body double.
            if (roll || perfect || mark is Mark.Uppercut or Mark.Launcher or Mark.Landing or Mark.Air)
            {
                Echo();
                if (roll || perfect) echoUntil = Time.time + life;
            }
        }

        private void Parry()
        {
            perfect = true;
            Begin(Mark.Parry, transform.position, player.IsFacingRight, .205f);
            Echo();
            echoUntil = Time.time + .14f;
        }

        private void Echo()
        {
            var trail = Begin(Mark.Echo, body.transform.position, !body.flipX, .115f);
            var ink = trail.ink;
            ink.flipY = body.flipY;
            ink.transform.rotation = body.transform.rotation;
            ink.transform.localScale = body.transform.localScale;
            ink.sortingOrder = body.sortingOrder - 2;
            trail.tint = perfect ? new Color(.45f, 1f, .93f, .52f) : new Color(1, .74f, .44f, .33f);
            ink.color = trail.tint;
            lastEcho = transform.position;
            nextEcho = Time.time + .037f;
        }

        public void Confirm(ObjectActor2D target, ObjectDamageResult hit)
        {
            if (!isActiveAndEnabled || !target || target == player || hit.AppliedDamage <= 0 ||
                hit.Request.Source != player.gameObject) return;
            // The common flash occupies the exact impact. A few edge-on wood chips
            // travel out along the strike, including hits from an earlier projectile.
            var move = hit.Request.Move;
            float dx = hit.ContactPoint.x - hit.Request.SourcePosition.x;
            bool right = Mathf.Abs(dx) < .001f ? player.IsFacingRight : dx > 0;
            float tilt = move switch
            {
                ObjectCombatMove.Plunge => 26,
                ObjectCombatMove.Launcher => 67,
                ObjectCombatMove.Counter => 9,
                _ when hit.Request.Impact == ObjectImpactKind.Finisher => 60,
                ObjectCombatMove.AirStrike => -19,
                _ when hit.Request.Impact == ObjectImpactKind.Heavy => -28,
                _ => 0
            };
            var trail = Begin(move == ObjectCombatMove.Counter ? Mark.JadeSplinter : Mark.Splinter,
                hit.ContactPoint, right, .155f);
            trail.ink.transform.rotation = Quaternion.Euler(0, 0, right ? tilt : -tilt);
            if (hit.Request.Impact == ObjectImpactKind.Light) trail.ink.transform.localScale = Vector3.one * .72f;
        }

        // DOT and the harvester are both brown. Bring out the player's contour
        // only where the two silhouettes overlap, especially on a cross-through.
        private void SeparateFighters()
        {
            if (!edge || Opponents == null) return;
            var own = body.bounds;
            float overlap = 0;
            for (int i = 0; i < Opponents.Count; i++)
            {
                var opponent = Opponents[i];
                if (!opponent || opponent.IsDead || !opponent.gameObject.activeInHierarchy ||
                    Mathf.Abs(opponent.transform.position.x - own.center.x) > 3.6f) continue;
                var other = opponent.SpriteRenderer;
                if (!other || !other.isVisible || !other.enabled) continue;
                var bounds = other.bounds;
                if (bounds.max.y < own.min.y + .18f || own.max.y < bounds.min.y + .18f) continue;
                float depth = own.extents.x + bounds.extents.x - Mathf.Abs(bounds.center.x - own.center.x);
                overlap = Mathf.Max(overlap, Mathf.InverseLerp(.025f, .58f, depth));
            }
            separation = Mathf.MoveTowards(separation, overlap, Time.unscaledDeltaTime * (overlap > separation ? 20 : 8));
            edge.enabled = separation > .015f && body.sortingOrder >= 0 && body.sprite;
            if (!edge.enabled) return;
            edge.sortingOrder = body.sortingOrder + 1;
            edge.sprite = body.sprite;
            edge.flipX = body.flipX;
            edge.flipY = body.flipY;
            edge.transform.SetPositionAndRotation(body.transform.position, body.transform.rotation);
            edge.transform.localScale = body.transform.localScale;
            var shade = player.Combat.CounterReady || (player.IsAttacking && player.Combat.CurrentMove == ObjectCombatMove.Counter)
                ? new Color(.55f, 1, .89f) : new Color(1, .84f, .54f);
            shade.a = .86f * separation * body.color.a;
            edge.color = shade;
        }

        private void LateUpdate()
        {
            if (!player.isActiveAndEnabled || player.IsDead || !player.Body.simulated || !body.enabled)
            {
                Clear();
                return;
            }
            SeparateFighters();
            float now = Time.time;
            var combat = player.Combat;
            if (combat.IsPlunging && !diving)
            {
                perfect = false;
                echoUntil = float.PositiveInfinity;
                Echo();
            }
            if (!combat.IsPlunging && diving) echoUntil = 0;
            diving = combat.IsPlunging;
            if (now < echoUntil && now >= nextEcho && (transform.position - lastEcho).sqrMagnitude > .118f)
                Echo();

            sign.enabled = diving || combat.CounterReady;
            if (sign.enabled)
            {
                sign.sortingOrder = body.sortingOrder + 1;
                sign.flipX = !player.IsFacingRight;
                sign.transform.position = transform.position;
                int frame = (int)(now * 22) % Frames;
                sign.sprite = frames[(int)(diving ? Mark.Dive : Mark.Leaf), frame];
                sign.color = diving ? Color.white : new Color(1, 1, 1, Mathf.Clamp01(combat.CounterRemaining * 8));
            }

            foreach (var trail in pool)
            {
                var ink = trail.ink;
                if (!ink.enabled) continue;
                float age = now - trail.start;
                float t = age / trail.duration;
                if (t >= 1) { ink.enabled = false; continue; }
                if (age < trail.follow && player.IsAttacking) ink.transform.position = transform.position;
                bool echo = trail.mark == Mark.Echo;
                if (!echo) ink.sprite = frames[(int)trail.mark, Mathf.Clamp((int)(t * Frames), 0, Frames - 1)];
                var tint = trail.tint;
                tint.a *= echo ? (1 - t) * (1 - t) : Mathf.Clamp01((1 - t) * 2.4f);
                ink.color = tint;
            }
        }

        // Hand-drawn paths in a 28 px/unit grid. One cell puts the boots at y=-23,
        // the extended jab at (19,-6) and the raised glove at (16,12). Each row
        // is baked once, so swings never allocate textures, meshes or materials.
        private sealed class Brush
        {
            private const int W = 128, H = 96, Stride = W * Frames;
            private readonly Color32[] row = new Color32[Stride * H];
            private int cell;
            private float head, tail;

            private static readonly Color32[] Gold =
            {
                new(102, 44, 34, 150), new(207, 87, 40, 205), new(255, 172, 61, 246),
                new(255, 225, 124, 255), new(255, 253, 213, 255)
            };
            private static readonly Color32[] Jade =
            {
                new(21, 67, 75, 188), new(27, 138, 135, 203), new(60, 224, 190, 253),
                new(160, 255, 209, 255), new(243, 255, 224, 255)
            };
            private static readonly Color32[] Bark =
            {
                new(62, 33, 34, 196), new(132, 65, 39, 241), new(203, 113, 56, 255),
                new(255, 177, 92, 255), new(255, 226, 139, 255)
            };

            public Texture2D Bake(Sprite[,] frames)
            {
                var texture = new Texture2D(Stride, H * (int)Mark.Count, TextureFormat.RGBA32, false)
                {
                    name = "DOT • hand and foot strokes",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int m = 0; m < (int)Mark.Count; m++)
                {
                    System.Array.Clear(row, 0, row.Length);
                    for (cell = 0; cell < Frames; cell++) Paint((Mark)m);
                    texture.SetPixels32(0, m * H, Stride, H, row);
                }
                texture.Apply(false, true);
                for (int m = 0; m < (int)Mark.Count; m++)
                for (int i = 0; i < Frames; i++)
                    frames[m, i] = Sprite.Create(texture, new Rect(i * W, m * H, W, H),
                        Vector2.one * .5f, 28, 0, SpriteMeshType.FullRect);
                return texture;
            }

            private void Paint(Mark mark)
            {
                // A readable first cel survives hit-stop. The tip finishes travelling
                // before the tail catches up, peeling the ribbon into narrow slivers.
                head = cell == 0 ? .76f : cell == 1 ? .94f : 1;
                tail = cell * cell * .033f;
                switch (mark)
                {
                    case Mark.Jab:
                        Cut(12, -4, 20, -1, 38, -5, 3);
                        Cut(13, -9, 28, -10, 45, -5, 5);
                        Cut(21, -12, 29, -12, 34, -10, 1);
                        break;
                    case Mark.Cross:
                        Cut(-3, -10, 22, -15, 47, -1, 6);
                        Cut(15, -3, 28, 0, 40, -1, 2);
                        Cut(21, -14, 30, -13, 39, -9, 2, Bark);
                        break;
                    case Mark.Uppercut:
                        Cut(3, -16, 30, -10, 21, 24, 8);
                        Cut(19, -19, 28, -12, 28, 6, 3);
                        Cut(12, 1, 20, 7, 17, 19, 2);
                        Cut(30, -8, 32, 0, 30, 6, 1);
                        break;
                    case Mark.Launcher:
                        Cut(-7, -22, 39, -20, 24, 41, 7);
                        Cut(18, -20, 38, -9, 33, 21, 3);
                        Cut(15, 5, 23, 17, 19, 31, 2);
                        Cut(34, -12, 42, 2, 39, 11, 1);
                        Cut(8, -22, 23, -20, 27, -15, 3, Bark);
                        break;
                    case Mark.Air:
                        Cut(13, 10, 22, -7, 50, -10, 6);
                        Cut(13, 0, 21, -12, 36, -13, 2);
                        Cut(24, 4, 32, -2, 45, -4, 2);
                        break;
                    case Mark.Dive:
                        head = 1;
                        tail = 0;
                        int y = cell * 3;
                        Cut(-15, 31 - y, -20, 0, -10, -22, 3);
                        Cut(15, 21 - y, 21, -8, 11, -25, 5);
                        Cut(21, 28 - y, 23, 7 - y, 21, -3 - y, 1);
                        Cut(-22, 18 - y, -22, 9 - y, -20, 2 - y, 1);
                        break;
                    case Mark.Landing:
                        // Uneven strips rake up from the exact boot plane on either side.
                        Cut(4, -21, 33, -26, 60, -10, 6);
                        Cut(13, -22, 30, -15, 37, 0, 4);
                        Cut(26, -22, 44, -20, 54, -17, 2, Bark);
                        Cut(-1, -21, -36, -24, -59, -12, 6);
                        Cut(-11, -22, -22, -19, -34, -5, 3);
                        Cut(-25, -20, -37, -18, -42, -12, 2, Bark);
                        Cut(11, 10, 18, -6, 15, -21, 4);
                        break;
                    case Mark.Counter:
                        Cut(-26, -11, 13, -15, 58, 3, 6, Jade);
                        Cut(14, -3, 29, 4, 48, 3, 3, Jade);
                        Cut(16, -15, 39, -11, 51, -4, 1, Jade);
                        Cut(33, 10, 39, -2, 50, -11, 2);
                        break;
                    case Mark.Hammer:
                        // Both hands have already landed on the first active cel.
                        head = Mathf.Max(.94f, head);
                        Cut(8, 19, 35, 8, 13, -19, 8);
                        Cut(19, 15, 33, 3, 32, -9, 3);
                        Cut(10, 7, 21, -2, 16, -13, 2);
                        Cut(12, -22, 40, -23, 56, -13, 5, Bark);
                        Cut(22, -20, 40, -20, 47, -16, 2);
                        break;
                    case Mark.Root:
                        Cut(12, -4, 20, 8, 34, 5, 4, Bark);
                        Cut(14, -5, 26, -14, 37, -9, 4, Bark);
                        Cut(17, -2, 24, 3, 39, 1, 2);
                        Cut(22, 3, 23, 11, 27, 14, 3);
                        break;
                    case Mark.Throw:
                        Cut(13, 4, 23, 10, 35, 5, 3);
                        Cut(12, -7, 22, -10, 37, 0, 3);
                        Cut(19, 0, 24, 0, 28, 1, 1);
                        break;
                    case Mark.Dash:
                        Cut(-51, 6, -13, 9, 12, 1, 3);
                        Cut(-30, -12, 6, -15, 20, -6, 4);
                        Cut(-41, -18, -25, -15, -9, -16, 2);
                        break;
                    case Mark.Roll:
                        Cut(-27, -20, 1, -25, 17, -19, 3, Bark);
                        Cut(-22, -13, -18, -18, -6, -19, 2, Bark);
                        break;
                    case Mark.Parry:
                        Cut(-23, -17, 0, -29, 28, 6, 5, Jade);
                        Cut(3, -21, 23, -15, 24, -3, 2, Jade);
                        Cut(13, -6, 24, -2, 37, -4, 2, Jade);
                        break;
                    case Mark.Leaf:
                        head = 1;
                        tail = 0;
                        int rise = cell < 3 ? cell : 5 - cell;
                        Cut(12, -10, 23, -12, 25, -2 + rise, 5, Jade);
                        Cut(14, -10, 18, -8, 18, -4 + rise, 3, Jade);
                        Cut(14, -11, 21, -14, 25, -12, 1, Jade);
                        break;
                    case Mark.Splinter:
                    case Mark.JadeSplinter:
                        var accent = mark == Mark.JadeSplinter ? Jade : Gold;
                        tail = .07f + cell * .17f;
                        head = Mathf.Min(1, tail + .32f);
                        Cut(0, 0, 10, 2, 24, 4, 3, accent);
                        Cut(0, 1, 6, 10, 11, 14, 2, Bark);
                        Cut(1, -1, 7, -4, 13, -11, 2, accent);
                        break;
                }
            }

            // Quadratic brush stroke, tapered at both ends with a shaded trailing
            // edge and a narrow hot bevel. Oversampling avoids holes on steep bends.
            private void Cut(float ax, float ay, float bx, float by, float cx, float cy,
                float width, Color32[] palette = null)
            {
                palette ??= Gold;
                float span = head - tail;
                int steps = 2 + (int)(span * 3 * (Mathf.Abs(bx - ax) + Mathf.Abs(cx - bx) +
                    Mathf.Abs(by - ay) + Mathf.Abs(cy - by)));
                for (int i = 0; i <= steps; i++)
                {
                    float s = (float)i / steps;
                    float t = tail + s * span;
                    float x = ax + (bx - ax) * t;
                    float y = ay + (by - ay) * t;
                    float dx = bx + (cx - bx) * t - x;
                    float dy = by + (cy - by) * t - y;
                    x += dx * t;
                    y += dy * t;
                    float inv = 1 / Mathf.Sqrt(dx * dx + dy * dy + .0001f);
                    float radius = width * Mathf.Min(1, span * 2) * s * (1 - s) * (1.35f + 1.3f * s);
                    int count = 1 + (int)(4 * radius);
                    for (int j = 0; j <= count; j++)
                    {
                        float u = (float)j / count;
                        float d = (u * 2 - 1) * radius * inv;
                        int px = W / 2 + Mathf.RoundToInt(x - dy * d);
                        int py = H / 2 + Mathf.RoundToInt(y + dx * d);
                        if ((uint)px >= W || (uint)py >= H) continue;
                        int band = u < .17f ? 0 : u < .43f ? 1 : u < .69f ? 2 : u < .9f ? 3 : 4;
                        row[py * Stride + cell * W + px] = palette[band];
                    }
                }
            }
        }
    }
}
