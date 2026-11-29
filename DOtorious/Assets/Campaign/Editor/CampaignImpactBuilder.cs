using System;
using System.Collections.Generic;
using Dotorious.Campaign;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignImpactBuilder
    {
        private const string Folder = "Assets/Campaign/Combat";
        private const string RulesFolder = "Assets/Resources/EventSO/Combat";
        private static readonly string[] Kinds = { "Light", "Heavy", "Finisher", "Hurt" };

        [MenuItem("Tools/Dotorious/Build Combat Impacts")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder(RulesFolder)) AssetDatabase.CreateFolder("Assets/Resources/EventSO", "Combat");
            var values = new List<EventSO.SetValueSubData>();
            float[] stops = { .025f, .043f, .069f, .036f };
            for (int i = 0; i < Kinds.Length; i++)
            {
                string kind = Kinds[i];
                values.Add(Float(kind + "Stop",stops[i]));
            }
            values.Add(Float("Interval", .026f));
            const string path = RulesFolder + "/ImpactRules.asset";
            if (!AssetDatabase.LoadAssetAtPath<EventSO>(path))
            {
                var cue = ScriptableObject.CreateInstance<EventSO>();
                cue.UseCondition = false;
                cue.ConditionSteps = new[] { new EventSO.EventStep {
                    Flags = new EventSO.EventStepFlags { IsSetGlobals = true },
                    SetGlobals = new EventSO.SetValueData { SetValues = values.ToArray() }
                }};
                AssetDatabase.CreateAsset(cue, path);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[AcornCampaign] Native AllinOne impact timing is ready.");
        }

        private static EventSO.SetValueSubData Float(string name, float value)
        {
            return new EventSO.SetValueSubData { ValueName = "Campaign.Impact." + name, valueType = EventSO.ValueType.Float, floatValue = value };
        }

    }
}
