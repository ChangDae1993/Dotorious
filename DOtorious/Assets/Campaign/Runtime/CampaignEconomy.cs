using System;
using System.Collections.Generic;
using JYW.Game.EventPlay;
using UnityEngine;

namespace Dotorious.Campaign
{
    [CreateAssetMenu(menuName="AllinOne/EventSO/장비 및 성장")]
    public sealed class CampaignEconomy : EventSO
    {
        [Header("성장과 전리품")]
        [Min(1)] public int firstLevelExperience = 16;
        [Min(0)] public int extraExperiencePerLevel = 9;
        [Min(1)] public int gearDropInterval = 3;
        [Min(0)] public int startingGold = 8;
        [Min(1)] public int healthPerPoint = 4;
        [Min(0)] public float speedPerPoint = 0.2f;
        public string[] gearNames = {
            "깍정이 모자", "나무껍질 허리띠", "떡갈 손목 보호대", "씨앗 목걸이",
            "눈꽃 모자", "서리 허리띠", "고드름 팔보호대", "빙정 목걸이",
            "버섯갓 모자", "포자 허리띠", "색동 팔보호대", "균사 목걸이",
            "산호 모자", "해류 허리띠", "조개 팔보호대", "물방울 목걸이",
            "황금 깍정이", "고목의 허리띠", "황동 팔보호대", "계절의 목걸이"
        };
        [Header("상점과 강화")]
        public string[] potionNames = { "산딸기 물약", "호박빛 수액", "바람 이슬" };
        public int[] potionPrices = { 7, 10, 10 };
        public int[] upgradeChance = { 100, 90, 75, 60, 40 };
        [Min(1)] public int upgradeBaseCost = 6;
        [Min(1)] public int effectSeconds = 15;
        [Min(0)] public int enemyGold = 3, goldPerChapter = 1, enemyXP = 5, xpPerChapter = 2;
        [Min(1)] public int bossGoldMultiplier = 3, bossXPMultiplier = 2, skillBasePrice = 10, gearBasePrice = 10;

        // Each key here is a genuine Presentation global. The startup EventSO supplies its value through
        // EventPlayManager; a removed entry uses the catalog default. Call on a runtime or editor clone.
        internal void ResolveRules(Func<string,int,int> whole, Func<string,float,float> real)
        {
            startingGold = Mathf.Max(0, whole("Campaign.Rules.StartingGold",startingGold));
            firstLevelExperience = Mathf.Max(1,whole("Campaign.Rules.LevelXP",firstLevelExperience));
            extraExperiencePerLevel = Mathf.Max(0,whole("Campaign.Rules.ExtraLevelXP",extraExperiencePerLevel));
            healthPerPoint = Mathf.Max(1,whole("Campaign.Rules.HealthPerPoint",healthPerPoint));
            speedPerPoint = Mathf.Max(0,real("Campaign.Rules.SpeedPerPoint",speedPerPoint));
            enemyGold = Mathf.Max(0,whole("Campaign.Rules.EnemyGold",enemyGold));
            goldPerChapter = Mathf.Max(0,whole("Campaign.Rules.GoldPerChapter",goldPerChapter));
            enemyXP = Mathf.Max(0,whole("Campaign.Rules.EnemyXP",enemyXP));
            xpPerChapter = Mathf.Max(0,whole("Campaign.Rules.XPPerChapter",xpPerChapter));
            bossGoldMultiplier = Mathf.Max(1,whole("Campaign.Rules.BossGoldMultiplier",bossGoldMultiplier));
            bossXPMultiplier = Mathf.Max(1,whole("Campaign.Rules.BossXPMultiplier",bossXPMultiplier));
            gearDropInterval = Mathf.Max(1,whole("Campaign.Rules.GearDropInterval",gearDropInterval));
            for (int i=0;i<potionPrices.Length;i++)
                potionPrices[i] = Mathf.Max(1,whole("Campaign.Rules.PotionPrice"+(i+1),potionPrices[i]));
            effectSeconds = Mathf.Max(1,whole("Campaign.Rules.PotionSeconds",effectSeconds));
            upgradeBaseCost = Mathf.Max(1,whole("Campaign.Rules.UpgradePrice",upgradeBaseCost));
            for (int i=0;i<upgradeChance.Length;i++)
                upgradeChance[i] = Mathf.Clamp(whole("Campaign.Rules.UpgradeChance"+(i+1),upgradeChance[i]),0,100);
            skillBasePrice = Mathf.Max(1,whole("Campaign.Rules.SkillPrice",skillBasePrice));
            gearBasePrice = Mathf.Max(1,whole("Campaign.Rules.GearPrice",gearBasePrice));
        }

        public EventSO.SetValueSubData[] DefaultRules()
        {
            var values = new List<EventSO.SetValueSubData>();
            ResolveRules((key,value) =>
            {
                values.Add(new EventSO.SetValueSubData { ValueName=key, valueType=EventSO.ValueType.Int, intValue=value });
                return value;
            },(key,value) =>
            {
                values.Add(new EventSO.SetValueSubData { ValueName=key, valueType=EventSO.ValueType.Float, floatValue=value });
                return value;
            });
            return values.ToArray();
        }
    }
}
