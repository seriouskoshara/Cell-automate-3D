using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    Vector2 rigScroll;
    bool rigPlay = true, previewAim = true, releaseHand, previewGround = true;
    bool expandLegs, expandArms, expandBreath;
    float previewSpeed = .55f, testLeft, testRight, previewPitch, testTime, testKick, testPhase;
    double rigClock;
    readonly Dictionary<int,Vector3> rigAngles = new Dictionary<int,Vector3>();
    float previewDrop;
    float reloadTime = -1;
    readonly Dictionary<int,Vector3> reloadAngles = new Dictionary<int,Vector3>();

    void DrawRigFloor()
    {
        if (!previewGround || model.rig == null || !model.rig.enabled) return;
        var rig=model.rig;
        var bounds=BlockModelActor.ModelBounds(model);
        float width=Mathf.Max(.2f,bounds.size.x*.5f);
        for (int i=0;i<2;i++)
        {
            var leg=i==0 ? rig.leftLeg : rig.rightLeg;
            if (!leg.Valid(model)) continue;
            float height=i==0 ? testLeft : testRight;
            Vector3 center=model.GetPart(leg.end).pivot;
            center.x=bounds.center.x+(i==0 ? -.5f : .5f)*width;
            center.y=bounds.min.y+height-.06f;
            DrawBox(center,new Vector3(width*.98f,.12f,bounds.size.z+rig.stride+1),
                i==0 ? new Color(.22f,.39f,.48f) : new Color(.25f,.46f,.40f));
        }
    }

    void TickRig()
    {
        double now = EditorApplication.timeSinceStartup;
        float dt = Mathf.Clamp((float)(now-rigClock),0,.05f);
        rigClock = now;
        if (!rigPlay && testKick <= .001f && reloadTime < 0) return;
        if (reloadTime >= 0)
        {
            reloadTime += dt;
            var reload = model.motions.Find(m => m.name == model.reloadClip);
            if (reload == null || reloadTime >= reload.duration) reloadTime = -1;
        }
        if (rigPlay)
        {
            testTime += dt;
            testPhase = Mathf.Repeat(testPhase + dt * previewSpeed * 1.8f,1);
        }
        testKick *= Mathf.Exp(-4*dt/Mathf.Max(.03f,model.rig.recovery));
        Repaint();
    }

    void PreviewRig()
    {
        string clip = !previewGround ? model.jumpClip : previewSpeed > 0 ? model.walkClip : model.idleClip;
        var motion = model.motions.Find(m => m.name == clip);
        rigAngles.Clear();
        motion?.Sample(model, testPhase*motion.duration, rigAngles);
        var input = new BlockRig.Input {
            time=testTime, phase=testPhase, speed=previewSpeed, direction=Vector3.forward,
            leftGround=testLeft, rightGround=testRight, grounded=previewGround, release=releaseHand,
            aim=previewAim ? 1 : 0, pitch=previewPitch, recoil=testKick
        };
        if (reloadTime >= 0)
        {
            var action = model.motions.Find(m => m.name == model.reloadClip);
            if (action != null)
            {
                action.Sample(model,reloadTime,reloadAngles);
                foreach (var pair in reloadAngles)
                    if (!model.rig.IsLeg(pair.Key)) rigAngles[pair.Key] = pair.Value;
                float weight = 0, last = 0, goal = 0;
                foreach (var marker in action.events)
                {
                    if (marker.time > reloadTime) break;
                    weight = Mathf.MoveTowards(weight,goal,(marker.time-last)*7);
                    last = marker.time;
                    if (marker.name == model.rig.releaseEvent) goal = 1;
                    if (marker.name == model.rig.grabEvent) goal = 0;
                }
                input.releaseWeight = Mathf.MoveTowards(weight,goal,(reloadTime-last)*7);
            }
        }
        previewDrop = model.rig.Evaluate(model,rigAngles,input);
        var translation = Matrix4x4.Translate(Vector3.up*previewDrop);
        poses[0] = translation;
        foreach (var part in model.parts) poses[part.id] = translation*model.JointPose(part.id,rigAngles);
    }

    int RigPart(string label, int id)
    {
        var labels = new List<string>{"Нет"};
        int index=0;
        foreach (var p in model.parts)
        {
            labels.Add(p.name+" #"+p.id);
            if (p.id==id) index=labels.Count-1;
        }
        int next=EditorGUILayout.Popup(label,index,labels.ToArray());
        return next==0 ? 0 : model.parts[next-1].id;
    }

    BlockRig.Chain Limb(string title, BlockRig.Chain chain, bool arm)
    {
        GUILayout.Label(title,EditorStyles.boldLabel);
        chain.upper=RigPart(arm ? "Плечо" : "Бедро",chain.upper);
        chain.middle=RigPart(arm ? "Предплечье" : "Голень",chain.middle);
        chain.end=RigPart(arm ? "Кисть" : "Стопа",chain.end);
        if (!chain.Valid(model))
            EditorGUILayout.HelpBox("Нужны три детали подряд в дереве с разными центрами вращения.",MessageType.Warning);
        return chain;
    }

    static string SocketChoice(string title, BlockModel source, int owner, string key)
    {
        var labels = new List<string> { "Нет" };
        var keys = new List<string> { "" };
        int index=0;
        foreach (var p in source.attachments)
        {
            if (owner >= 0 && p.partId != owner) continue;
            if (key==p.name || (!string.IsNullOrEmpty(p.key) && key==p.key)) index=labels.Count;
            labels.Add(p.name);
            keys.Add(string.IsNullOrEmpty(p.key) ? p.name : p.key);
        }
        int next=EditorGUILayout.Popup(title,index,labels.ToArray());
        return next==index ? key : keys[next];
    }

    void RigControls()
    {
        rigScroll=GUILayout.BeginScrollView(rigScroll);
        EditorGUIUtility.labelWidth=112;
        if (model.rig==null) model.rig = new BlockRig();
        var r=model.rig;
        bool enable=EditorGUILayout.ToggleLeft("Включить процедурные движения",r.enabled,EditorStyles.boldLabel);
        if (enable!=r.enabled) { RecordModel("Процедурные движения"); r.enabled=enable; }
        GUILayout.BeginVertical(EditorStyles.helpBox);
        GUILayout.Label("Проверка без сохранения",EditorStyles.boldLabel);
        GUILayout.BeginHorizontal();
        rigPlay=GUILayout.Toggle(rigPlay,"Движение");
        previewGround=GUILayout.Toggle(previewGround,"На земле");
        GUILayout.EndHorizontal();
        previewSpeed=EditorGUILayout.Slider("Ходьба",previewSpeed,0,1);
        if (!rigPlay) testPhase=EditorGUILayout.Slider("Фаза шага",testPhase,0,1);
        testLeft=EditorGUILayout.Slider("Под левой",testLeft,-r.probe,r.probe);
        testRight=EditorGUILayout.Slider("Под правой",testRight,-r.probe,r.probe);
        GUILayout.BeginHorizontal();
        previewAim=GUILayout.Toggle(previewAim,"Прицел");
        releaseHand=GUILayout.Toggle(releaseHand,"Отпустить цевьё");
        GUILayout.EndHorizontal();
        previewPitch=EditorGUILayout.Slider("Прицел, °",previewPitch,-75,75);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Отдача")) testKick=1;
        if (GUILayout.Button("Ровный пол")) testLeft=testRight=0;
        GUILayout.EndHorizontal();
        using (new EditorGUI.DisabledScope(!model.motions.Exists(m => m.name == model.reloadClip && !m.loop)))
            if (GUILayout.Button(reloadTime >= 0 ? "Остановить перезарядку" : "Проверить перезарядку"))
                reloadTime = reloadTime >= 0 ? -1 : 0;
        GUILayout.EndVertical();
        if (!r.enabled) EditorGUILayout.HelpBox("Сейчас видны только ключевые кадры. Для примера выберите «Создать механика» ниже.",MessageType.Info);
        if (GUILayout.Button("Создать механика с настройками")) ExampleAsset();
        GUILayout.Space(6);
        GUILayout.Label("Параметры модели",EditorStyles.boldLabel);
        var edited=r.Copy();
        EditorGUI.BeginChangeCheck();
        edited.spine=RigPart("Туловище",r.spine);
        edited.head=RigPart("Голова",r.head);
        expandLegs=EditorGUILayout.Foldout(expandLegs,"Стопы и шаг",true);
        if (expandLegs)
        {
            edited.leftLeg=Limb("Левая нога",r.leftLeg,false);
            edited.rightLeg=Limb("Правая нога",r.rightLeg,false);
            edited.stride=EditorGUILayout.Slider("Длина шага",r.stride,.2f,8);
            edited.lift=EditorGUILayout.Slider("Подъём стопы",r.lift,0,3);
            edited.probe=EditorGUILayout.Slider("Поиск опоры",r.probe,.1f,5);
            edited.footWeight=EditorGUILayout.Slider("Влияние IK",r.footWeight,0,1);
        }
        expandArms=EditorGUILayout.Foldout(expandArms,"Руки и точки хвата",true);
        if (expandArms)
        {
            edited.rightArm=Limb("Правая рука",r.rightArm,true);
            edited.leftArm=Limb("Левая рука",r.leftArm,true);
            edited.primary=SocketChoice("Правый хват",model,edited.rightArm.end,r.primary);
            var main=edited.MainPoint(model);
            if (main!=null && main.mounted)
                edited.support=SocketChoice("Цевьё",main.mounted,-1,r.support);
            else GUILayout.Label("Закрепите оружие на правой кисти во вкладке «Суставы».",EditorStyles.wordWrappedLabel);
            edited.hold=EditorGUILayout.Vector3Field("Хват относительно центра плеч",r.hold);
            edited.handWeight=EditorGUILayout.Slider("Влияние IK",r.handWeight,0,1);
            edited.releaseEvent=EditorGUILayout.DelayedTextField("Отпустить",r.releaseEvent);
            edited.grabEvent=EditorGUILayout.DelayedTextField("Взяться",r.grabEvent);
        }
        expandBreath=EditorGUILayout.Foldout(expandBreath,"Дыхание, качание и отдача",true);
        if (expandBreath)
        {
            edited.breath=EditorGUILayout.Slider("Дыхание, °",r.breath,0,8);
            edited.sway=EditorGUILayout.Slider("Качание, °",r.sway,0,12);
            edited.kick=EditorGUILayout.Slider("Отдача, °",r.kick,0,25);
            edited.recovery=EditorGUILayout.Slider("Возврат, с",r.recovery,.03f,1);
        }
        if (EditorGUI.EndChangeCheck())
        {
            RecordModel("Настройка движения");
            model.rig=edited;
        }
        GUILayout.EndScrollView();
    }
}
