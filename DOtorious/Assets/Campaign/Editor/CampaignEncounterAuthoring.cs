using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using JYW.Game.ObjectMaker;

namespace Dotorious.Campaign.Editor
{
    internal static class CampaignEncounterAuthoring
    {
        internal static BossAttackRules Rules(string id)
        {
            BossSignature technique;
            switch(id)
            {
                case "Karaka":technique=BossSignature.CrowDive;break;
                case "Bluffin":technique=BossSignature.GunnerMine;break;
                case "Ramka":technique=BossSignature.BanditCharge;break;
                case "Skara":technique=BossSignature.CaptainAlert;break;
                case "Doryama":technique=BossSignature.HeavyCharge;break;
                case "Ratatoskr":technique=BossSignature.FortressRage;break;
                default:return null;
            }
            var special=new BossAttackRules { enabled=true };
            special.technique=technique;
            special.interval=technique==BossSignature.CaptainAlert?5.5f:technique==BossSignature.CrowDive?3.8f:4.25f;
            special.dashSpeed=technique==BossSignature.HeavyCharge?7.2f:8.2f;
            if(technique==BossSignature.CaptainAlert)
            {
                special.reinforcement=AssetDatabase.LoadAssetAtPath<EnemySO>("Assets/Resources/2DObjectMaker/Definitions/경계병 캡스트.asset");
                if(!special.reinforcement)throw new FileNotFoundException("Missing fortress sentry prefab.");
            }
            if(technique==BossSignature.GunnerMine)special.minePrefab=Mine();
            return special;
        }
        private static GameObject Mine()
        {
            if(!AssetDatabase.IsValidFolder("Assets/Campaign/Encounters")) AssetDatabase.CreateFolder("Assets/Campaign","Encounters");
            const string path="Assets/Campaign/Encounters/ClockworkMine.prefab";
            var cached=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(cached)return cached;
            var sprite=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/Art/Campaign/Objects/GearWisp.png");
            if(!sprite)throw new FileNotFoundException("Missing enchanted gear sprite.");
            var go=new GameObject("불량 폭탄",typeof(SpriteRenderer));
            try
            {
                var renderer=go.GetComponent<SpriteRenderer>();renderer.sprite=sprite;renderer.sortingOrder=9;
                return PrefabUtility.SaveAsPrefabAsset(go,path);
            }
            finally {UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}