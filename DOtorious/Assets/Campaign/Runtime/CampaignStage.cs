using System;
using JYW.Game.EventPlay;
using UnityEngine;
using JYW.Game.ObjectMaker;

namespace Dotorious.Campaign
{
    [Serializable]
    public sealed class CampaignEncounter
    {
        public EnemySO enemy;
        [HideInInspector] public GameObject prefab;
        public BossAttackRules special;
        public Vector2 position;
    }

    [Serializable]
    public sealed class CampaignDecoration
    {
        public Sprite sprite;
        public Vector2 position;
        public float scale;
    }

    public enum BossSignature { CrowDive, GunnerMine, BanditCharge, CaptainAlert, HeavyCharge, FortressRage }

    public enum StageRole { Journey, Retreat, MushroomFork, MushroomArena, Summit }

    [Serializable]
    public sealed class CampaignRouteSection
    {
        public bool enabled;
        public bool allowExitWithEnemies, interactToInvestigate, clearEnemiesBeforeClue;
        public bool burrowAvailable, unlockBurrowAtClue, grappleAvailable;
        public string objective, afterClueObjective;
        public string passageHint;
        public Vector2 hintPosition;
        [Min(0)] public float hintRadius;
        public bool seedKeeperFollows, keeperJoinsAfterClue, leverDoorClosed, midbossBridgeCollapsed;
        public bool openLeverAfterClue, collapseBridgeOnVictory, openVaultOnVictory;
        public EventSO beforeVerdict;
        [Min(.2f)] public float clueRadius = 2.6f;
        [Min(.2f)] public float exitRadius = 2.5f;
    }

    [Serializable]
    public sealed class BossAttackRules
    {
        public bool enabled;
        public BossSignature technique;
        [Min(.2f)] public float interval = 4;
        [Min(.1f)] public float warning = .42f;
        [Min(1)] public float dashSpeed = 8;
        public EnemySO reinforcement;
        public GameObject minePrefab;
        [Min(.2f)] public float fuse=1.65f;
        [Min(.1f)] public float radius=1.95f;
        [Min(1)] public int damage=2;
    }

    [CreateAssetMenu(menuName="AllinOne/EventSO/캠페인 구역")]
    public sealed class CampaignStage : EventSO
    {
        [Range(1, 5)] public int chapter;
        public string number;
        public string place;
        public GameObject terrain;
        public Sprite backdrop, clueSprite, gateSprite;
        public float width, terrainHeight;
        public Vector2 start, exit, clue;
        public string clueName;
        public bool boss, optionalClue, awardsGloves;
        public CampaignEncounter[] encounters;
        public CampaignDecoration[] decor;
        public EventSO arrival, investigation, victory;
        public EventSO bridgeCollapse;
        public bool faceLeftOnEntry;
        public bool skipArrivalOnRetry;
        public StageRole role;
        public bool keepClueVisible;
        [Min(.01f)] public float clueHeight=1.05f;
        public bool IsSummit => role == StageRole.Summit;
        public CampaignRouteSection routeSection = new CampaignRouteSection();
    }
}
