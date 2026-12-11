using JYW.Game.ObjectMaker;
using JYW.Game.EventPlay;
using UnityEngine;

namespace Dotorious.StoryIntro
{
    // Scene names are resolved within the loaded opening scene, including inactive UI.
    public sealed class GamePresentationSO : EventSO
    {
        public PlayerSO openingPlayer;
        public GameObject openingPlayerPrefab;
        public LayerMask openingObstacles = ~0;
        public string openingScene = "Dotorious_SB002_SB006";
        public string campaignScene = "AcornCampaign";
        public string actor = "IntroDot", visual = "IntroDotVisual", cameraName = "IntroCamera";
        public string backdrop = "눈 덮인 마을", snow = "눈발";
        public string title = "IntroTitle", fresh = "IntroNewGame", resume = "Continue";
        public string settings = "환경 설정", openSettings = "Settings", exit = "Exit";
        public string volume = "Volume", screen = "Screen", back = "Back";
        public string newGameSignal = "Dotorious.Intro.NewGame";
        public string movementSignal = "Dotorious.Intro.ActualMove", dashSignal = "Dotorious.Intro.ActualDash";
        public Vector3 cameraOffset = new Vector3(0, 2.7f, -10);
        [Min(.01f)] public float followTime = .2f;
        [Range(0,1)] public float parallax = .55f;
        public float openingX = 2.5f;
        [Min(.1f)] public float gravity = 23f;
        [Min(.05f)] public float openingStride = 1.55f, walkStride = .9f, runStride = 1.35f;
    }
}
