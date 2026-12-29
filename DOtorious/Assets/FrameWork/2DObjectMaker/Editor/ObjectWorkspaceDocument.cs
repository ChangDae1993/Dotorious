using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    /// <summary>Undo belongs to a draft document, never to the selected window or source asset.</summary>
    public sealed class ObjectWorkspaceDocument : ScriptableObject
    {
        public string Key;
        public string SourceGuid;
        public ObjectDefinitionSO Source; // Legacy drafts remain recoverable; prefab tabs do not import SOs.
        public GameObject Prefab;
        public bool PrefabAuthoring;
        public EnemyActor2D.SpecialAttackSettings SpecialAttack { get => Content.SpecialAttack; set => Content.SpecialAttack = value; }
        public string SpecialBaseline;
        public EnemyActor2D.InflictedAilment Ailment { get => Content.Ailment; set => Content.Ailment = value; }
        public string AilmentBaseline;
        public UnityEngine.Object SourceAsset => PrefabAuthoring ? (UnityEngine.Object)Prefab : Source;
        public GameObject GeneratedPrefab => PrefabAuthoring ? Prefab : Source != null ? Source.GeneratedPrefab : null;
        public ObjectDefinitionData SourceData => PrefabAuthoring ? Prefab != null ? Prefab.GetComponent<ObjectActor2D>()?.Data : null : Source != null ? Source.Data : null;
        public string ApplyBlocker => PrefabAuthoring ? ObjectPrefabCatalog.ApplyPrefabBlocker(Prefab) : ObjectPrefabCatalog.ApplyBlocker(Source);
        private static string SpecialSignature(EnemyActor2D.SpecialAttackSettings value)
        {
            if (value == null) return "";
            var clone = value.Clone(); clone.reinforcement = clone.minePrefab = null;
            return JsonUtility.ToJson(clone) + "|" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value.reinforcement)) +
                "|" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(value.minePrefab));
        }
        private string CurrentSpecialSource => SpecialSignature(Prefab != null ? Prefab.GetComponent<EnemyActor2D>()?.specialAttack : null);
        public ObjectWorkspaceDraft Content;
        public ObjectDefinitionData Data { get => Content.Data; set => Content.Data = value; }
        public string Baseline;
        public string SourceBaseline;
        public string Section = "identity";
        public int Index;
        public string Notice;
        public string UnresolvedJson;
        public bool HasUnresolvedReferences => !string.IsNullOrEmpty(UnresolvedJson);

        public string Title => string.IsNullOrWhiteSpace(Data?.displayName) ? "이름 없는 오브젝트" : Data.displayName;
        public bool IsDirty => string.IsNullOrEmpty(SourceGuid) || ObjectMakerJson.Export(Data) != Baseline || PrefabAuthoring && Data.kind == ObjectKind.Monster && (SpecialSignature(SpecialAttack) != SpecialBaseline || JsonUtility.ToJson(Ailment) != AilmentBaseline);
        public bool SourceMissing => !string.IsNullOrEmpty(SourceGuid) && SourceAsset == null;
        public bool HasConflict => SourceData != null && (ObjectMakerJson.Export(SourceData) != SourceBaseline || PrefabAuthoring && Data.kind == ObjectKind.Monster && (CurrentSpecialSource != SpecialBaseline || JsonUtility.ToJson(Prefab.GetComponent<EnemyActor2D>()?.ailment) != AilmentBaseline));

        public static ObjectWorkspaceDocument Create(ObjectDefinitionSO source, ObjectKind kind = ObjectKind.Monster)
        {
            var doc = CreateInstance<ObjectWorkspaceDocument>();
            doc.hideFlags = HideFlags.HideAndDontSave;
            doc.Content = CreateInstance<ObjectWorkspaceDraft>();
            doc.Content.hideFlags = HideFlags.HideAndDontSave & ~HideFlags.NotEditable;
            doc.Source = source;
            doc.SourceGuid = source == null ? "" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            doc.Key = source == null ? "new:" + Guid.NewGuid().ToString("N") : doc.SourceGuid;
            doc.Data = source == null ? ObjectDefinitionData.CreateSG001() : source.Data.Clone();
            if (source == null) { doc.Data.kind = kind; doc.Data.displayName = kind == ObjectKind.Player ? "New Player" : "New Monster"; }
            doc.Data.Sanitize();
            ObjectBehaviorCatalog.ImportLegacyTuning(doc.Data);
            doc.Baseline = ObjectMakerJson.Export(doc.Data);
            doc.SourceBaseline = source == null ? "" : ObjectMakerJson.Export(source.Data);
            return doc;
        }

        public static ObjectWorkspaceDocument CreatePrefab(GameObject source, ObjectKind kind = ObjectKind.Monster)
        {
            ObjectPrefabEntry entry = source != null ? ObjectPrefabCatalog.InspectEditablePrefab(source) : null;
            if (entry != null && !entry.Supported) throw new InvalidOperationException(entry.Problem);
            var doc = Create(null, entry != null ? entry.Kind : kind);
            doc.PrefabAuthoring = true; doc.Prefab = source;
            if (source == null && kind == ObjectKind.Player)
            {
                var controls = doc.Data.player;
                controls.moveLeftKey = UnityEngine.InputSystem.Key.LeftArrow;
                controls.moveRightKey = UnityEngine.InputSystem.Key.RightArrow;
                controls.jumpKey = UnityEngine.InputSystem.Key.C;
                controls.runKey = UnityEngine.InputSystem.Key.LeftShift;
                controls.attacks = new List<ObjectPlayerAttack>
                {
                    new ObjectPlayerAttack { displayName = "공격", key = UnityEngine.InputSystem.Key.Z },
                    new ObjectPlayerAttack { displayName = "던지기", key = UnityEngine.InputSystem.Key.X, pattern = ObjectPlayerAttackPattern.Projectile },
                    new ObjectPlayerAttack { displayName = "구르기", key = UnityEngine.InputSystem.Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0, inputDelaySeconds = 0, activeSeconds = .24f, recoverySeconds = .08f }
                };
                doc.Data.core.moveSpeed = 4;
                doc.Baseline = ObjectMakerJson.Export(doc.Data);
            }
            doc.SourceGuid = source ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source)) : "";
            if (source)
            {
                doc.Key = doc.SourceGuid; doc.Data = entry.Data.Clone(); ObjectMakerPrefabBuilder.CopyLegacyVisualSettings(doc.Data); doc.Data.Sanitize();
                doc.SourceBaseline = ObjectMakerJson.Export(entry.Data); doc.Baseline = ObjectMakerJson.Export(doc.Data);
                doc.SpecialAttack = source.GetComponent<EnemyActor2D>()?.specialAttack?.Clone() ?? new EnemyActor2D.SpecialAttackSettings();
            }
            doc.SpecialBaseline = SpecialSignature(source ? source.GetComponent<EnemyActor2D>()?.specialAttack : doc.SpecialAttack);
            doc.Ailment = source ? source.GetComponent<EnemyActor2D>()?.ailment?.Clone() ?? new EnemyActor2D.InflictedAilment() : new EnemyActor2D.InflictedAilment();
            doc.AilmentBaseline = JsonUtility.ToJson(doc.Ailment);
            return doc;
        }

        public void UsePrefabAuthoring()
        {
            if (Content) Content.hideFlags &= ~HideFlags.NotEditable;
            if (PrefabAuthoring) return;
            var prefab = Source != null ? Source.GeneratedPrefab : null;
            if (prefab && !ObjectPrefabCatalog.InspectEditablePrefab(prefab).Supported) prefab = null;
            PrefabAuthoring = true; Prefab = prefab; Source = null;
            SourceGuid = prefab ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab)) : "";
            SpecialAttack = prefab ? prefab.GetComponent<EnemyActor2D>()?.specialAttack?.Clone() ?? new EnemyActor2D.SpecialAttackSettings() : new EnemyActor2D.SpecialAttackSettings();
            SpecialBaseline = SpecialSignature(prefab ? prefab.GetComponent<EnemyActor2D>()?.specialAttack : SpecialAttack);
            Ailment = prefab ? prefab.GetComponent<EnemyActor2D>()?.ailment?.Clone() ?? new EnemyActor2D.InflictedAilment() : new EnemyActor2D.InflictedAilment();
            AilmentBaseline = JsonUtility.ToJson(Ailment);
            SourceBaseline = SourceData != null ? ObjectMakerJson.Export(SourceData) : "";
        }

        public void ReloadSource()
        {
            if (SourceData == null) return;
            Data = SourceData.Clone(); Data.Sanitize(); ObjectBehaviorCatalog.ImportLegacyTuning(Data);
            Baseline = ObjectMakerJson.Export(Data); SourceBaseline = ObjectMakerJson.Export(SourceData);
            if (PrefabAuthoring)
            { SpecialAttack = Prefab.GetComponent<EnemyActor2D>()?.specialAttack?.Clone() ?? new EnemyActor2D.SpecialAttackSettings(); SpecialBaseline = CurrentSpecialSource;
                Ailment = Prefab.GetComponent<EnemyActor2D>()?.ailment?.Clone() ?? new EnemyActor2D.InflictedAilment(); AilmentBaseline = JsonUtility.ToJson(Ailment); }
            UnresolvedJson = null; Notice = "프리팹을 다시 읽었습니다.";
        }

        private void OnDestroy()
        {
            if (Content == null) return;
            Undo.ClearUndo(Content);
            DestroyImmediate(Content);
        }

        public ObjectMakerBuildResult Apply()
        {
            if (HasUnresolvedReferences) throw new InvalidOperationException("복구하지 못한 에셋 참조가 있습니다. 에셋 복구 후 창을 다시 여세요. 원래 초안 JSON은 보존되어 있습니다.");
            if (SourceMissing) throw new InvalidOperationException("원본 프리팹을 찾을 수 없습니다. 초안을 JSON으로 내보내거나 원본 에셋을 복구하세요.");
            if (HasConflict) throw new InvalidOperationException("초안을 연 뒤 원본 프리팹이 변경되었습니다. 초안을 JSON으로 보관하고 ‘현재 초안 되돌리기’로 원본을 다시 읽으세요.");
            string blocker = ApplyBlocker;
            if (!string.IsNullOrEmpty(blocker)) throw new InvalidOperationException(blocker);
            ObjectMakerBuildResult result = PrefabAuthoring ? ObjectMakerPrefabBuilder.MakePrefab(Data, Prefab, SpecialAttack, Ailment) : ObjectMakerPrefabBuilder.Make(Data, Source);
            if (PrefabAuthoring)
            {
                Prefab = result.Prefab; SourceGuid = AssetDatabase.AssetPathToGUID(result.PrefabPath);
                ReloadSource(); Notice = "프리팹 저장 · " + result.PrefabPath;
                return result;
            }
            Source = result.Definition;
            SourceGuid = AssetDatabase.AssetPathToGUID(result.DefinitionPath);
            // Keep Key stable: open tabs and Undo history identify this draft, not the generated asset.
            Data = Source.Data.Clone();
            Data.Sanitize();
            Baseline = ObjectMakerJson.Export(Data);
            SourceBaseline = ObjectMakerJson.Export(Source.Data);
            Notice = "적용 완료 · " + result.PrefabPath;
            return result;
        }
    }

    /// <summary>Project-local recovery, including GUID/local-ID references across Editor restarts.</summary>
    public static class ObjectWorkspaceRecovery
    {
        [Serializable] public sealed class Snapshot
        {
            public int version = 1;
            public string activeObjectKey;
            public string activeEventGuid;
            public bool objectActive;
            public int workspaceArea;
            public string monsterKey, playerKey, eventSearch, monsterSearch, playerSearch;
            public List<string> eventGuids = new List<string>();
            public List<Record> objects = new List<Record>();
        }

        [Serializable] public sealed class Record
        {
            public string key, sourceGuid, json, baseline, sourceBaseline, section;
            public int index;
            public bool prefabAuthoring;
            public string specialJson, specialBaseline, reinforcementGuid, mineGuid, ailmentJson, ailmentBaseline;
        }

        public static string FilePath => Path.GetFullPath("UserSettings/AllinOneEditorSession.json");

        public static Record Capture(ObjectWorkspaceDocument doc) => new Record
        {
            key = doc.Key, sourceGuid = doc.SourceGuid, json = doc.HasUnresolvedReferences ? doc.UnresolvedJson : ObjectMakerJson.Export(doc.Data),
            baseline = doc.Baseline, sourceBaseline = doc.SourceBaseline, section = doc.Section, index = doc.Index,
            ailmentJson = JsonUtility.ToJson(doc.Ailment), ailmentBaseline = doc.AilmentBaseline,
            prefabAuthoring = doc.PrefabAuthoring, specialJson = JsonUtility.ToJson(doc.SpecialAttack), specialBaseline = doc.SpecialBaseline,
            reinforcementGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(doc.SpecialAttack?.reinforcement)),
            mineGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(doc.SpecialAttack?.minePrefab))
        };

        public static ObjectWorkspaceDocument Restore(Record record)
        {
            // Resolve everything before creating a live document. Invalid data leaves the recovery file intact.
            var data = ObjectMakerJson.RestoreDraft(record.json, out string[] warnings);
            var doc = ScriptableObject.CreateInstance<ObjectWorkspaceDocument>();
            doc.hideFlags = HideFlags.HideAndDontSave;
            doc.Content = ScriptableObject.CreateInstance<ObjectWorkspaceDraft>();
            doc.Content.hideFlags = HideFlags.HideAndDontSave & ~HideFlags.NotEditable;
            doc.Key = record.key; doc.SourceGuid = record.sourceGuid;
            doc.PrefabAuthoring = record.prefabAuthoring;
            string sourcePath = AssetDatabase.GUIDToAssetPath(record.sourceGuid ?? "");
            doc.Source = doc.PrefabAuthoring ? null : AssetDatabase.LoadAssetAtPath<ObjectDefinitionSO>(sourcePath);
            doc.Prefab = doc.PrefabAuthoring ? AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath) : null;
            doc.SpecialAttack = string.IsNullOrEmpty(record.specialJson) ? new EnemyActor2D.SpecialAttackSettings() : JsonUtility.FromJson<EnemyActor2D.SpecialAttackSettings>(record.specialJson);
            doc.SpecialAttack.reinforcement = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(record.reinforcementGuid ?? ""));
            doc.SpecialAttack.minePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(record.mineGuid ?? ""));
            doc.SpecialBaseline = record.specialBaseline;
            doc.Ailment = string.IsNullOrEmpty(record.ailmentJson) ? new EnemyActor2D.InflictedAilment() : JsonUtility.FromJson<EnemyActor2D.InflictedAilment>(record.ailmentJson);
            doc.AilmentBaseline = record.ailmentBaseline;
            doc.Data = data; doc.Baseline = record.baseline; doc.SourceBaseline = record.sourceBaseline;
            doc.Section = record.section ?? "identity"; doc.Index = record.index;
            doc.UnresolvedJson = warnings.Length > 0 ? record.json : null;
            doc.Notice = warnings.Length > 0 ? "복구 중 찾지 못한 참조: " + string.Join(", ", warnings) : "로컬 초안을 복구했습니다.";
            // Early v1 snapshots stored sprite arrays as session-local instance IDs. Reopen
            // a clean tab from its own asset. Never substitute the source for a user's edits.
            if (record.json == record.baseline && !doc.HasUnresolvedReferences && doc.SourceData != null &&
                !record.json.Contains(".visualFrames[") && data.player?.attacks != null &&
                data.player.attacks.Exists(a => a?.visualFrames?.Length > 0))
                doc.ReloadSource();
            return doc;
        }

        public static Snapshot Read(string path = null)
        {
            path = path ?? FilePath;
            if (!File.Exists(path)) return new Snapshot();
            Snapshot snapshot = JsonUtility.FromJson<Snapshot>(File.ReadAllText(path));
            if (snapshot == null || snapshot.version != 1 || snapshot.objects == null || snapshot.eventGuids == null)
                throw new FormatException("초안 복구 파일을 읽을 수 없습니다: " + path);
            return snapshot;
        }

        public static void Write(Snapshot snapshot, string path = null)
        {
            path = path ?? FilePath;
            string json = JsonUtility.ToJson(snapshot, true);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, json, new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
    }
}
