using System.Collections;
using JYW.Game.ObjectMaker;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    internal sealed class BossEntrance
    {
        private readonly struct Print
        {
            public readonly string art, epithet, change;
            public readonly Color32 accent;
            public Print(string art, string epithet, string change, int rgb)
            {
                this.art=art; this.epithet=epithet; this.change=change;
                accent=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
            }
        }

        private static Print For(CampaignStage stage, string name) => stage.number switch
        {
            "1-0" => new("Machine","숲을 가르는 톱날","과열 분출",0xFF9839),
            "1-6" => new("Karaka","수로의 검은 날개","검은 깃비",0x82EDCE),
            "1-9" => new("Bluffin","씨앗 보관소의 주인","쌍폭탄",0xFFD064),
            "2-5" => new("Sabel","사슬을 두른 파수꾼","휘감는 뿌리",0xF7AC71),
            "2-10" when name.Contains("팔라로이드") => new("Phalloid","번개를 품은 포자","뇌전 지대",0xFFF067),
            "2-10" => new("Poison","공터를 물들인 독안개","독포자 낙하",0xEC85FF),
            "3-4" => new("Tan","골목의 화약 냄새","연쇄 폭격",0xFF9966),
            "3-6" => new("Ramka","야시장의 그림자","그림자 협공",0x8AF5C5),
            "4-2" => new("Skara","성벽 위의 눈","창병 일제 사격",0xFFD274),
            "4-4" => new("Doryama","철문을 지키는 거벽","대지 파쇄",0xFF875C),
            "4-6" => new("Ratatoskr","황혼의 쌍검","톱니바퀴 협공",0xFFA964),
            _ => default
        };

        private readonly RectTransform hud, banner;
        private readonly Text phase;
        private readonly CanvasGroup band;
        private readonly AudioSource effects;
        private readonly AudioClip opening, rage, blade;
        private readonly Font display;
        private EnemyActor2D subject;
        private bool heralded;
        private float stamp;
        private Print style;

        public BossEntrance(Transform hud, Font fallback)
        {
            this.hud=(RectTransform)hud;
            display=Resources.Load<Font>("Fonts/BlackHanSans-Regular");
            if (!display) display=fallback;
            opening=Resources.Load<AudioClip>("Audio/Main/BossInk");
            rage=Resources.Load<AudioClip>("Audio/Main/BreakFury");
            blade=Resources.Load<AudioClip>("Audio/Main/BladeRev");
            effects=hud.gameObject.AddComponent<AudioSource>();
            effects.spatialBlend=0;
            effects.playOnAwake=false;
            effects.priority=46;
            banner=Group(hud,"Second phase");
            banner.anchorMin=banner.anchorMax=new Vector2(.5f,1);
            banner.sizeDelta=new Vector2(462,60);
            band=banner.gameObject.AddComponent<CanvasGroup>();
            band.interactable=band.blocksRaycasts=false;
            CampaignInk.Add(banner,"Ink",CampaignInk.Shape.Brush,new Color32(37,13,28,233));
            phase=Words(banner,"Signature",30,TextAnchor.MiddleCenter);
            phase.rectTransform.anchoredPosition=new Vector2(-8,0);
            banner.gameObject.SetActive(false);
        }

        private static RectTransform Group(Transform parent,string name)
        {
            var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent,false);
            rect.anchorMin=Vector2.zero;
            rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            return rect;
        }

        private Text Words(Transform parent,string label,int size,TextAnchor anchor=TextAnchor.MiddleLeft)
        {
            var rect=Group(parent,label);
            var words=rect.gameObject.AddComponent<Text>();
            words.font=display;
            words.fontSize=size;
            words.alignment=anchor;
            words.horizontalOverflow=HorizontalWrapMode.Overflow;
            words.verticalOverflow=VerticalWrapMode.Overflow;
            words.raycastTarget=false;
            var shadow=rect.gameObject.AddComponent<Shadow>();
            shadow.effectColor=new Color32(11,9,18,236);
            shadow.effectDistance=new Vector2(2,-3);
            return words;
        }

        public void Bind(CampaignStage stage, EnemyActor2D boss)
        {
            subject=boss;
            style=boss ? For(stage,boss.Data.displayName) : default;
            heralded=false;
            stamp=-10;
            banner.gameObject.SetActive(false);
        }

        // This lives on the combat clock. No additional hit stop during the telegraph.
        public void Tick(bool busy)
        {
            if(!subject || subject.IsDead || busy)
            {
                if(banner.gameObject.activeSelf)banner.gameObject.SetActive(false);
                return;
            }
            if(!heralded && subject.PhaseNumber==2)
            {
                heralded=true;
                stamp=Time.time;
                if (rage) effects.PlayOneShot(rage,.54f);
                phase.text="2단계    /    "+style.change;
                phase.color=Color.Lerp(style.accent,Color.white,.23f);
            }
            float t=Time.time-stamp;
            bool on=t<1.36f;
            if(banner.gameObject.activeSelf!=on)banner.gameObject.SetActive(on);
            if(!on)return;
            float enter=Ease(t/.16f);
            float exit=Mathf.SmoothStep(0,1,(t-.98f)/.38f);
            float scale=Mathf.Min(1,(hud.rect.width-78)/480f);
            banner.localScale=Vector3.one*scale*(1+.24f*(1-enter));
            banner.anchoredPosition=new Vector2(100*(enter-1)-50*exit,
                (hud.rect.width>1330 ? -62f : -167f)+16*exit);
            band.alpha=enter*(1-exit);
        }

        private static float Ease(float t)
        {
            float q=1-Mathf.Clamp01(t);
            return 1-q*q*q;
        }

        public IEnumerator Reveal()
        {
            if(!subject || string.IsNullOrEmpty(style.art))yield break;
            var painting=Resources.Load<Sprite>("Art/CampaignCast/Entry"+style.art);
            if(!painting)yield break;
            var root=Group(hud,"Boss entrance");
            var opacity=root.gameObject.AddComponent<CanvasGroup>();
            opacity.interactable=opacity.blocksRaycasts=false;
            var dark=root.gameObject.AddComponent<Image>();
            dark.color=new Color32(10,9,20,255);
            dark.raycastTarget=false;
            var art=Group(root,"Illustration").gameObject.AddComponent<BossIllustration>();
            art.sprite=painting;
            art.raycastTarget=false;
            var photo=art.rectTransform;
            photo.pivot=new Vector2(.69f,.5f);
            CampaignInk.Add(root,"Side wash",CampaignInk.Shape.Wash,new Color32(6,6,18,219));
            var embers=CampaignInk.Add(root,"Splinters",CampaignInk.Shape.Embers,style.accent);
            var label=Group(root,"Nameplate");
            label.anchorMin=label.anchorMax=new Vector2(.065f,.47f);
            label.pivot=new Vector2(0,.5f);
            label.localRotation=Quaternion.Euler(0,0,4f);
            var ink=CampaignInk.Add(label,"Dry brush",CampaignInk.Shape.Brush,new Color32(18,12,21,218));
            var underline=CampaignInk.Add(label,"Pigment",CampaignInk.Shape.Brush,style.accent);
            underline.rectTransform.pivot=new Vector2(0,.5f);
            var tag=Words(label,"Epithet",38);
            tag.text=style.epithet;
            tag.color=style.accent;
            var heading=Words(label,"Name",100);
            heading.text=subject.Data.displayName;
            heading.color=new Color32(255,246,217,255);
            var cut=CampaignInk.Add(root,"Ink cut",CampaignInk.Shape.Wipe,new Color32(12,9,19,255));
            Vector2 previous=Vector2.zero;
            float span=0;
            bool sounded=false;
            const float end=2.12f;
            try
            {
                for(float t=0;t<end && subject && !subject.IsDead;t+=Mathf.Min(Time.unscaledDeltaTime,.08f))
                {
                    if(t>.45f && t<end-.25f && Keyboard.current!=null &&
                        (Keyboard.current.zKey.wasPressedThisFrame || Keyboard.current.xKey.wasPressedThisFrame))
                        t=end-.25f;
                    Vector2 screen=hud.rect.size;
                    float w=screen.x, h=screen.y;
                    if(screen!=previous)
                    {
                        previous=screen;
                        span=Mathf.Min(h,w*.62f);
                        heading.fontSize=Mathf.RoundToInt(span*.157f);
                        float ratio=heading.preferredWidth/(w*.445f);
                        if(ratio>1)heading.fontSize=Mathf.FloorToInt(heading.fontSize/ratio);
                        tag.fontSize=Mathf.RoundToInt(span*.047f);
                        label.sizeDelta=new Vector2(Mathf.Max(tag.preferredWidth,heading.preferredWidth)+.13f*span,span*.244f);
                        tag.rectTransform.anchoredPosition=new Vector2(2,.104f*span);
                        heading.rectTransform.anchoredPosition=new Vector2(0,-.005f*span);
                        ink.rectTransform.offsetMin=new Vector2(-.085f*span,.014f*span);
                        ink.rectTransform.offsetMax=new Vector2(.05f*span,-.012f*span);
                        var rule=underline.rectTransform;
                        rule.anchorMin=rule.anchorMax=new Vector2(0,.5f);
                        rule.anchoredPosition=new Vector2(-.042f*span,-.107f*span);
                        rule.sizeDelta=new Vector2(label.sizeDelta.x,span*.016f);
                    }
                    float arrive=Ease((t-.13f)/.16f);
                    float leave=Mathf.SmoothStep(0,1,(t-end+.25f)/.18f);
                    float kick=Mathf.Sin(Mathf.Clamp01((t-.19f)/.18f)*Mathf.PI);
                    opacity.alpha=Mathf.Clamp01(t/.09f)*(1-Mathf.Clamp01((t-end+.1f)/.1f));
                    cut.Animate(t<.48f ? Mathf.Clamp01((t-.03f)/.23f) : leave, t<.48f);
                    photo.localScale=Vector3.one*(1.055f+.18f*(1-Ease(t/.23f))-.046f*t/end+.016f*kick);
                    label.anchoredPosition=new Vector2((arrive-1)*w*.69f,0);
                    label.localScale=Vector3.one*(1+.066f*kick);
                    underline.rectTransform.localScale=new Vector3(Ease((t-.25f)/.24f),1,1);
                    embers.Animate(t*.68f);
                    if(!sounded && t>=.045f)
                    {
                        sounded=true;
                        if(opening)effects.PlayOneShot(opening,.61f);
                        if(style.art=="Machine" && blade)effects.PlayOneShot(blade,.53f);
                    }
                    yield return null;
                }
            }
            finally
            {
                if(root)
                {
                    root.gameObject.SetActive(false);
                    Object.Destroy(root.gameObject);
                }
            }
        }
    }
}
