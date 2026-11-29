using System;
using System.Linq;
using System.Collections.Generic;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public sealed partial class AllinOneEventGraph
{
    private readonly ToolbarButton signalsButton;
    private readonly VisualElement signalView;
    private int selectedSignal;
    private bool showSignals;
    private sealed class SignalCanvas : GraphView
    {
        public override List<Port> GetCompatiblePorts(Port start, NodeAdapter adapter)
        {
            return ports.ToList().Where(port => port.direction != start.direction &&
                (port.direction == Direction.Output || port.userData is EventSO)).ToList();
        }
    }
    private void ShowView()
    {
        canvas.style.display=showSignals?DisplayStyle.None:DisplayStyle.Flex;
        signalView.style.display=showSignals?DisplayStyle.Flex:DisplayStyle.None;
        signalsButton.text=showSignals?"실행 노드":"게임 신호";
        add.style.display=showSignals?DisplayStyle.None:DisplayStyle.Flex;
        if(showSignals) DrawSignalRoute();
    }
    private void SaveSignals()
    {
        EditorUtility.SetDirty(document);
        AssetDatabase.SaveAssetIfDirty(document);
        DrawSignalRoute();
    }
    private void DrawSignalRoute()
    {
        signalView.Clear();
        if(!document) return;
        var bindings=document.Reactions ?? Array.Empty<EventSO.ReactionBinding>();
        var bar=new Toolbar(); signalView.Add(bar);
        if(bindings.Length>0) {
            selectedSignal=Mathf.Clamp(selectedSignal,0,bindings.Length-1);
            var options=bindings.Select((b,i)=>(i+1)+". "+(b?.Signal??"새 신호")).ToList();
            var pick=new PopupField<string>(options,selectedSignal){name="select-signal"};
            pick.style.flexGrow=1; bar.Add(pick);
            pick.RegisterValueChangedCallback(e=>{selectedSignal=options.IndexOf(e.newValue);DrawSignalRoute();});
        }
        bar.Add(new ToolbarButton(()=>{
            Undo.RegisterCompleteObjectUndo(document,"게임 신호 추가");
            var rows=bindings.ToList();rows.Add(new EventSO.ReactionBinding{Signal="새 신호"});document.Reactions=rows.ToArray();
            selectedSignal=rows.Count-1;SaveSignals();
        }){text="+ 신호"});
        if(bindings.Length==0)return;
        bar.Add(new ToolbarButton(()=>{
            Undo.RegisterCompleteObjectUndo(document,"게임 신호 제거");document.Reactions=bindings.Where((b,i)=>i!=selectedSignal).ToArray();SaveSignals();
        }){text="신호 제거"});
        var graph=new SignalCanvas {name="signal-graph"};graph.style.flexGrow=1;graph.Insert(0,new GridBackground());
        graph.SetupZoom(.3f,1.4f);graph.AddManipulator(new ContentDragger());graph.AddManipulator(new SelectionDragger());signalView.Add(graph);
        var selected=bindings[selectedSignal];
        var so=new SerializedObject(document);string path="Reactions.Array.data["+selectedSignal+"]";
        var source=new Node{title="게임 신호"};source.style.width=270;source.SetPosition(new Rect(20,48,270,160));graph.AddElement(source);
        var output=source.InstantiatePort(Orientation.Horizontal,Direction.Output,Port.Capacity.Single,typeof(EventSO));
        output.portName="발생";source.outputContainer.Add(output);
        Field(source.extensionContainer,so,path+".Signal"); Field(source.extensionContainer,so,path+".MinimumInterval");
        void SetCue(EventSO value)
        {
            Undo.RecordObject(document,"신호 이벤트 연결");
            if(document.Reactions[selectedSignal]==null) document.Reactions[selectedSignal]=new EventSO.ReactionBinding();
            document.Reactions[selectedSignal].Cue=value;
            EditorUtility.SetDirty(document);
            AssetDatabase.SaveAssetIfDirty(document);
        }
        Node Target(EventSO candidate,Vector2 position,bool current)
        {
            var dest=new Node{title=current?"실행할 이벤트":"연결할 이벤트"};dest.style.width=270;
            dest.capabilities &= ~Capabilities.Deletable;
            dest.SetPosition(new Rect(position,new Vector2(270,160)));
            graph.AddElement(dest);
            var input=dest.InstantiatePort(Orientation.Horizontal,Direction.Input,Port.Capacity.Single,typeof(EventSO));
            input.userData=candidate;
            input.portName="실행";dest.inputContainer.Add(input);
            var field=new ObjectField("EventSO"){objectType=typeof(EventSO),allowSceneObjects=false,name="signal-event"};
            field.SetValueWithoutNotify(candidate);dest.extensionContainer.Add(field);
            field.RegisterValueChangedCallback(e=>{
                if(current) { SetCue(e.newValue as EventSO); DrawSignalRoute(); }
                else input.userData=e.newValue as EventSO;
            });
            if(candidate) {
                if(current) graph.AddElement(output.ConnectTo(input));
                dest.extensionContainer.Add(new Button(()=>{ if(field.value) AssetDatabase.OpenAsset(field.value); }){text="이 이벤트의 노드 열기"});
            }
            dest.RefreshExpandedState();dest.RefreshPorts();
            return dest;
        }
        source.capabilities &= ~Capabilities.Deletable;
        Target(selected?.Cue,new Vector2(350,48),true);
        graph.RegisterCallback<DragUpdatedEvent>(e=>{
            if(!DragAndDrop.objectReferences.OfType<EventSO>().Any()) return;
            DragAndDrop.visualMode=DragAndDropVisualMode.Link;e.StopPropagation();
        });
        graph.RegisterCallback<DragPerformEvent>(e=>{
            var candidate=DragAndDrop.objectReferences.OfType<EventSO>().FirstOrDefault();
            if(!candidate) return;
            DragAndDrop.AcceptDrag();
            var at=graph.contentViewContainer.WorldToLocal(e.mousePosition);
            Target(candidate,at,false);
            e.StopPropagation();
        });
        graph.graphViewChanged=change=>{
            if(change.elementsToRemove!=null && change.elementsToRemove.OfType<Edge>().Any())
                SetCue(null);
            if(change.edgesToCreate!=null) {
                foreach(var edge in change.edgesToCreate)
                    if(edge.input.userData is EventSO cue) SetCue(cue);
                if(change.edgesToCreate.Count>0) schedule.Execute(DrawSignalRoute);
            }
            return change;
        };
        source.RefreshExpandedState();source.RefreshPorts();
    }
}
