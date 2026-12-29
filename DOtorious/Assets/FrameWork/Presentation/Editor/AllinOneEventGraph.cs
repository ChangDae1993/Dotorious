using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Step = JYW.Game.EventPlay.EventSO.EventStep;
using Group = JYW.Game.EventPlay.EventSO.ConditionGroupData;
using Object = UnityEngine.Object;

public sealed partial class AllinOneEventGraph : VisualElement
{
    private readonly Canvas canvas;
    private EventSO document;
    private EventGraphDraft draft;
    private readonly Label message;
    private readonly ToolbarButton add;
    private readonly VisualElement settings;
    private readonly Dictionary<Step, Card> cards = new Dictionary<Step, Card>();
    private readonly HashSet<string> expanded = new HashSet<string>();
    private int row;
    private bool rebuilding;
    private PropertyField pendingTextField;
    private Object pendingTextOwner;
    internal bool HasPendingTextEdit => pendingTextOwner != null;

    public AllinOneEventGraph()
    {
        name = "event-node-editor";
        style.flexGrow = 1;
        var tools = new Toolbar();
        add = new ToolbarButton(() => NewNode()) { text = "노드 추가", name = "add-graph-node" };
        tools.Add(add);
        signalsButton = new ToolbarButton(() => { showSignals=!showSignals; ShowView(); }) { name="game-signals" };
        tools.Add(signalsButton);
        tools.Add(new ToolbarButton(() => canvas.FrameAll()) { text = "전체 보기" });
        tools.Add(new ToolbarButton(() => { settings.style.display = settings.style.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None; }) { text = "이벤트 설정" });
        Add(tools);
        settings = new VisualElement();
        settings.style.display = DisplayStyle.None; settings.style.maxHeight = 250;
        Add(settings);
        canvas = new Canvas(this) { name = "event-wires" };
        Add(canvas);
        signalView = new VisualElement { name="signal-routes" }; signalView.style.flexGrow=1; Add(signalView);
        message = new Label("출력 핀에서 다음 노드의 입력 핀으로 드래그하세요.");
        message.style.marginLeft=8; Add(message);
        RegisterCallback<AttachToPanelEvent>(_ => Undo.undoRedoPerformed += Reopen);
        RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            Undo.undoRedoPerformed -= Reopen;
            FlushTextEdit();
        });
    }

    public void Open(EventSO asset)
    {
        if (document == asset && canvas.childCount > 0 && (asset == null || canvas.nodes.Any())) return;
        FlushTextEdit();
        document = asset; expanded.Clear();
        draft = asset ? AssetDatabase.LoadAssetAtPath<EventGraphDraft>(DraftPath()) : null;
        showSignals = asset && (asset.Reactions?.Length ?? 0)>0 && (asset.ConditionSteps?.Length ?? 0)==0;
        ShowView();
        Rebuild(); settings.Clear();
        if (!asset) return;
        var scroll = new ScrollView(); settings.Add(scroll);
        var so = new SerializedObject(asset);
        var prop = so.GetIterator();
        for (bool first=true;prop.NextVisible(first);first=false)
        {
            if (prop.name == "Reactions" || (asset.GetType() != typeof(EventSO) &&
                asset.GetType().GetField(prop.name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null))
                Field(scroll,so,prop.propertyPath);
        }
    }

    private void Reopen()
    {
        if (!document) return;
        draft = AssetDatabase.LoadAssetAtPath<EventGraphDraft>(DraftPath());
        Rebuild();
        if(showSignals) DrawSignalRoute();
    }
    private string DraftPath() => "Assets/Editor/AllinOneGraphLayouts/" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(document)) + ".asset";
    private void Prepare(string operation)
    {
        if (!draft)
        {
            string path = DraftPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AssetDatabase.Refresh();
            draft = ScriptableObject.CreateInstance<EventGraphDraft>();
            AssetDatabase.CreateAsset(draft,path);
        }
        Undo.RegisterCompleteObjectUndo(new Object[]{document,draft},operation);
    }
    private void Commit(Object owner = null)
    {
        if (owner == null || owner == document)
        {
            EditorUtility.SetDirty(document);
            AssetDatabase.SaveAssetIfDirty(document);
        }
        if (draft && (owner == null || owner == draft))
        {
            EditorUtility.SetDirty(draft);
            AssetDatabase.SaveAssetIfDirty(draft);
        }
        schedule.Execute(Rebuild);
    }

    private sealed class Branch
    {
        public EventSO asset;
        public Step parent;
        public bool Conditional => parent == null ? asset.UseCondition : parent.EventExe != null && parent.EventExe.UseCondition;
        public Group[] Conditions => (parent == null ? asset.Conditions : parent.EventExe?.Conditions) ?? Array.Empty<Group>();
        private Step[] NativeSteps => (parent == null ? asset.ConditionSteps : parent.EventExe?.ConditionSteps) ?? Array.Empty<Step>();

        // SelectEventStep falls back only for slots absent from the modern array.
        private Step LegacyAt(int index, out string path)
        {
            path = null;
            if (parent != null || (!Conditional && index != 0)) return null;
            bool grouped = Conditional ? index < Conditions.Length : (asset.stepsGroups?.Length ?? 0) > 0;
            if (grouped)
            {
                if (index >= (asset.stepsGroups?.Length ?? 0)) return null;
                var group = asset.stepsGroups[index];
                if (group?.Steps == null || group.Steps.Length == 0) return null;
                path = "stepsGroups.Array.data[" + index + "].Steps.Array.data[0]";
                return group.Steps[0];
            }
            if (asset.elseSteps == null || asset.elseSteps.Length == 0) return null;
            path = "elseSteps.Array.data[0]";
            return asset.elseSteps[0];
        }

        public Step[] Steps
        {
            get
            {
                var stored = NativeSteps;
                if (parent != null) return stored;
                int count = Conditional ? Conditions.Length + 1 : 1;
                var resolved = stored;
                for (int i = stored.Length; i < count; ++i)
                {
                    var legacy = LegacyAt(i, out _);
                    if (legacy == null) continue;
                    Array.Resize(ref resolved, i + 1);
                    resolved[i] = legacy;
                }
                return resolved;
            }
        }

        public string PathAt(string prefix, int index)
        {
            if (index >= NativeSteps.Length && LegacyAt(index, out var legacyPath) != null) return legacyPath;
            return prefix + "ConditionSteps.Array.data[" + index + "]";
        }

        public void Set(bool conditional, Group[] groups, Step[] steps, bool enableExecution = false)
        {
            if (parent == null) { asset.UseCondition=conditional; asset.Conditions=groups; asset.ConditionSteps=steps; }
            else {
                if (parent.EventExe == null) parent.EventExe = new EventSO.EventExeData();
                if (enableExecution) parent.Flags.IsEventExe = true;
                parent.EventExe.UseCondition=conditional; parent.EventExe.Conditions=groups; parent.EventExe.ConditionSteps=steps;
            }
        }
    }
    private sealed class Socket
    {
        public Branch branch;
        public int index;
        public Step Target => index < branch.Steps.Length ? branch.Steps[index] : null;
        public void Assign(Step step)
        {
            var steps = branch.Steps;
            if (steps.Length <= index) Array.Resize(ref steps,index+1);
            steps[index]=step; branch.Set(branch.Conditional,branch.Conditions,steps, step != null);
        }
    }
    private sealed class Card : Node
    {
        public Step step;
        public Socket source;
        public string path, key;
        public Port input;
        public Action beginNaming;
    }
    private sealed class Canvas : GraphView
    {
        private readonly AllinOneEventGraph editor;
        private Card pressedTitle;
        private Vector2 pressPosition;
        public Canvas(AllinOneEventGraph owner)
        {
            editor=owner;
            style.flexGrow=1; style.minHeight=160;
            Insert(0,new GridBackground());
            SetupZoom(.18f,1.5f);
            this.AddManipulator(new ContentDragger()); this.AddManipulator(new SelectionDragger()); this.AddManipulator(new RectangleSelector());
            graphViewChanged=owner.Changed;
            RegisterCallback<PointerDownEvent>(OnTitlePress, TrickleDown.TrickleDown);
            RegisterCallback<PointerUpEvent>(OnTitleRelease, TrickleDown.TrickleDown);
            RegisterCallback<PointerCancelEvent>(_ => pressedTitle = null, TrickleDown.TrickleDown);
        }
        private void OnTitlePress(PointerDownEvent evt)
        {
            pressedTitle = null;
            if (evt.button != 0 || !(evt.target is VisualElement target)) return;
            var card = target as Card ?? target.GetFirstAncestorOfType<Card>();
            if (card?.beginNaming == null || !card.titleContainer.worldBound.Contains(evt.position)) return;
            pressedTitle = card;
            pressPosition = evt.position;
        }

        private void OnTitleRelease(PointerUpEvent evt)
        {
            var card = pressedTitle;
            pressedTitle = null;
            if (card == null || evt.button != 0 || ((Vector2)evt.position - pressPosition).sqrMagnitude > 16f) return;
            // SelectionDragger captures the release on the canvas. Let it finish before focusing the text field.
            card.schedule.Execute(() => card.beginNaming());
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            base.BuildContextualMenu(evt);
            if (!editor.document || evt.target is Port) return;
            var point = contentViewContainer.WorldToLocal(evt.mousePosition);
            evt.menu.AppendAction("노드 추가", _ => editor.NewNode(point));
        }
        public override List<Port> GetCompatiblePorts(Port start, NodeAdapter adapter)
        {
            return ports.ToList().Where(p=>{
                if(p.direction == start.direction || p.node==start.node) return false;
                var output = start.direction == Direction.Output ? start : p;
                var input = start.direction == Direction.Input ? start : p;
                var socket = output.userData as Socket;
                return socket != null && input.node is Card target && !AllinOneEventGraph.Contains(target.step,socket.branch.parent);
            }).ToList();
        }
    }

    private GraphViewChange Changed(GraphViewChange change)
    {
        if (rebuilding || !document) return change;
        if (change.edgesToCreate != null)
        {
            foreach (var edge in change.edgesToCreate.ToArray())
            {
                var socket = edge.output.userData as Socket;
                var node = edge.input.node as Card;
                if (socket == null || node?.step == null || ReferenceEquals(socket.Target,node.step)) continue;
                if (Contains(node.step,socket.branch.parent)) { message.text="자기 자신이나 앞선 단계로 연결할 수 없습니다."; continue; }
                Prepare("실행 노드 연결");
                Detach(node);
                SetAside(socket.Target);
                socket.Assign(node.step);
                Commit();
            }
            change.edgesToCreate.Clear();
        }
        if (change.elementsToRemove != null && change.elementsToRemove.Count>0)
        {
            var remove = change.elementsToRemove;
            Prepare("노드 또는 연결 해제");
            foreach (var edge in remove.OfType<Edge>())
            {
                var socket = edge.output?.userData as Socket;
                if (socket == null || socket.Target == null) continue;
                SetAside(socket.Target); socket.Assign(null);
            }
            foreach (var node in remove.OfType<Card>().Where(n=>n.step!=null))
            {
                Detach(node);
                if (node.step.EventExe?.ConditionSteps != null)
                    foreach (var child in node.step.EventExe.ConditionSteps) SetAside(child);
            }
            Commit();
        }
        if (change.movedElements != null)
        {
            var moved = change.movedElements.OfType<Card>().ToArray();
            if (moved.Length>0) {
                Prepare("노드 위치 변경");
                foreach (var n in moved) {
                    draft.positions.RemoveAll(p=>p.path==n.key);
                    draft.positions.Add(new EventGraphDraft.Placement{path=n.key,position=n.GetPosition().position});
                }
                EditorUtility.SetDirty(draft); AssetDatabase.SaveAssetIfDirty(draft);
            }
        }
        return change;
    }

    private static bool Contains(Step root, Step target)
    {
        if (root == null || target == null) return false;
        var stack = new Stack<Step>(); var seen = new HashSet<Step>(); stack.Push(root);
        while (stack.Count>0) {
            var step = stack.Pop(); if (!seen.Add(step)) continue;
            if (step == target) return true;
            if (step.EventExe?.ConditionSteps != null) foreach (var child in step.EventExe.ConditionSteps) if (child!=null) stack.Push(child);
        }
        return false;
    }
    private void Detach(Card node)
    {
        if (node.source != null && ReferenceEquals(node.source.Target,node.step)) node.source.Assign(null);
        draft.disconnected.Remove(node.step);
    }
    private void SetAside(Step step) { if (HasContent(step) && !draft.disconnected.Contains(step)) draft.disconnected.Add(step); }
    private static bool HasContent(Step root)
    {
        if (root == null) return false;
        var pending = new Stack<Step>();
        var seen = new HashSet<Step>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var step = pending.Pop();
            if (!seen.Add(step)) continue;
            if (!string.IsNullOrEmpty(step.GraphNodeTitle)) return true;
            if (step.Flags != null && typeof(EventSO.EventStepFlags).GetFields().Any(
                    f => f.FieldType == typeof(bool) && (bool)f.GetValue(step.Flags))) return true;
            if ((step.EventExe?.Conditions?.Length ?? 0) > 0) return true;
            if (step.EventExe?.ConditionSteps == null) continue;
            foreach (var child in step.EventExe.ConditionSteps) if (child != null) pending.Push(child);
        }
        return false;
    }

    private void Rebuild()
    {
        if (rebuilding) return;
        rebuilding=true;
        try {
            foreach (var e in canvas.graphElements.ToList()) canvas.RemoveElement(e);
            cards.Clear(); row=0; add.SetEnabled(document);
            if (!document) return;
            var main = new SerializedObject(document);
            var entry = MakeCard(null,null,"","start","시작",0,0);
            entry.capabilities &= ~Capabilities.Deletable;
            DrawBranches(entry,new Branch{asset=document},main,"",0);
            if (draft) {
                var serializedDraft = new SerializedObject(draft);
                for(int i=0;i<draft.disconnected.Count;i++)
                    if (HasContent(draft.disconnected[i]))
                        DrawStep(draft.disconnected[i],null,serializedDraft,"disconnected.Array.data["+i+"]",0,++row);
            }
        } finally { rebuilding=false; }
    }
    private Card MakeCard(Step step,Socket source,string path,string key,string caption,int depth,int index)
    {
        var n = new Card{step=step,source=source,path=path,key=key,title=caption};
        n.style.width=300; n.name="event-node-"+key;
        var position = new Vector2(28+depth*370,32+index*350);
        if (draft) { int i=draft.positions.FindIndex(p=>p.path==key); if (i>=0) position=draft.positions[i].position; }
        n.SetPosition(new Rect(position,new Vector2(300,180))); canvas.AddElement(n);
        if (step!=null) {
            n.input=n.InstantiatePort(Orientation.Horizontal,Direction.Input,Port.Capacity.Single,typeof(Step));
            n.input.portName="실행"; n.input.name="execution-input"; n.inputContainer.Add(n.input); cards.Add(step,n);
        }
        return n;
    }
    private Card DrawStep(Step step,Socket parent,SerializedObject serialized,string path,int depth,int index)
    {
        if (cards.TryGetValue(step,out var existing)) return existing;
        var actions = Actions.Where(a=>a.Enabled(step)).ToArray();
        string title = string.IsNullOrEmpty(step.GraphNodeTitle) ? "노드 " + (cards.Count + 1) : step.GraphNodeTitle;
        var n = MakeCard(step, parent, path, path, title, depth, index);
        AddTitleEditor(n, serialized.targetObject);
        var menu=new ToolbarMenu{text="+ 기능",name="node-actions"};
        foreach (var action in Actions.Where(a=>a.CanCreate && !a.Enabled(step)))
            menu.menu.AppendAction(action.Label, _ => {
                Undo.RegisterCompleteObjectUndo(serialized.targetObject, "단계 기능 추가");
                action.Set(step, true);
                Commit(serialized.targetObject);
            });
        n.extensionContainer.Add(menu);
        foreach (var action in actions) {
            var fold = new Foldout{text=action.Label,value=false};
            // Keep large, nested serialized objects unbound until the designer opens them.
            string propPath=path+"."+action.DataPath;
            void BindAction() {
                if (fold.contentContainer.childCount>0) return;
                var prop=serialized.FindProperty(propPath);
                if(prop!=null) Children(fold,serialized,prop);
                fold.Add(new Button(() => {
                    Undo.RegisterCompleteObjectUndo(serialized.targetObject, "단계 기능 끄기");
                    if (string.IsNullOrEmpty(step.GraphNodeTitle)) step.GraphNodeTitle = n.title;
                    action.Set(step, false);
                    Commit(serialized.targetObject);
                }) { text = "기능 끄기" });
            }
            fold.RegisterValueChangedCallback(e=>{ if(e.target!=fold) return; if(e.newValue){ expanded.Add(propPath); BindAction(); }else expanded.Remove(propPath); });
            n.extensionContainer.Add(fold);
            if(expanded.Contains(propPath) || (actions.Length==1 && (action.DataPath=="Wait" || action.DataPath=="Sound"))) {
                fold.SetValueWithoutNotify(true); BindAction();
            }
        }
        DrawBranches(n,new Branch{asset=document,parent=step},serialized,path+".EventExe.",depth);
        return n;
    }

    private static void AddTitleEditor(Card card, Object owner)
    {
        card.capabilities &= ~Capabilities.Collapsible;
        card.titleButtonContainer.style.display = DisplayStyle.None;
        var label = card.titleContainer.Q<Label>("title-label");
        label.tooltip = "클릭하여 이름 편집";
        var input = new TextField { name = "node-name-input", multiline = false };
        input.style.flexGrow = 1;
        input.style.display = DisplayStyle.None;
        card.titleContainer.Add(input);
        bool editing = false;

        void Finish(bool save)
        {
            if (!editing) return;
            editing = false;
            string value = input.value.Trim();
            if (save && value.Length > 0 && value != card.title)
            {
                Undo.RecordObject(owner, "노드 이름 변경");
                card.step.GraphNodeTitle = value;
                card.title = value;
                EditorUtility.SetDirty(owner);
                AssetDatabase.SaveAssetIfDirty(owner);
            }
            input.style.display = DisplayStyle.None;
            label.style.display = DisplayStyle.Flex;
        }

        card.beginNaming = () => {
            if (editing) return;
            editing = true;
            input.SetValueWithoutNotify(card.title);
            label.style.display = DisplayStyle.None;
            input.style.display = DisplayStyle.Flex;
            input.Focus();
            input.SelectAll();
        };
        input.RegisterCallback<FocusOutEvent>(_ => Finish(true));
        input.RegisterCallback<KeyDownEvent>(evt => {
            if (evt.keyCode == KeyCode.Escape || evt.keyCode == KeyCode.Return ||
                evt.keyCode == KeyCode.KeypadEnter || (evt.actionKey && evt.keyCode == KeyCode.S))
            {
                Finish(evt.keyCode != KeyCode.Escape);
                evt.StopPropagation();
            }
        }, TrickleDown.TrickleDown);
    }

    private void DrawBranches(Card card,Branch b,SerializedObject so,string prefix,int depth)
    {
        if (b.parent != null && (b.parent.Flags.IsEventExe || b.Conditions.Length > 0 || b.Steps.Any(HasContent)))
        {
            var enabled = new Toggle("다음 단계 실행") { name = "inline-execution-enabled" };
            enabled.SetValueWithoutNotify(b.parent.Flags.IsEventExe);
            enabled.RegisterValueChangedCallback(e =>
            {
                Prepare("다음 단계 실행 전환");
                b.parent.Flags.IsEventExe = e.newValue;
                Commit();
            });
            card.extensionContainer.Add(enabled);
            if (!b.parent.Flags.IsEventExe)
            {
                card.RefreshExpandedState();
                card.RefreshPorts();
                return;
            }
        }

        void AddCondition()
        {
            Prepare("조건 분기 추가");
            var groups = b.Conditions.ToList(); var steps=b.Steps.ToList();
            int index = groups.Count;
            while (steps.Count<index) steps.Add(null);
            groups.Add(new Group()); steps.Insert(index,null);
            b.Set(true,groups.ToArray(),steps.ToArray(),true); Commit();
        }
        card.extensionContainer.Add(new Button(AddCondition){text="+ 조건 분기",name="add-condition"});
        int count=b.Conditional ? b.Conditions.Length : 0;
        for(int i=0;i<Math.Max(count+1,b.Steps.Length);i++)
        {
            int index=i;
            if(i>count && !HasContent(b.Steps[i])) continue;
            if(i<count) {
                string path=prefix+"Conditions.Array.data["+i+"]";
                var group=so.FindProperty(path); if(group!=null) DrawCondition(card,so,group,b,index);
            }
            string label = i<count ? "조건 "+(i+1)+" 충족" : i==count ? (count>0?"그 외":"다음") : "비활성 분기 "+(i+1);
            var socket=new Socket{branch=b,index=i};
            var port=card.InstantiatePort(Orientation.Horizontal,Direction.Output,Port.Capacity.Single,typeof(Step));
            port.portName=label; port.name="execution-output-"+i; port.userData=socket; card.outputContainer.Add(port);
            var child=socket.Target; if(!HasContent(child)) continue;
            string childPath=b.PathAt(prefix, i);
            var node=DrawStep(child,socket,so,childPath,depth+1,i==0 ? row : ++row);
            canvas.AddElement(port.ConnectTo(node.input));
        }
        card.RefreshExpandedState(); card.RefreshPorts();
    }

    private void DrawCondition(Card card,SerializedObject so,SerializedProperty group,Branch owner,int index)
    {
        var box=new Foldout{text="조건 "+(index+1),value=true}; card.extensionContainer.Add(box);
        var checks=group.FindPropertyRelative("Checks");
        if (checks == null) { Children(box,so,group); return; }
        var select=new Button(){name="condition-kind"};
        box.Add(select);
        var choices=new VisualElement { name="condition-options" };
        choices.style.display=DisplayStyle.None; box.Add(choices);
        var conditionNames=new Dictionary<string,string>{
            {"CheckValue","변수 비교"},{"TimeCount","경과 시간"},{"CollisionAB","충돌"},{"ObjectState","오브젝트 상태"},
            {"Distance","거리"},{"InputKey","키 입력"},{"AnimatorState","애니메이션 상태"},{"SceneState","씬 상태"},{"CameraView","카메라 시야"}};
        string Caption(EventSO.ConditionChecks kind)=>conditionNames.TryGetValue(kind.ToString(),out var label)?label:kind.ToString();
        var options=Enum.GetValues(typeof(EventSO.ConditionChecks)).Cast<EventSO.ConditionChecks>()
            .Where(v=>(int)v>0 && (((int)v & ((int)v-1))==0)).ToArray();
        void RefreshCaption() {
            var names=options.Where(v=>(checks.intValue & (int)v)!=0).Select(Caption).ToArray();
            select.text="조건 종류  ·  "+(names.Length==0?"선택":string.Join(" + ",names))+"  ▾";
        }
        select.clicked+=()=>choices.style.display=choices.style.display==DisplayStyle.None?DisplayStyle.Flex:DisplayStyle.None;
        var fields=new VisualElement(); box.Add(fields);
        void Fill() {
            fields.Clear(); var flags=(EventSO.ConditionChecks)checks.intValue;
            var p=group.Copy(); var end=p.GetEndProperty();
            for(bool enter=true;p.NextVisible(enter)&&!SerializedProperty.EqualContents(p,end);enter=false) {
                string key=p.name=="Conditions"?"CheckValue":p.name.StartsWith("TimeCount")?"TimeCount":p.name.StartsWith("Collision")?"CollisionAB":p.name.StartsWith("ObjectState")?"ObjectState":p.name.StartsWith("Distance")?"Distance":p.name.StartsWith("Input")?"InputKey":p.name.StartsWith("Animator")?"AnimatorState":p.name.StartsWith("Scene")?"SceneState":p.name.StartsWith("Camera")?"CameraView":null;
                if(key!=null && Enum.TryParse(key,out EventSO.ConditionChecks flag) && (flags & flag)!=0) Field(fields,so,p.propertyPath);
            }
        }
        foreach(var kind in options) {
            var toggle=new Toggle(Caption(kind)){name="condition-option-"+kind};
            toggle.SetValueWithoutNotify((checks.intValue & (int)kind)!=0); choices.Add(toggle);
            toggle.RegisterValueChangedCallback(e=>{
                so.Update();
                checks.intValue=e.newValue?checks.intValue|(int)kind:checks.intValue & ~(int)kind;
                so.ApplyModifiedProperties();AssetDatabase.SaveAssetIfDirty(so.targetObject);
                RefreshCaption();Fill();
            });
        }
        RefreshCaption();
        Fill();
        if (owner.parent == null)
        {
            // Only root EventSO conditions start actions. WaitUntil and inline
            // branches must not advertise a contact action they cannot execute.
            var response = group.FindPropertyRelative("ContactEvent");
            var mode = group.FindPropertyRelative("CollisionMode");
            if (response != null && mode != null)
            {
                var action = new PropertyField(response, "접촉 시 실행 이벤트") { name = "graph-field-ContactEvent" };
                box.Add(action);
                action.BindProperty(response);
                action.RegisterCallback<SerializedPropertyChangeEvent>(_ => AssetDatabase.SaveAssetIfDirty(so.targetObject));
                void ShowForContact()
                {
                    bool visible = (checks.intValue & (int)EventSO.ConditionChecks.CollisionAB) != 0 &&
                                   mode.intValue == (int)EventSO.CollisionCheckMode.CurrentContact2D;
                    action.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                }
                box.TrackPropertyValue(mode, _ => ShowForContact());
                box.TrackPropertyValue(checks, _ => ShowForContact());
                ShowForContact();
            }
        }
        box.Add(new Button(()=>{
            Prepare("조건 분기 삭제");
            var groups=owner.Conditions.ToList(); var steps=owner.Steps.ToList();
            groups.RemoveAt(index);
            if(index<steps.Count){SetAside(steps[index]);steps.RemoveAt(index);}
            owner.Set(groups.Count>0,groups.ToArray(),steps.ToArray());Commit();
        }){text="조건 삭제"});
    }
    // The binding and Undo stay live. Only leaving this field commits to disk,
    // even when two input fields belong to the same EventSO.
    private void TrackTextEdit(PropertyField field, Object owner)
    {
        // UI Toolkit also sends property changes when binding or refreshing a field.
        if (!(field.focusController?.focusedElement is VisualElement active) ||
            (active != field && !field.Contains(active)) || !EditorUtility.IsDirty(owner)) return;
        pendingTextField = field;
        pendingTextOwner = owner;
    }

    internal void FlushTextEdit()
    {
        var owner = pendingTextOwner;
        pendingTextField = null;
        pendingTextOwner = null;
        if (owner && EditorUtility.IsDirty(owner)) AssetDatabase.SaveAssetIfDirty(owner);
    }

    private void Field(VisualElement host,SerializedObject so,string path)
    {
        var p=so.FindProperty(path); if(p==null)return;
        var field=new PropertyField(p, FieldNames.TryGetValue(p.name,out var label) ? label : p.displayName){name="graph-field-"+p.name}; host.Add(field); field.BindProperty(p);
        var owner = so.targetObject;
        if (p.propertyType == SerializedPropertyType.String)
        {
            field.RegisterCallback<SerializedPropertyChangeEvent>(_ => TrackTextEdit(field, owner));
            field.RegisterCallback<FocusOutEvent>(evt =>
            {
                if (pendingTextField != field) return;
                if (evt.relatedTarget is VisualElement next && (next == field || field.Contains(next))) return;
                FlushTextEdit();
            });
            field.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (pendingTextField == field) FlushTextEdit();
            });
        }
        else field.RegisterCallback<SerializedPropertyChangeEvent>(_ => AssetDatabase.SaveAssetIfDirty(owner));
    }
    private void Children(VisualElement host,SerializedObject so,SerializedProperty prop)
    {
        var p=prop.Copy(); var end=p.GetEndProperty();
        for(bool enter=true;p.NextVisible(enter)&&!SerializedProperty.EqualContents(p,end);enter=false) Field(host,so,p.propertyPath);
    }
    private string NextEmptyNodeName()
    {
        var names = new HashSet<string>();
        var visited = new HashSet<Step>();
        void Collect(Step step)
        {
            if (step == null || !visited.Add(step)) return;
            if (!string.IsNullOrEmpty(step.GraphNodeTitle)) names.Add(step.GraphNodeTitle);
            if (step.EventExe?.ConditionSteps != null)
                foreach (var child in step.EventExe.ConditionSteps) Collect(child);
        }
        foreach (var step in new Branch { asset = document }.Steps) Collect(step);
        foreach (var step in draft.disconnected) Collect(step);
        int number = 1;
        while (names.Contains("빈 노드 " + number)) number++;
        return "빈 노드 " + number;
    }

    private void NewNode(Vector2? location = null)
    {
        if (!document) return;
        Prepare("빈 노드 추가");
        var step = new Step { GraphNodeTitle = NextEmptyNodeName() };
        int i=draft.disconnected.Count;
        draft.disconnected.Add(step);
        var point = location ?? (canvas.ChangeCoordinatesTo(canvas.contentViewContainer, canvas.contentRect.center) - new Vector2(150, 16));
        if (!location.HasValue)
            while (cards.Values.Any(c => Vector2.Distance(c.GetPosition().position, point) < 34))
                point += new Vector2(28, 44);
        string path="disconnected.Array.data["+i+"]";
        draft.positions.RemoveAll(p=>p.path==path);
        draft.positions.Add(new EventGraphDraft.Placement{path=path,position=point});
        Commit(draft);
    }

    private static readonly Dictionary<string,string> FieldNames=new Dictionary<string,string> {
        {"TimeCountSeconds","경과 시간 (초)"},{"InputKeyCode","입력 키"},{"InputKeyState","키 상태"},{"CollisionObjectA","충돌 대상 A"},{"CollisionObjectB","충돌 대상 B"},{"CollisionMode","충돌 판정"},{"Conditions","변수 조건"},{"DistanceThreshold","거리 기준"},{"DistanceObjectA","거리 대상 A"},{"DistanceObjectB","거리 대상 B"},{"ObjectStateTarget","대상 오브젝트"},{"audioClip","오디오 클립"},{"volume","음량"},{"time","시작 지연 (초)"},{"isLoop","반복"},{"Duration","지속 시간 (초)"},{"WaitForCompletion","재생이 끝날 때까지 대기"},{"MinimumInterval","최소 재생 간격 (초)"},{"Reactions","게임 신호와 실행할 이벤트"},{"Channel","오디오 채널"},{"Prefab","프리팹"},{"Offset","오프셋"},{"FollowCaller","호출한 대상 따라가기"}
    };

    private sealed class ActionField
    {
        public FieldInfo groupFlag, groupData, localFlag, data;
        public string Label,DataPath;
        public bool CanCreate => groupFlag.Name=="IsJustText" || !groupFlag.IsDefined(typeof(HideInInspector),false);
        public bool Enabled(Step s)
        {
            if(s?.Flags==null || !(bool)groupFlag.GetValue(s.Flags))return false;
            if(localFlag==null)return true;
            var g=groupData.GetValue(s);return g!=null && (bool)localFlag.GetValue(g);
        }
        public void Set(Step step,bool value)
        {
            object target=step;
            if(localFlag!=null){
                target=groupData.GetValue(step);
                if(target==null){target=Activator.CreateInstance(groupData.FieldType);groupData.SetValue(step,target);}
                localFlag.SetValue(target,value);
                bool any=target.GetType().GetFields().Any(f=>f.FieldType==typeof(bool)&&f.Name.StartsWith("Is")&&(bool)f.GetValue(target));
                groupFlag.SetValue(step.Flags,any);
            } else groupFlag.SetValue(step.Flags,value);
            if(value && data.GetValue(target)==null) data.SetValue(target,Activator.CreateInstance(data.FieldType));
        }
    }
    private static readonly Dictionary<string,string> Names=new Dictionary<string,string>{
        {"Wait","대기"},{"Sound","소리"},{"ParticleEvent","파티클"},{"SetGlobals","변수 변경"},{"NormalSpeech","일반 대사"},{"SoftSpeech","시간제 대사"},{"HardSpeech","입력 대사"},{"PortraitSpeech","초상화 대사"},{"WaitUntilCondition","조건 대기"},{"Choice","선택지"},{"CameraShake","카메라 흔들기"},{"MoveObject","오브젝트 이동"},{"SceneChange","씬 전환"},{"Action","액션 호출"}};
    private static readonly ActionField[] Actions=Discover();
    private static ActionField[] Discover()
    {
        var result=new List<ActionField>();
        foreach(var flag in typeof(EventSO.EventStepFlags).GetFields().Where(f=>f.FieldType==typeof(bool)&&f.Name.StartsWith("Is")&&f.Name!="IsEventExe")){
            string k=flag.Name.Substring(2);
            string alias=k=="FadePlay"?"FadeInfo":k=="CursorVisible"?"Cursor":k;
            var data=typeof(Step).GetField(alias); if(data==null)continue;
            var inner=data.FieldType.GetFields().Where(f=>f.FieldType==typeof(bool)&&f.Name.StartsWith("Is")&&data.FieldType.GetField(f.Name.Substring(2))!=null).ToArray();
            bool group=k=="Speeches"||k=="Cameras"||k=="Objects"||k=="Scenes"||k=="Components"||k=="Transforms";
            if(group) foreach(var f in inner){
                var d=data.FieldType.GetField(f.Name.Substring(2)); result.Add(new ActionField{groupFlag=flag,groupData=data,localFlag=f,data=d,DataPath=k+"."+d.Name,Label=Names.TryGetValue(d.Name,out var n)?n:ObjectNames.NicifyVariableName(d.Name)});
            } else result.Add(new ActionField{groupFlag=flag,data=data,DataPath=data.Name,Label=Names.TryGetValue(data.Name,out var n)?n:ObjectNames.NicifyVariableName(data.Name)});
        }
        return result.OrderBy(a=>a.Label).ToArray();
    }
}
