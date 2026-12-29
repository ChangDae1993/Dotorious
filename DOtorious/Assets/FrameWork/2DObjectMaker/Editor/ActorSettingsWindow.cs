using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace JYW.Game.ObjectMaker.Editor
{
    // The prefab builder intentionally works on whole assets. This inspector edits the
    // serialized owner in place, including Prefab Mode, scene overrides and legacy SOs.
    public sealed class ActorSettingsWindow : EditorWindow
    {
        [SerializeField] private Object source;
        [SerializeField] private int section;
        private SerializedObject serialized;
        private Vector2 scroll;
        private bool resetFocus;
        public Object Target => source;
        private bool Player => ActorSettingsMenu.IsPlayer(source);
        private static readonly string[] PlayerTabs = { "기본 정보", "조작 · 기술", "피격 · 연출" };
        private static readonly string[] EnemyTabs = { "기본 정보", "행동 · 공격", "피격 · 연출" };

        internal static ActorSettingsWindow OpenTarget(Object target)
        {
            var window = GetWindow<ActorSettingsWindow>();
            if (window.source != target)
            {
                window.serialized?.Dispose();
                window.serialized = null;
                window.source = target;
                window.section = 0;
                window.scroll = Vector2.zero;
                window.resetFocus = true;
            }
            window.titleContent = new GUIContent(window.Player ? "플레이어 설정" : "적 설정");
            window.minSize = new Vector2(400, 350);
            window.Show();
            window.Focus();
            window.Repaint();
            return window;
        }

        private void OnEnable() => Undo.undoRedoPerformed += Repaint;
        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            serialized?.Dispose();
            serialized = null;
        }

        public SerializedProperty Settings
        {
            get
            {
                if (!source) return null;
                serialized ??= new SerializedObject(source);
                serialized.UpdateIfRequiredOrScript();
                return serialized.FindProperty(source is ObjectActor2D ? "embeddedData" : "data");
            }
        }

        private string Location()
        {
            if (source is ObjectDefinitionSO) return "공유 원본  ·  " + AssetDatabase.GetAssetPath(source);
            var actor = (ObjectActor2D)source;
            if (EditorUtility.IsPersistent(actor)) return "프리팹  ·  " + AssetDatabase.GetAssetPath(actor);
            var stage = PrefabStageUtility.GetPrefabStage(actor.gameObject);
            string owner = stage != null ? "프리팹 모드" : Application.isPlaying ? "재생 중" :
                PrefabUtility.IsPartOfPrefabInstance(actor) ? "씬 인스턴스" : "씬 오브젝트";
            return owner + "  ·  " + AnimationUtility.CalculateTransformPath(actor.transform, null);
        }

        private void OnGUI()
        {
            var data = Settings;
            if (data == null)
            {
                EditorGUILayout.HelpBox("대상이 사라졌습니다. 편집할 캐릭터를 우클릭해 다시 열어 주세요.", MessageType.Info);
                return;
            }
            if (resetFocus) { GUI.FocusControl(null); resetFocus = false; }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(Location(), EditorStyles.wordWrappedMiniLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField(source, source.GetType(), true);
                    if (GUILayout.Button("찾기", GUILayout.Width(52))) EditorGUIUtility.PingObject(source);
                }
            }
            int next = GUILayout.Toolbar(section, Player ? PlayerTabs : EnemyTabs);
            if (next != section) { section = next; scroll = Vector2.zero; GUI.FocusControl(null); }
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            using var locked = new EditorGUI.DisabledScope((source.hideFlags & HideFlags.NotEditable) != 0);
            void Field(string path, string label)
            {
                var property = data.FindPropertyRelative(path);
                if (property != null) EditorGUILayout.PropertyField(property, new GUIContent(label), true);
            }
            if (section == 0)
            {
                EditorGUILayout.LabelField("캐릭터", EditorStyles.boldLabel);
                Field("displayName", "이름");
                Field("objectId", "오브젝트 ID");
                Field("role", "역할");
                Field("firstAppearance", "첫 등장");
                Field("facesRightByDefault", "기본 방향 오른쪽");
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("능력치", EditorStyles.boldLabel);
                Field("core.maxHealth", "최대 체력");
                Field("core.attackPower", "공격력");
                Field("core.defense", "방어력");
                Field("core.moveSpeed", "이동 속도");
            }
            else if (section == 1 && Player)
            {
                EditorGUILayout.LabelField("이동", EditorStyles.boldLabel);
                Field("player.moveLeftKey", "왼쪽 이동");
                Field("player.moveRightKey", "오른쪽 이동");
                Field("player.runKey", "달리기");
                Field("player.runSpeedMultiplier", "달리기 속도 배율");
                Field("player.jumpKey", "점프");
                Field("player.jumpForce", "점프 힘");
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("전투", EditorStyles.boldLabel);
                Field("player.allowMovementDuringAttack", "공격 중 이동 허용");
                Field("player.attacks", "공격 · 기술");
                Field("player.combat", "전투 · 회피");
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("이동 기술", EditorStyles.boldLabel);
                Field("player.boardAbilityKey", "이동 기술 키");
                Field("player.grappleRange", "로프 사거리");
                Field("player.grappleSpeed", "로프 속도");
                Field("player.burrowRange", "땅굴 사거리");
                Field("player.burrowDuration", "땅굴 이동 시간");
                Field("player.burrowDepth", "땅굴 깊이");
                Field("player.burrowDamage", "땅굴 피해");
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("지면 · 중력", EditorStyles.boldLabel);
                Field("player.groundCheckRadius", "지면 감지 반경");
                Field("player.groundMask", "지면 레이어");
                Field("player.maxGroundAngle", "최대 경사각");
                Field("player.groundSnapDistance", "지면 밀착 거리");
                Field("player.gravityScale", "중력 배율");
                Field("player.fallGravityMultiplier", "낙하 중력 배율");
            }
            else if (section == 1)
            {
                Field("ai.useLegacyTuning", "기존 행동 설정 사용");
                Field("ai.rules", "행동 규칙");
                Field("movement", "이동");
                Field("detection", "감지");
                Field("chase", "추적");
                Field("attack", "공격 · 접촉 피해");
                if (source is EnemyActor2D)
                {
                    EditorGUILayout.PropertyField(serialized.FindProperty("specialAttack"), new GUIContent("특수 공격"), true);
                    EditorGUILayout.PropertyField(serialized.FindProperty("ailment"), new GUIContent("상태 이상"), true);
                }
            }
            else
            {
                Field("hit", "피격");
                Field("destruction", "사망 · 파괴");
                Field("previewSprite", "미리보기 이미지");
                Field("animatorController", "애니메이터");
                Field("motions", "모션");
                if (Player)
                {
                    Field("player.motion", "플레이어 모션");
                    Field("player.walkSound", "걷기 소리");
                    Field("player.runSound", "달리기 소리");
                    Field("player.jumpSound", "점프 소리");
                }
                Field("sceneSpawns", "씬 배치 규칙");
            }
            // SerializedProperty applies Undo and the exact prefab-instance overrides without
            // replacing the data, rebuilding a prefab, or overwriting unrelated references.
            serialized.ApplyModifiedProperties();
        }
    }
}
