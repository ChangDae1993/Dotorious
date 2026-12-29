using System.Collections;
using UnityEngine;

namespace Dotorious.Campaign
{
    // The painted switch has a fixed foot and a steel arm. The hinge, not the
    // centre of the whole image, is the pivot for the pull.
    internal sealed class WaterwayMechanism : MonoBehaviour
    {
        private Sprite arm, collar, baseHalf;
        private Transform hinge;
        private AudioSource spring;

        public void Assemble(SpriteRenderer painting)
        {
            var art=painting.sprite;
            if(!art || art.name!="SwitchLever")return;
            var sheet=art.texture;
            float px=art.rect.width/336f;
            float unit=px/art.pixelsPerUnit;
            Sprite Piece(Rect region)
            {
                var rect=new Rect(art.rect.min+region.min*px,region.size*px);
                return Sprite.Create(sheet,rect,new Vector2(.5f,.5f),art.pixelsPerUnit,0,SpriteMeshType.FullRect);
            }
            Transform Part(string label, Sprite image, Transform parent, Vector2 at, int order)
            {
                var item=new GameObject(label).AddComponent<SpriteRenderer>();
                item.transform.SetParent(parent,false);
                item.transform.localPosition=at*unit;
                item.sprite=image;
                item.sortingOrder=order;
                return item.transform;
            }
            baseHalf=Piece(new Rect(199,0,137,156));
            arm=Piece(new Rect(0,156,183,184));
            collar=Piece(new Rect(88,156,95,70));
            int front=painting.sortingOrder+1;
            // Mirror the clean half of the mount over the painted joint.
            Part("Lever base",baseHalf,transform,new Vector2(68.25f,-92),front);
            Part("Lever base",baseHalf,transform,new Vector2(-68.25f,-92),front)
                .localScale=new Vector3(-1,1,1);
            hinge=new GameObject("Hinge").transform;
            hinge.SetParent(transform,false);
            hinge.localPosition=Vector3.down*(70*unit);
            Part("Lever arm",arm,hinge,new Vector2(-107.5f,148),front-1);
            Part("Stem",collar,hinge,new Vector2(-35.5f,55),front-1);
            painting.enabled=false;
            spring=gameObject.AddComponent<AudioSource>();
            spring.playOnAwake=false;
            spring.spatialBlend=0;
            spring.clip=Resources.Load<AudioClip>("Audio/Main/Portcullis");
        }

        public void Pull()
        {
            if(hinge) StartCoroutine(ThrowSwitch());
        }

        private IEnumerator ThrowSwitch()
        {
            const float duration=.34f;
            bool snap=false;
            // Overtravel a few degrees, then let the spring catch.
            for(float age=0;age<duration && hinge;age+=Time.deltaTime)
            {
                float t=age/duration;
                float angle=t<.73f ? Mathf.SmoothStep(0,-83,t/.73f) : Mathf.SmoothStep(-83,-76,(t-.73f)/.27f);
                hinge.localRotation=Quaternion.Euler(0,0,angle);
                if(t>.5f && !snap)
                {
                    snap=true;
                    if (spring.clip) spring.PlayOneShot(spring.clip,.66f);
                }
                yield return null;
            }
            if(hinge)hinge.localRotation=Quaternion.Euler(0,0,-76);
        }

        public static IEnumerator Lift(GameObject door)
        {
            if(!door)yield break;
            var face=door.GetComponent<SpriteRenderer>();
            var collider=door.GetComponent<BoxCollider2D>();
            if(collider)collider.enabled=false;
            if(!face || !face.sprite){door.SetActive(false);yield break;}
            // Only the shutter moves. A local mask clips it into the lintel so
            // it cannot emerge through the next walkable floor.
            var moving=new GameObject("Sliding door").AddComponent<SpriteRenderer>();
            moving.transform.SetParent(door.transform,false);
            moving.sprite=face.sprite;
            moving.sortingOrder=face.sortingOrder;
            moving.maskInteraction=SpriteMaskInteraction.VisibleInsideMask;
            var mask=new GameObject("Door opening").AddComponent<SpriteMask>();
            mask.transform.SetParent(door.transform,false);
            mask.sprite=face.sprite;
            mask.alphaCutoff=.05f;
            mask.isCustomRangeActive=true;
            mask.frontSortingOrder=face.sortingOrder+1;
            mask.backSortingOrder=face.sortingOrder-1;
            face.enabled=false;
            var motor=door.AddComponent<AudioSource>();
            motor.playOnAwake=false;
            motor.spatialBlend=0;
            var latch=Resources.Load<AudioClip>("Audio/Main/Portcullis");
            var clank=Resources.Load<AudioClip>("Audio/Main/MetalHit");
            float height=face.sprite.bounds.size.y;
            int tooth=-1;
            for(float elapsed=0; elapsed<.64f && moving; elapsed+=Time.deltaTime)
            {
                float t=elapsed/.64f;
                float lift=Mathf.SmoothStep(0,1,t);
                moving.transform.localPosition=Vector3.up*(height*lift);
                int index=(int)(t*4);
                if(index!=tooth && latch)
                {
                    motor.pitch=.55f+.125f*index;
                    motor.PlayOneShot(latch,.36f);
                    tooth=index;
                }
                yield return null;
            }
            if(!door)yield break;
            moving.enabled=false;
            mask.enabled=false;
            motor.pitch=.73f;
            if(clank)motor.PlayOneShot(clank,.29f);
            yield return new WaitForSeconds(.48f);
            if(door)door.SetActive(false);
        }

        private void OnDestroy()
        {
            if(arm)Destroy(arm);
            if(collar)Destroy(collar);
            if(baseHalf)Destroy(baseHalf);
        }
    }
}
