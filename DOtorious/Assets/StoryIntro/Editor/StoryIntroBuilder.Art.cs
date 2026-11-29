using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.StoryIntro.Editor
{
    public static partial class StoryIntroBuilder
    {
        private const string VillageArt = "Assets/Resources/Art/Campaign/Village/";
        private static readonly Color Cream = R(248, 235, 208);

        internal static Sprite DialoguePortrait(string speaker)
        {
            string path = speaker == "도트" ? "Assets/Resources/Art/AcornPlayer/HeroPortrait.png" :
                VillageArt + (speaker == "우물지기" ? "Keeper" : "Villager") + ".png";
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static Transform HeroVisual(Transform actor)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefabs/Player/AcornPlayer.prefab");
            var source = prefab.GetComponentInChildren<SpriteRenderer>(true);
            var visual = Node("IntroDotVisual", actor);
            var artwork = Node("도트", visual);
            var sprite = artwork.gameObject.AddComponent<SpriteRenderer>();
            sprite.sprite = source.sprite;
            sprite.sortingOrder = 8;
            float scale = 1.85f / sprite.sprite.bounds.size.y;
            artwork.localScale = Vector3.one * scale;
            artwork.localPosition = new Vector3(0, -sprite.sprite.bounds.min.y * scale, 0);
            var animator = artwork.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = source.GetComponent<Animator>().runtimeAnimatorController;
            return visual;
        }

        private static void PaintedProp(Transform parent, string name, float height, int order)
        {
            var artwork = AssetDatabase.LoadAssetAtPath<Sprite>(VillageArt + name + ".png");
            if (!artwork) throw new InvalidOperationException("Missing village sprite: " + name);
            var child = Node(name, parent);
            var renderer = child.gameObject.AddComponent<SpriteRenderer>();
            renderer.sprite = artwork;
            renderer.sortingOrder = order;
            float scale = height / artwork.bounds.size.y;
            child.localScale = Vector3.one * scale;
            child.localPosition = Vector3.up * (-artwork.bounds.min.y * scale);
        }

        private static void PaintBackground(Camera camera)
        {
            BuildTitleForest(camera);
            var winter = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/Art/Campaign/Scenery/WinterPath.png");
            var sky = Node("눈 덮인 마을");
            // The painting extends below the walking surface and above the title's opening camera.
            // It also spans the playable map when the level designer pans away from the camera.
            const float paintedHeight = 26f;
            float scale = paintedHeight / winter.bounds.size.y;
            float width = winter.bounds.size.x * scale;
            for (int i = -1; i <= 3; i++)
            {
                var panel = Node("겨울 산기슭 " + (i + 2), sky, 4f + width*i, 7.2f);
                panel.localScale = Vector3.one * scale;
                var backdrop = panel.gameObject.AddComponent<SpriteRenderer>();
                backdrop.sprite = winter;
                backdrop.flipX = (i & 1) != 0;
                backdrop.sortingOrder = -100;
            }

            var flakes = Node("눈발", camera.transform);
            flakes.localPosition = new Vector3(0f, 6.3f, 6f);
            var snow = flakes.gameObject.AddComponent<ParticleSystem>();
            snow.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = snow.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7, 10);
            main.startSpeed = 0;
            main.startSize = new ParticleSystem.MinMaxCurve(.018f,.06f);
            main.startColor = new Color(1f,.98f,.91f,.65f);
            main.maxParticles = 160;
            var shape = snow.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(31, 1.5f, .05f);
            var emission = snow.emission;
            emission.rateOverTime = 12;
            var drift = snow.velocityOverLifetime;
            drift.enabled = true;
            drift.x = new ParticleSystem.MinMaxCurve(-.26f,-.05f);
            drift.y = new ParticleSystem.MinMaxCurve(-1.7f,-1.15f);
            drift.z = new ParticleSystem.MinMaxCurve(0f,0f);
            var flakesRenderer = flakes.GetComponent<ParticleSystemRenderer>();
            flakesRenderer.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
            flakesRenderer.sortingOrder = 9;

            var silent = snow.main; silent.playOnAwake = false;
        }

        private static void BuildTitleForest(Camera camera)
        {
            var background = new GameObject("IntroForestTitleBackdrop", typeof(RectTransform), typeof(Canvas));
            var canvas = background.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 8f;
            canvas.sortingOrder = 8; // Native drifting snow is drawn at order 9, below the menu overlay.
            var forest = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/Art/WinterForestVertical.png");
            if (!forest) throw new InvalidOperationException("Missing opening forest artwork.");
            var frame = Ui("Winter Canopy", background.transform, Vector2.zero, Vector2.zero);
            frame.pivot = new Vector2(.5f, 1f);
            var image = frame.gameObject.AddComponent<Image>();
            image.sprite = forest;
            image.raycastTarget = false;
            var fit = frame.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = forest.rect.width / forest.rect.height;
        }

        private static Button BuildTitleMenu(RectTransform title)
        {
            title.anchorMin = Vector2.zero;
            title.anchorMax = Vector2.one;
            title.sizeDelta = Vector2.zero;
            var shade = Ui("Dusk", title, Vector2.zero, Vector2.zero);
            shade.anchorMin = Vector2.zero; shade.anchorMax = Vector2.one;
            var veil = shade.gameObject.AddComponent<Image>();
            veil.color = new Color(.04f, .08f, .16f, .09f);
            veil.raycastTarget = false;
            var logo = TextBox("IntroLogo", title, "Dotorious", 68, new Vector2(0, 147), new Vector2(650, 90));
            logo.color = Cream;
            var shadow = logo.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.09f, .13f, .20f, .75f);
            shadow.effectDistance = new Vector2(0, -3);
            var others = Ui("IntroOtherMenu", title, Vector2.zero, new Vector2(420, 370));
            var fresh = TitleButton(title, "IntroNewGame", "새 게임", 47);
            var resume = TitleButton(others, "Continue", "이어하기", 1);
            var options = TitleButton(others, "Settings", "설정", -45);
            var quit = TitleButton(others, "Exit", "종료", -91);

            var selection = TextBox("IntroNewGameHighlight", title, "◆", 15, new Vector2(-95, 47), new Vector2(25, 40));
            selection.color = R(247, 208, 125);
            selection.gameObject.SetActive(false);
            var settings = Ui("환경 설정", title, Vector2.zero, new Vector2(484, 290));
            var panel = settings.gameObject.AddComponent<Image>();
            panel.color = new Color(.06f, .11f, .15f, .98f);
            TextBox("Heading", settings, "환경 설정", 30, new Vector2(0, 98), new Vector2(390, 50)).color = Cream;
            var vol = TitleButton(settings, "Volume", "음량", 35);
            var screen = TitleButton(settings, "Screen", "화면", -12);
            var back = TitleButton(settings, "Back", "돌아가기", -83);
            settings.gameObject.SetActive(false);
            return fresh;
        }

        private static Button TitleButton(Transform parent, string name, string caption, float y)
        {
            var rect = Ui(name, parent, new Vector2(0,y), new Vector2(224,39));
            var image = rect.gameObject.AddComponent<Image>();
            image.color = Color.white;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = ColorBlock.defaultColorBlock;
            colors.normalColor = new Color(.08f, .14f, .19f, .83f);
            colors.highlightedColor = colors.selectedColor = new Color(.30f, .35f, .35f, .97f);
            colors.pressedColor = new Color(.51f, .38f, .22f, 1);
            colors.disabledColor = new Color(.10f, .12f, .16f, .5f);
            button.colors = colors;
            var label = TextBox("Label", rect, caption, 21, Vector2.zero, rect.sizeDelta);
            label.color = Cream;
            return button;
        }
    }
}
