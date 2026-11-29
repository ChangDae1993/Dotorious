using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JYW.Game.ObjectMaker;
using JYW.Game.ObjectMaker.Editor;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Dotorious.Campaign.Editor
{
    internal static class CampaignCreatures
    {
        private const string Art="Assets/Resources/Art/Campaign/Objects/";
        private const string Cast="Assets/Resources/Art/CampaignCast/";
        private static readonly Dictionary<string,GameObject> made=new Dictionary<string,GameObject>();
        internal static void Reset() { made.Clear(); }

        private readonly struct Role
        {
            internal readonly string title, sprite;
            internal readonly int hp;
            internal readonly ObjectAttackPattern attack;
            internal Role(string label,string art,int health,ObjectAttackPattern move)
            { title=label;sprite=art;hp=health;attack=move; }
        }

        internal static GameObject Make(string id)
        {
            if(made.TryGetValue(id,out var cached)) return cached;
            var role=Profile(id);
            bool boss=role.hp>=10;
            var data=new ObjectDefinitionData {objectId=id,displayName=role.title,
                firstAppearance=ChapterLabel(id),kind=ObjectKind.Monster,role=boss ? "보스" : "지역 몬스터",
                facesRightByDefault=!boss};
            data.core.maxHealth=role.hp;
            data.core.moveSpeed=id=="Skara"?2.9f:id=="Doryama"?1.05f:boss?1.55f:1.25f;
            data.attack.contactDamage=1; data.attack.attackDamage=boss?2:1;
            data.movement.groundMask=1<<15;
            data.detection.frontDistance=8; data.detection.rearDistance=5; data.detection.verticalRange=3.4f;
            bool ranged=role.attack==ObjectAttackPattern.SingleProjectile || role.attack==ObjectAttackPattern.TripleProjectile || role.attack==ObjectAttackPattern.SniperBeam;
            data.attack.attackRange=ranged?5.6f:role.attack==ObjectAttackPattern.Charge?3.2f:1.7f;
            data.ai.useLegacyTuning=false;
            foreach(var rule in data.ai.rules)
            {
                rule.settings.groundMask=1<<15;
                rule.settings.damage=data.attack.attackDamage;
                if(rule.when==ObjectAICondition.TargetDetected)
                {
                    rule.condition.frontDistance=8;rule.condition.rearDistance=5;rule.condition.verticalRange=3.4f;
                    rule.settings.followPattern=ranged ? ObjectAIFollowPattern.KeepAttackDistance : ObjectAIFollowPattern.Direct;
                }
                if (rule.when==ObjectAICondition.TargetWithinAttackRange)
                {
                    rule.settings.attackPattern=role.attack;
                    rule.condition.distance=rule.settings.attackRange=data.attack.attackRange;
                    rule.settings.prepareSeconds=boss?.6f:.45f;
                    rule.settings.recoverySeconds=boss?.75f:.55f;
                    rule.settings.hitboxHeight=boss?2.5f:1.7f;
                    rule.settings.projectileSpeed=boss?5.8f:4.6f;
                    rule.settings.cooldownSeconds=boss?1.2f:1.6f;
                    rule.effect=ranged?ObjectRuleEffect.MuzzleFlash:role.attack==ObjectAttackPattern.AreaPulse?ObjectRuleEffect.Shockwave:ObjectRuleEffect.SlashArc;
                }
            }
            if(id=="Ratatoskr" || id=="Santorini")
            {
                var phase=new ObjectAIRule { label="체력 절반 · 고속 연속 돌진",when=ObjectAICondition.LowHealth,action=ObjectAIAction.Attack,
                    effect=ObjectRuleEffect.DashTrail};
                phase.condition.healthRatio=.5f;
                phase.settings.attackPattern=ObjectAttackPattern.Charge;phase.settings.attackRange=5;phase.settings.damage=2;
                phase.settings.dashSpeedMultiplier=5;phase.settings.cooldownSeconds=1.15f;
                phase.settings.prepareSeconds=.45f;phase.settings.activeSeconds=.38f;
                data.ai.rules.Insert(2,phase);
            }
            var old=AssetDatabase.LoadAssetAtPath<ObjectDefinitionSO>(ObjectMakerPaths.GeneratedDefinitions+"/"+role.title+".asset");
            if(old && old.Data.objectId!=id) throw new InvalidOperationException("Existing object name is already used by "+old.Data.objectId);
            CampaignEnemyPacing.Apply(data);
            var result=ObjectMakerPrefabBuilder.Make(data,old);
            var sprite=AssetDatabase.LoadAssetAtPath<Sprite>((boss?Cast:Art)+role.sprite+".png");
            if(!sprite)throw new FileNotFoundException("Missing actor sprite "+role.sprite);
            var root=PrefabUtility.LoadPrefabContents(result.PrefabPath);
            try
            {
                var actor=root.GetComponent<ObjectActor2D>();
                var renderer=actor.SpriteRenderer;
                renderer.sprite=sprite; renderer.sortingOrder=8;
                float height=Mathf.Clamp(sprite.bounds.size.y,1,3.4f);
                var capsule=(CapsuleCollider2D)actor.BodyCollider;
                capsule.size=new Vector2(Mathf.Clamp(sprite.bounds.size.x*.58f,.6f,1.7f),height*.91f);
                renderer.transform.localPosition=new Vector3(0,-capsule.size.y*.5f-sprite.bounds.min.y,0);
                root.transform.Find("GroundProbe").localPosition=new Vector3(0,-capsule.size.y*.5f,0);
                PrefabUtility.SaveAsPrefabAsset(root,result.PrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            foreach(var item in result.AnimatorController.layers[0].stateMachine.states)
            {
                var state=item.state;
                string style=state.name.Contains("Hit")?"Hit":state.name.Contains("Attack")?"Strike":state.name.Contains("Follow")||state.name.Contains("Patrol")||state.name=="Walk"?"Stride":"Idle";
                state.motion=Motion(style);
            }
            EditorUtility.SetDirty(result.AnimatorController);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(result.PrefabPath);
            made[id]=prefab;
            return prefab;
        }

        private static AnimationClip Motion(string style)
        {
            const string folder="Assets/Campaign/Motions";
            string path=folder+"/"+style+".anim";
            var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if(clip)return clip;
            Directory.CreateDirectory(folder);
            float duration=style=="Idle"?.85f:style=="Stride"?.36f:.28f;
            float stretch=style=="Idle"?.025f:style=="Stride"?.065f:style=="Strike"?.13f:-.14f;
            clip=new AnimationClip{name=style,frameRate=24};
            foreach(var axis in new[]{"x","y"})
            {
                float delta=axis=="x"?stretch:-stretch;
                var curve=new AnimationCurve(new Keyframe(0,1),new Keyframe(duration*.48f,1+delta),new Keyframe(duration,1));
                clip.SetCurve("",typeof(Transform),"localScale."+axis,curve);
            }
            var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=style=="Idle"||style=="Stride";
            AnimationUtility.SetAnimationClipSettings(clip,settings);
            AssetDatabase.CreateAsset(clip,path);return clip;
        }
        private static string ChapterLabel(string id)
        {
            if(new[]{"WoodMachine","AxeSpider","EmberBeetle","SawBeaver","RedBeetle","Karaka","Bluffin","Machine"}.Contains(id))return "1 · 벌목된 숲";
            if(new[]{"Melti","CapGuard","Spout","DeepCap","Ambush","General","Mutant","Sabel","Poison","Phalloid"}.Contains(id))return "2 · 버섯의 숲";
            if(new[]{"Pouch","Scout","Porter","Cloak","Shade","Tan","Ramka"}.Contains(id))return "3 · 암상인의 길";
            return id=="Santorini"?"5 · 황혼 산":"4 · 중앙 요새";
        }
        private static Role Profile(string id)
        {
            switch(id)
            {
                case "WoodMachine":return new Role("다니맬라혼","WoodMachine",3,ObjectAttackPattern.ShortMelee);
                case "AxeSpider":return new Role("도끼거미","AxeSpider",3,ObjectAttackPattern.LeapStrike);
                case "EmberBeetle":return new Role("그을린 벌목충","EmberBeetle",3,ObjectAttackPattern.Charge);
                case "SawBeaver":return new Role("톱꼬리 비버","SawBeaver",4,ObjectAttackPattern.HeavySmash);
                case "RedBeetle":return new Role("붉은벌목충","EmberBeetle",4,ObjectAttackPattern.RapidCombo);
                case "Melti":return new Role("멜티포자버섯","Melti",3,ObjectAttackPattern.ShortMelee);
                case "CapGuard":return new Role("지압덮개버섯","CapGuard",4,ObjectAttackPattern.Charge);
                case "Spout":return new Role("분출장방버섯","Spout",3,ObjectAttackPattern.SingleProjectile);
                case "DeepCap":return new Role("깊은덮개버섯","CapGuard",5,ObjectAttackPattern.HitAndRun);
                case "General":return new Role("분출장군버섯","SporeScout",5,ObjectAttackPattern.AreaPulse);
                case "Ambush":return new Role("깊은숲 잠복버섯","Ambush",4,ObjectAttackPattern.LeapStrike);
                case "Mutant":return new Role("마법분출 변이체","MossScout",5,ObjectAttackPattern.TripleProjectile);
                case "Pouch":return new Role("주머니암상인","Pouch",4,ObjectAttackPattern.RapidCombo);
                case "Scout":return new Role("야시장 척후병","Scout",4,ObjectAttackPattern.Charge);
                case "Porter":return new Role("운송꾼 암상인","Porter",6,ObjectAttackPattern.HeavySmash);
                case "Cloak":return new Role("망토칼잡이","Cloak",5,ObjectAttackPattern.HitAndRun);
                case "Shade":return new Role("음영상인","Glider",5,ObjectAttackPattern.SingleProjectile);
                case "Capst":return new Role("경계병 캡스트","Capst",5,ObjectAttackPattern.ShortMelee);
                case "Scurro":return new Role("순찰병 스큐로","Scurro",5,ObjectAttackPattern.RapidCombo);
                case "Driom":return new Role("요새병 드리옴","Driom",7,ObjectAttackPattern.HeavySmash);
                case "Timia":return new Role("감시행정 티미아","Timia",5,ObjectAttackPattern.TripleProjectile);
                case "Faro":return new Role("돌격병 파로","Scurro",6,ObjectAttackPattern.Charge);
                case "Machine":return new Role("오일 수확 기계",id,10,ObjectAttackPattern.HeavySmash);
                case "Karaka":return new Role("카라카",id,14,ObjectAttackPattern.LeapStrike);
                case "Bluffin":return new Role("블러핀",id,18,ObjectAttackPattern.SingleProjectile);
                case "Sabel":return new Role("속박 사벨",id,17,ObjectAttackPattern.SingleProjectile);
                case "Poison":return new Role("독 사수 포이즌",id,21,ObjectAttackPattern.TripleProjectile);
                case "Phalloid":return new Role("마비 사수 팔라로이드",id,21,ObjectAttackPattern.TripleProjectile);
                case "Tan":return new Role("폭탄사수 탄",id,18,ObjectAttackPattern.Charge);
                case "Ramka":return new Role("람카",id,22,ObjectAttackPattern.HitAndRun);
                case "Skara":return new Role("스카라",id,19,ObjectAttackPattern.HitAndRun);
                case "Doryama":return new Role("도르야마",id,22,ObjectAttackPattern.HeavySmash);
                case "Ratatoskr":return new Role("라타토스크",id,28,ObjectAttackPattern.SniperBeam);
                case "Santorini":return new Role("산토리니",id,30,ObjectAttackPattern.AreaPulse);
                default:throw new ArgumentOutOfRangeException(nameof(id),id,"Unknown campaign enemy");
            }
        }
    }
}
