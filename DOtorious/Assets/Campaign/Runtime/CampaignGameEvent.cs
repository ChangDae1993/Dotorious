using System;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker;
using UnityEngine;

namespace Dotorious.Campaign
{
    [Serializable]
    public sealed class CampaignAilmentRule
    {
        public EnemySO enemy;
        public string effect;
        [Min(0)] public float seconds;
        [Min(0)] public float enragedSeconds;
        public bool attackOnly;
    }

    public enum CampaignMobilityKind { Burrow, Grapple }

    [Serializable]
    public sealed class CampaignMobilityPoint
    {
        public CampaignMobilityKind kind;
        public Vector2 position;
        [Tooltip("표식과 줄 끝의 표시 위치 보정. 사거리와 이동 경로는 그대로 유지")] public Vector2 markerOffset;
        [Tooltip("도착할 발밑의 월드 좌표")] public Vector2 destination;
        [Tooltip("후킹 중 바위 모서리를 지나는 발밑 좌표. (0, 0)이면 자동")] public Vector2 approach;
        [Range(0, 1), Tooltip("좁은 틈에서 몸을 모을 때의 너비 비율. 0은 평소 크기")] public float tuckWidth;
        [Tooltip("천장의 후킹 지점에서 공중으로 놓아주기")] public bool releaseInAir;
        [Tooltip("공중에서 놓인 직후 키를 유지하거나 다시 눌러 위쪽 덩굴로 이어 가기")] public bool chainOnHold;
    }

    [CreateAssetMenu(menuName="AllinOne/EventSO/캠페인 진행")]
    public sealed class CampaignGameEvent : EventSO
    {
        public string sceneName = "AcornCampaign";
        public string endingScene = "Dotorious_SB002_SB006";
        public string rootName = "도트의 여정";
        public string cameraName = "Main Camera";
        public string hudName = "CampaignHUD";
        public string cameraRigName="CampaignCameraFeel", satchelName="Satchel";
        public CampaignStage[] stages;
        public CampaignStage paralysisStage;
        public PlayerSO player;
        public GameObject playerPrefab;
        public EventSO fork, verdict, summitVerdict, trueEnding, darkEnding, badEnding;
        public CampaignEconomy economy;
        public EventSO economySetup, cameraSetup, impactSetup;
        public GameObject pausePrefab, tellPrefab;
        public Sprite[] inventoryIcons;
        public CampaignAilmentRule[] ailments;
        [Header("1장 지도")]
        public Sprite rewardSprite, leverDoorSprite, vaultDoorSprite, travelingKeeper;
        public GameObject burrowMarker, grappleMarker;
        public CampaignMobilityPoint[] mobilityPoints;
        public Vector2[] rewardPositions;
        [Min(1)] public int rewardGold = 12;
        public Vector2 leverDoorCenter, leverDoorSize, vaultDoorCenter, vaultDoorSize;
        public string tutorialBridgeName, midbossBridgeName;
        [Min(0)] public float gloveCooldownMultiplier=.88f;
    }
}
