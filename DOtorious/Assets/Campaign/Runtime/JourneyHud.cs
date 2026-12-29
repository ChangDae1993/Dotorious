using JYW.Game.ObjectMaker;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // Owns only visuals parented to the loaded HUD. The actor remains the source of cooldowns and HP.
    internal sealed class JourneyHud
    {
        private static readonly Color Gold = new Color32(250, 201, 112, 255);
        private static readonly Color Ice = new Color32(119, 222, 215, 255);
        private static readonly Color Ink = new Color32(9, 20, 31, 226);
        private static readonly Color Wound = new Color32(244, 109, 82, 255);
        private readonly Text hp, prompt;
        private readonly Image fill, trail, bossTrack, bossFill, promptPlate;
        private readonly Text[] skills = new Text[4];
        private readonly Image phaseCut;
        private readonly Image bossEcho;
        private ObjectActor2D opponent;
        private float bossLast, bossDelay;
        private readonly Image[] meters = new Image[4];
        private readonly Image[] glyphs = new Image[4];
        private readonly Key[] bindings = new Key[4];
        private readonly string[] names = new string[4];
        private readonly Transform strip;
        private ObjectActor2D owner;
        private int current = -1, max = -1;
        private float trailUntil;
        private string lastPrompt;
        private bool highPrompt;
        private readonly Vector2 promptHome;
        private readonly RectTransform viewport;

        internal JourneyHud(Text health, RectTransform bar, Text objective, Text action)
        {
            hp = health;
            prompt = action;
            var body = Resources.Load<Font>("Fonts/GothicA1-SemiBold");
            if (body) prompt.font = body;
            var canvas=health.GetComponentInParent<Canvas>();
            if (canvas) canvas.pixelPerfect=true;
            var heading=Resources.Load<Font>("Fonts/BlackHanSans-Regular");
            if (heading)
            {
                var place=hp.transform.parent.Find("Place").GetComponent<Text>();
                place.font=objective.font=hp.font=heading;
                Place(place.rectTransform, 23, -10, 300, 34);
                place.resizeTextMaxSize=27;
                objective.resizeTextMaxSize=23;
                hp.resizeTextMaxSize=20;
            }
            fill = bar.GetComponent<Image>();
            trail = Bar(bar.parent, "Damage", 0, 0, bar.sizeDelta.x, bar.sizeDelta.y, Gold);
            trail.transform.SetAsFirstSibling();
            Frame(hp.transform.parent.GetComponent<Image>(), false, 1f);
            Frame(objective.transform.parent.GetComponent<Image>(), true, 1.1f);
            bossTrack = Bar(objective.transform.parent, "Boss", 16, -49, 368, 9, new Color32(87,48,53,255));
            bossEcho = Bar(bossTrack.transform,"Impact",0,0,368,9,Gold);
            bossFill = Bar(bossTrack.transform, "Fill", 0, 0, 368, 9, Wound);
            phaseCut = Bar(bossTrack.transform, "Half", 182, 3, 4, 15, Gold);
            bossTrack.gameObject.SetActive(false);
            promptPlate = Bar(action.transform.parent, "Prompt", 0, 0, 600, 46, Ink);
            Frame(promptPlate, false, 1.35f);
            var plate = promptPlate.rectTransform;
            plate.anchorMin = plate.anchorMax = plate.pivot = new Vector2(.5f, 0);
            plate.anchoredPosition = action.rectTransform.anchoredPosition;
            plate.SetSiblingIndex(action.transform.GetSiblingIndex());
            promptPlate.gameObject.SetActive(false);
            promptHome = plate.anchoredPosition;
            prompt.RegisterDirtyVerticesCallback(SyncPromptOpacity);
            viewport = (RectTransform)action.transform.parent;
            var techniques = Bar(health.transform.parent, "Skills", 0, -105, 338, 42, Ink);
            Frame(techniques, false, 1.95f);
            strip = techniques.transform;
            for (int i = 0; i < skills.Length; ++i)
            {
                var label = new GameObject("Skill " + (i + 1), typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                label.rectTransform.SetParent(strip, false);
                Place(label.rectTransform, 5 + 83 * i, 0, 79, 32);
                label.font = hp.font;
                label.fontSize = 19;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize=14;
                label.resizeTextMaxSize=19;
                label.color = Gold;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                skills[i] = label;
                glyphs[i] = Bar(strip, "Technique " + (i + 1), 10 + 82 * i, -6, 24, 24, Color.white);
                glyphs[i].preserveAspect = true;
                glyphs[i].enabled = false;
                meters[i] = Bar(strip, "Ready " + (i + 1), 12 + 82 * i, -32, 67, 3, Ice);
            }
        }

        internal static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        internal static Image Bar(Transform parent, string name, float x, float y, float width, float height, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            Place(image.rectTransform, x, y, width, height);
            image.raycastTarget = false;
            image.color = color;
            return image;
        }

        // Keep painted corners at a consistent size as text and viewport width change.
        private static void Frame(Image image, bool encounter, float density)
        {
            if (!image) return;
            var face = Resources.Load<Sprite>(encounter ? "Art/Campaign/Objects/BriarPanel" : "Art/Campaign/Objects/OakLeafPanel");
            if (!face) return;
            image.sprite = face;
            image.color = new Color32(255, 255, 255, 237);
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = density;
        }

        internal sealed class QuickSlots
        {
            private readonly Text stats;
            private readonly Image[] items = new Image[3];
            private readonly Text[] labels = new Text[3];

            internal QuickSlots(Text bar, Button bag)
            {
                stats = bar;
                var panel = bar.transform.parent;
                Frame(panel.GetComponent<Image>(), false, 1.45f);
                Frame(bag.targetGraphic as Image, false, 1.3f);
                var bagText = bag.GetComponentInChildren<Text>(true);
                bagText.color = Gold;
                var body = Resources.Load<Font>("Fonts/GothicA1-SemiBold");
                if (body) bagText.font = bar.font = body;
                Place(bar.rectTransform, 2, 0, 138, 45);
                bar.color = Gold;
                bar.fontSize = 18;
                bar.resizeTextForBestFit = true;
                bar.resizeTextMaxSize = 18;
                bar.resizeTextMinSize = 12;
                bar.alignment = TextAnchor.MiddleCenter;
                for (int i = 0; i < items.Length; i++)
                {
                    int x = 140 + 180 * i;
                    Bar(panel, "Divider", x, -9, 1, 27, new Color32(255, 215, 145, 106));
                    Text Label(string name, int offset, int width)
                    {
                        var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                        t.transform.SetParent(panel, false);
                        Place(t.rectTransform, x + offset, 0, width, 45);
                        t.font = bar.font;
                        t.fontSize = 18;
                        t.resizeTextForBestFit = true;
                        t.resizeTextMinSize = 12;
                        t.resizeTextMaxSize = 18;
                        t.alignment = TextAnchor.MiddleCenter;
                        t.raycastTarget = false;
                        return t;
                    }
                    var hotkey = Label("Key", 3, 23);
                    hotkey.text = (i + 1).ToString();
                    hotkey.color = Gold;
                    items[i] = Bar(panel, "Potion", x + 25, -7, 31, 31, Color.white);
                    items[i].preserveAspect = true;
                    labels[i] = Label("Stack", 56, 120);
                }
            }

            internal void Refresh(int level, int gold, int[] slots, int[] stock, string[] names, Sprite[] icons)
            {
                stats.text = "Lv. " + level + "  ·  " + gold + " G";
                for (int i = 0; i < items.Length; ++i)
                {
                    int item = slots[i];
                    items[i].sprite = icons[4 + item];
                    labels[i].text = names[item] + " ×" + stock[item];
                    labels[i].color = items[i].color = stock[item] > 0 ? Color.white : new Color32(163, 172, 184, 210);
                }
            }
        }

        internal void Health(ObjectActor2D actor)
        {
            bool reset = owner != actor || max != actor.MaxHealth;
            if (!reset && current == actor.CurrentHealth) return;
            if (reset || actor.CurrentHealth > current)
                trail.transform.localScale = new Vector3(actor.CurrentHealthRatio, 1, 1);
            else trailUntil = Time.unscaledTime + .14f;
            owner = actor;
            current = actor.CurrentHealth;
            max = actor.MaxHealth;
            hp.text = "HP   " + current + " / " + max;
            fill.transform.localScale = new Vector3(actor.CurrentHealthRatio, 1, 1);
            fill.color = actor.CurrentHealthRatio <= .25f ? Wound : Ice;
        }

        // A low floor can put the prompt directly across the hero's hands
        // and feet. Leave a dead zone so hopping near the limit stays readable.
        private void SyncPromptOpacity()
        {
            if (promptPlate && prompt)
                promptPlate.canvasRenderer.SetAlpha(prompt.isActiveAndEnabled && !string.IsNullOrEmpty(prompt.text) ? 1f : 0f);
        }

        private void PlacePrompt(PlayerActor2D player, Camera camera, bool boss, bool loot)
        {
            float height = viewport.rect.height;
            if (!player || !camera || height < 1) return;
            var sole = player.transform.position;
            if (player.BodyCollider && player.BodyCollider.enabled)
                sole.y = player.BodyCollider.bounds.min.y;
            float feet = camera.WorldToViewportPoint(sole).y * height;
            if (!highPrompt && feet < Mathf.Max(height*.205f, promptHome.y+62)) highPrompt = true;
            else if (highPrompt && feet > Mathf.Max(height*.32f, promptHome.y+152) && player.IsGrounded)
                highPrompt = false;
            float width = promptPlate.rectTransform.sizeDelta.x;
            bool clear = viewport.rect.width > width + 874;
            var anchor = new Vector2(.5f, highPrompt ? 1 : 0);
            Vector2 target = highPrompt
                ? new Vector2(0, -(boss ? 248 : clear ? (loot ? 144 : 84) : 234))
                : promptHome;
            var plate = promptPlate.rectTransform;
            var text = prompt.rectTransform;
            if (plate.anchorMin != anchor)
            {
                plate.anchorMin = plate.anchorMax = anchor;
                text.anchorMin = text.anchorMax = anchor;
            }
            if (plate.anchoredPosition != target)
                plate.anchoredPosition = text.anchoredPosition = target;
        }

        internal void Tick(PlayerActor2D player, ObjectActor2D boss, bool busy, Camera camera, bool loot = false)
        {
            if (Time.unscaledTime > trailUntil)
                trail.transform.localScale = Vector3.MoveTowards(trail.transform.localScale, fill.transform.localScale, Time.unscaledDeltaTime * 1.45f);
            bool bossAlive = boss && !boss.IsDead;
            if (bossTrack.gameObject.activeSelf != bossAlive) bossTrack.gameObject.SetActive(bossAlive);
            if (bossAlive)
            {
                float ratio=boss.CurrentHealthRatio;
                bool late=boss is EnemyActor2D enemy && enemy.PhaseNumber==2;
                if(opponent!=boss || ratio>bossLast)bossEcho.transform.localScale=new Vector3(ratio,1,1);
                else if(ratio<bossLast)bossDelay=Time.unscaledTime+.13f;
                bossFill.transform.localScale=new Vector3(ratio,1,1);
                if(Time.unscaledTime>bossDelay)
                    bossEcho.transform.localScale=Vector3.MoveTowards(bossEcho.transform.localScale,
                        bossFill.transform.localScale,Time.unscaledDeltaTime*.84f);
                bossFill.color=late ? new Color32(255,75,48,255) : Wound;
                phaseCut.color=late ? new Color32(169,111,92,255) : Gold;
                bossLast=ratio;
                opponent=boss;
            }
            bool show = player && !busy && !player.IsDead;
            bool hint = (show || player && player.IsDead) && !string.IsNullOrEmpty(prompt.text);
            if (prompt.enabled != hint) prompt.enabled = hint;
            hint &= prompt.isActiveAndEnabled;
            if (promptPlate.gameObject.activeSelf != hint) promptPlate.gameObject.SetActive(hint);
            if (hint && lastPrompt != prompt.text)
            {
                lastPrompt = prompt.text;
                promptPlate.rectTransform.sizeDelta = new Vector2(Mathf.Clamp(prompt.preferredWidth + 56, 200, 800), 48);
            }
            if (hint)
            {
                SyncPromptOpacity();
                PlacePrompt(player, camera, bossAlive, loot);
            }
            else highPrompt = false;
            if (strip.gameObject.activeSelf != show) strip.gameObject.SetActive(show);
            if (!show) return;

            var attacks = player.Data.player.attacks;
            // Skills 1–4 are the satchel's four equip slots. Keys move with the current loadout.
            for (int slot = 0; slot < skills.Length; ++slot)
            {
                int index = slot + 1;
                var item = index < attacks.Count ? attacks[index] : null;
                bool equipped = item != null && item.key != Key.None;
                if (skills[slot].enabled != equipped) skills[slot].enabled = meters[slot].enabled = equipped;
                if (!equipped)
                {
                    glyphs[slot].enabled = false;
                    bindings[slot] = Key.None;
                    continue;
                }
                bool active = player.CurrentAttackIndex == index && player.IsAttacking;
                float left = player.GetAttackCooldownRemaining(index);
                float ready = active ? 0 : 1 - Mathf.Clamp01(left / Mathf.Max(.001f, item.cooldownSeconds));
                if (bindings[slot] != item.key || names[slot] != item.displayName)
                {
                    names[slot] = item.displayName;
                    bindings[slot] = item.key;
                    skills[slot].text = item.key + " " + ShortName(item.displayName);
                    var icon = SatchelLayout.Skill(item.displayName);
                    glyphs[slot].sprite = icon;
                    glyphs[slot].enabled = icon;
                    Place(skills[slot].rectTransform, (icon ? 33 : 9) + 82 * slot, -1, icon ? 51 : 76, 32);
                }
                skills[slot].color = active ? Color.white : left > 0 ? new Color32(165,181,191,255) : Gold;
                glyphs[slot].color = left > 0 && !active ? new Color32(137,161,170,180) : Color.white;
                meters[slot].transform.localScale = new Vector3(ready, 1, 1);
            }
        }

        private static string ShortName(string value) => value switch
        {
            "나무 망치" => "망치",
            "뿌리 꿰뚫기" => "뿌리",
            "도토리 던지기" => "투척",
            "도토리 돌진" => "돌진",
            _ => value
        };
    }
}
