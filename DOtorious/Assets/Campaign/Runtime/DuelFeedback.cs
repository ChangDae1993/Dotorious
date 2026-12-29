using JYW.Game.ObjectMaker;
using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // This readout belongs to the campaign canvas. Swap the actor binding on room changes
    // and retries without duplicating the labels, audio source or input listeners.
    internal sealed class DuelFeedback
    {
        private static readonly Color Mint = new Color32(120, 255, 218, 255);
        private static readonly Color Steel = new Color32(164, 203, 255, 255);
        private static readonly Color Amber = new Color32(255, 209, 123, 255);
        private static readonly Color Red = new Color32(255, 130, 88, 255);
        private static readonly Color Ink = new Color32(9, 20, 31, 231);
        private readonly Text chain, window;
        private readonly Image timeBar, plate, streak;
        private readonly AudioClip dodge, crack, sweep;
        private readonly AudioSource sfx;
        private PlayerActor2D hero;
        private int hits;
        private bool sawCounter, sawLauncher, wasExposed;
        private float chainUntil, pulse, lastCrack, started, exposureDuration;
        private int lastTenth;
        private string lastStatus, statusHint;

        public DuelFeedback(Text health, Text objective)
        {
            Text Caption(Transform parent, string name, int size, float width, float height, float x, float y)
            {
                var t = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow)).GetComponent<Text>();
                t.rectTransform.SetParent(parent, false);
                JourneyHud.Place(t.rectTransform,x,y,width,height);
                t.font=health.font;
                t.fontSize=size;
                t.alignment=TextAnchor.MiddleCenter;
                t.raycastTarget=false;
                t.GetComponent<Shadow>().effectDistance=new Vector2(1,-2);
                return t;
            }
            chain = Caption(health.transform.parent,"Hit chain",30,166,52,0,-152);
            chain.alignment=TextAnchor.MiddleLeft;
            streak=JourneyHud.Bar(chain.transform,"Chain time",3,-47,124,3,Amber);
            plate=JourneyHud.Bar(objective.transform.parent,"Attack window",64,-70,336,43,Ink);
            timeBar=JourneyHud.Bar(plate.transform,"Timing",0,-39,336,4,Red);
            window=Caption(plate.transform,"Opening",22,336,37,0,0);
            window.resizeTextForBestFit=true;
            window.resizeTextMinSize=16;
            window.resizeTextMaxSize=22;
            sfx=health.gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake=false;
            sfx.spatialBlend=0;
            sfx.priority=52;
            dodge=Resources.Load<AudioClip>("Audio/Main/LeafParry");
            crack=Resources.Load<AudioClip>("Audio/Main/OakBreak");
            sweep=Resources.Load<AudioClip>("Audio/Main/LiftSweep");
            Clear();
        }

        public void Bind(PlayerActor2D actor)
        {
            hero=actor;
            hero.StrikeStarted+=Swing;
            started=Time.time;
            lastCrack=-1;
        }
        public void Clear()
        {
            if(hero)hero.StrikeStarted-=Swing;
            hero=null;
            hits=0;
            wasExposed=false;
            if(chain)chain.gameObject.SetActive(false);
            if(plate)plate.gameObject.SetActive(false);
        }
        private void Swing(int index,int step,ObjectCombatMove move)
        {
            if(sweep && move is ObjectCombatMove.Launcher or ObjectCombatMove.AirStrike or ObjectCombatMove.Counter)
                sfx.PlayOneShot(sweep, move==ObjectCombatMove.AirStrike?.23f:.42f);
        }

        public void PerfectDodge()
        {
            sawCounter=true;
            if(dodge)sfx.PlayOneShot(dodge,.69f);
            if(hits>0)chainUntil=Time.time+1.25f;
        }
        public void Hit(ObjectActor2D target, ObjectDamageResult hit)
        {
            if (!hero) return;
            if (target==hero) { hits=0; return; }
            var move=hit.Request.Move;
            bool big=move==ObjectCombatMove.Counter || move==ObjectCombatMove.Plunge ||
                     hit.Request.Impact==ObjectImpactKind.Finisher;
            if(big && crack && Time.unscaledTime-lastCrack>.12f)
            {
                lastCrack=Time.unscaledTime;
                sfx.PlayOneShot(crack, move==ObjectCombatMove.Counter ? .65f : .46f);
            }
            hits=Time.time<chainUntil ? hits+1 : 1;
            chainUntil=Time.time+1.35f;
            pulse=Time.unscaledTime;
            chain.text=hits+"  HIT";
            chain.color=streak.color=hit.Guarded ? Steel : move==ObjectCombatMove.Counter ? Mint : hits>=8 ? Red : Amber;
        }

        private static string Warning(EnemyActor2D enemy) => enemy.TelegraphPattern switch
        {
            ObjectAttackPattern.HeavySmash => "내려찍기",
            ObjectAttackPattern.RapidCombo => "연속 공격",
            ObjectAttackPattern.Charge => "돌진",
            ObjectAttackPattern.LeapStrike => "도약 강습",
            ObjectAttackPattern.SingleProjectile => "사격",
            ObjectAttackPattern.TripleProjectile => "세 갈래 사격",
            ObjectAttackPattern.AreaPulse => "충격파",
            ObjectAttackPattern.HitAndRun => "기습",
            ObjectAttackPattern.SniperBeam => "조준 사격",
            ObjectAttackPattern.SelfDestruct => "폭발",
            ObjectAttackPattern.ShortMelee => "근접 공격",
            _ => "특수 공격"
        };

        private string StatusHint()
        {
            string effect = hero.Status.Effect;
            if (string.IsNullOrEmpty(effect)) return null;
            int tenth = Mathf.CeilToInt((hero.Status.Until - Time.time) * 10f);
            if (lastTenth == tenth && lastStatus == effect) return statusHint;
            lastStatus = effect;
            lastTenth = tenth;
            string label = effect switch
            {
                "혼란" => "혼란    ← 오른쪽 이동    → 왼쪽 이동",
                "마비" => "마비    잠시 움직일 수 없습니다",
                "중독" => "중독    매초 체력 감소",
                "속박" => "속박    피격 시 추가 피해",
                _ => null
            };
            return statusHint = label == null ? null : $"{label}    ·    {tenth / 10f:0.0}초";
        }

        public void Tick(EnemyActor2D boss,bool busy,CampaignStage stage,Text prompt)
        {
            bool play=!busy && hero && !hero.IsDead && (hero.ControlsEnabled || hero.Status.IsParalyzed);
            if (Time.time>=chainUntil) hits=0;
            bool combo=play && hits>=2;
            if(chain.gameObject.activeSelf!=combo)chain.gameObject.SetActive(combo);
            if(combo)
            {
                float size=1f+.23f*Mathf.Exp(-20f*(Time.unscaledTime-pulse));
                chain.transform.localScale=new Vector3(size,size,1);
                streak.transform.localScale=new Vector3(Mathf.Clamp01((chainUntil-Time.time)/1.35f),1,1);
            }
            bool duel=play && boss && !boss.IsDead;
            bool counter=play && hero.Combat.CounterReady;
            bool chase=play && hero.Combat.ChaseReady;
            // A buffered C can consume the opportunity before the HUD gets its first tick.
            if (chase || (play && hero.Combat.IsChasing)) sawLauncher=true;
            bool warn=duel && boss.IsTelegraphing;
            bool punish=duel && boss.IsExposed;
            if (punish && (!wasExposed || boss.ExposureRemaining > exposureDuration))
                exposureDuration = Mathf.Max(.01f, boss.ExposureRemaining);
            wasExposed = punish;
            bool show=counter||chase||warn||punish;
            if (plate.gameObject.activeSelf!=show)plate.gameObject.SetActive(show);
            if(!play)return;
            if(show)
            {
                string caption;
                float progress;
                Color tint;
                // A new boss wind-up must stay readable during a pending counter or aerial follow-up.
                if(warn)
                {
                    caption=(string.IsNullOrEmpty(boss.AttackCue) ? Warning(boss) : boss.AttackCue) +
                            (boss.GuardsFront ? "  ·  정면 방어" : "");
                    progress=boss.TelegraphProgress;
                    tint=progress>=.82f ? Amber : Red;
                }
                else if(counter) {caption="절묘한 회피   Z 반격";progress=hero.Combat.CounterRemaining/.85f;tint=Mint;}
                else if(chase){caption="C  공중 추격";progress=hero.Combat.ChaseRemainingFraction;tint=Amber;}
                else{caption="빈틈   피해 +1";progress=boss.ExposureRemaining/exposureDuration;tint=Mint;}
                if(window.text!=caption)window.text=caption;
                window.color=timeBar.color=tint;
                timeBar.transform.localScale=new Vector3(Mathf.Clamp01(progress),1,1);
            }
            // Short, contextual teaching beats. Never displace an interaction or a route hint.
            if(!string.IsNullOrEmpty(prompt.text)||!stage||hero.Mobility.IsTraveling)return;
            string status = StatusHint();
            if(status != null)prompt.text = status;
            else if(counter)return;
            else if(duel && boss.GuardsFront && !sawCounter)
                prompt.text="정면 방어 중    ·    강공으로 뚫거나 뒤로 돌아 공격";
            else if(chase && !duel)prompt.text="C  추격 점프    →    Z  공중 타격    →    ↓ Z  내려찍기";
            else if(stage.role==StageRole.Retreat && duel && !sawCounter && Time.time-started<13f)
                prompt.text="공격 직전 Shift를 짧게 눌러 회피    ·    Z  반격";
            else if((stage.number=="1-3" || stage.number=="2-1") && !sawLauncher && Time.time-started<9f)
                prompt.text="↑ Z  띄우기    →    C  추격 점프    →    ↓ Z  내려찍기";
        }
    }
}
