using System.Collections.Generic;
using JYW.Game.ObjectMaker;
using UnityEditor;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignEnemyPacing
    {
        // Contact remains a threat on blades, shells and airborne constructs.
        // Other enemies have to commit to an actual attack before inflicting damage.
        private static readonly HashSet<string> ContactHazards = new HashSet<string>
            { "AxeSpider","EmberBeetle","RedBeetle","CapGuard","Faro","Timia" };
        internal static void Apply(ObjectDefinitionData data)
        {
            data.attack.contactDamage = ContactHazards.Contains(data.objectId) ? 1 : 0;
            if (data.core.maxHealth >= 10) return;
            foreach (var rule in data.ai.rules)
            {
                if (rule.when != ObjectAICondition.TargetWithinAttackRange) continue;
                switch (rule.settings.attackPattern)
                {
                    case ObjectAttackPattern.RapidCombo:
                    case ObjectAttackPattern.HitAndRun:
                        data.core.moveSpeed=2.35f;
                        rule.settings.prepareSeconds=.29f; rule.settings.recoverySeconds=.37f;
                        rule.settings.cooldownSeconds=1.35f; break;
                    case ObjectAttackPattern.HeavySmash:
                        data.core.moveSpeed=1.50f;
                        rule.settings.prepareSeconds=.51f; rule.settings.recoverySeconds=.84f; break;
                    case ObjectAttackPattern.Charge:
                    case ObjectAttackPattern.LeapStrike:
                        data.core.moveSpeed=1.95f;
                        rule.settings.prepareSeconds=.40f; rule.settings.recoverySeconds=.54f; break;
                    default:
                        data.core.moveSpeed=1.72f; break;
                }
            }
        }

        public static void Bake()
        {
            var seen = new HashSet<ObjectDefinitionSO>();
            foreach(var guid in AssetDatabase.FindAssets("t:CampaignStage",new[]{"Assets/Campaign/Stages"}))
            {
                var room=AssetDatabase.LoadAssetAtPath<CampaignStage>(AssetDatabase.GUIDToAssetPath(guid));
                foreach(var encounter in room.encounters)
                {
                    var definition=encounter.prefab.GetComponent<ObjectActor2D>().Definition;
                    if(!seen.Add(definition))continue;
                    Apply(definition.Data);
                    EditorUtility.SetDirty(definition);
                }
            }
            AssetDatabase.SaveAssets();
        }
    }
}
