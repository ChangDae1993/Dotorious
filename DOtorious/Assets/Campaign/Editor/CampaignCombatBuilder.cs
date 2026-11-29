using System.IO;
using System.Linq;
using JYW.Game.ObjectMaker;
using JYW.Game.ObjectMaker.Editor;
using UnityEditor;
using UnityEngine;

namespace Dotorious.Campaign
{
    public static class CampaignCombatBuilder
    {
        [MenuItem("Dotorious/Campaign/Bake Player Combat")]
        public static void Bake()
        {
            var definition = AssetDatabase.LoadAssetAtPath<ObjectDefinitionSO>(
                "Assets/Resources/2DObjectMaker/Definitions/AcornPlayer.asset");
            var result = ObjectMakerPrefabBuilder.Make(definition.Data, definition);
            var states = result.AnimatorController.layers[0].stateMachine.states;
            void Motion(int slot, int step, string clipName)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Resources/Art/AcornPlayer/Animations/" + clipName + ".anim");
                if (!clip) throw new FileNotFoundException(clipName);
                var state = states.Single(x => x.state.name == ObjectAnimatorGraph2D.PlayerAttackState(slot,step)).state;
                state.motion = clip;
                EditorUtility.SetDirty(state);
            }
            Motion(0, 1, "AcornCross");
            Motion(0, 2, "AcornUppercut");
            Motion(5, 0, "Attack_D");
            var prefab = PrefabUtility.LoadPrefabContents(result.PrefabPath);
            try
            {
                var shoes = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(
                    "Assets/Resources/Art/AcornPlayer/AcornShoes.physicsMaterial2D");
                if (!shoes) throw new FileNotFoundException("AcornShoes.physicsMaterial2D");
                prefab.GetComponent<CapsuleCollider2D>().sharedMaterial = shoes;
                PrefabUtility.SaveAsPrefabAsset(prefab, result.PrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
            ObjectMakerJson.ExportFile("Assets/Resources/2DObjectMaker/JSON/AcornPlayer.json",definition.Data);
            CampaignSatchelBuilder.BakeKeyboardUI();
            EditorUtility.SetDirty(result.AnimatorController);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
