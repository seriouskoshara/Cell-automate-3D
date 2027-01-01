#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using V=UnityEngine.Vector3;

// An opt-in editor experiment. Both meshes use the very same pose and camera.
public sealed class M2AnatomyWindow : EditorWindow
{
    static readonly string[] Poses={"Шаг","На опорах","До переворота"};
    static readonly string[] Modes={"Оболочка","Грани 1/16","Анатомия","Игра"};
    readonly Dictionary<int,Matrix4x4> transforms=new();
    readonly ModelPreview[] views={new(),new(),null};
    readonly List<(int part,Mesh original,Mesh detailed)> meshes=new();
    List<Mesh>[] surfaces;
    readonly Dictionary<int,Matrix4x4>[] poses={new(),new(),new()};
    int pose,mode=3;
    float yaw=244,pitch=16,zoom=1;
    Vector2 pan;

    [MenuItem("Tools/Cell Automate 3D/М2 — четыре ноги на спине")]
    static void Open()
    {
        var window=GetWindow<M2AnatomyWindow>("М2 · Сравнение");
        window.minSize=new Vector2(790,380);
        window.Show();
    }

    // Sample one gait, including the initial flip, from the unmodified model.
    // The viewer never advances the two sides independently.
    internal static void Capture(BlockModel model,GrowthBody body,Dictionary<int,Matrix4x4>[] samples)
    {
        var arena=new GrowthArena();
        var motor=GrowthMotor.Assess(body);
        var angles=new Dictionary<int,V>();
        arena.Reset();
        try
        {
            foreach(var p in model.parts)samples[2][p.id]=Matrix4x4.identity;
            for(int i=0;i<=120;i++)
            {
                if(i==106)arena.walking=true;
                arena.Advance(body,motor,model.rig,1/60f);
                angles.Clear();
                arena.motion.Evaluate(model,body,motor,arena.input,angles,out V offset);
                if(i!=102 && i!=120)continue;
                var sample=samples[i==102?1:0];
                var root=Matrix4x4.TRS(arena.displacement+arena.Facing*offset,arena.Facing*motor.Pose,V.one);
                foreach(var p in model.parts)sample[p.id]=root*model.JointPose(p.id,angles);
            }
        }
        finally{arena.Dispose();}
    }

    internal static Dictionary<int,Mesh> Build(BlockModel model)
    {
        var groups=ResidentSurface.Group(model);
        var result=new Dictionary<int,Mesh>();
        foreach(var p in model.parts)
        {
            var mesh=BlockModelMesh.Build(model,p.id,out _,null,groups[p.id]);
            if(mesh)result[p.id]=mesh;
        }
        return result;
    }

    void Prepare()
    {
        BlockModel original=null,detailed=null;
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            var body=M2Anatomy.Original(source);
            original=body.Materialize(source);
            Capture(original,body,poses);
            if(mode==3)
            {
                var game=Build(original);
                original.anatomyShell=false;
                var raw=Build(original);
                foreach(var item in raw)meshes.Add((item.Key,item.Value,game[item.Key]));
                return;
            }
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(M2MaterialSurface.ShaderPath);
            if(shader && shader.isSupported)views[2]=new ModelPreview(shader);
            detailed=new M2Anatomy().Rebuild(source,body);
            original.anatomyShell=detailed.anatomyShell=false;
            var a=Build(original);
            var b=Build(detailed);
            M2MaterialSurface.TagCubes(detailed,b);
            surfaces=M2MaterialSurface.Build(detailed,poses);
            foreach(var set in surfaces)foreach(var mesh in set)mesh.UploadMeshData(true);
            foreach(var item in a)meshes.Add((item.Key,item.Value,b[item.Key]));
        }
        finally
        {
            ResidentModel.Release(detailed);
            ResidentModel.Release(original);
            ResidentModel.Release(source);
        }
    }

    static void Include(ref Bounds bounds,Mesh mesh,Matrix4x4 matrix)
    {
        var box=mesh.bounds;
        for(int i=0;i<8;i++)
        {
            var v=new V((i&1)==0?box.min.x:box.max.x,(i&2)==0?box.min.y:box.max.y,(i&4)==0?box.min.z:box.max.z);
            bounds.Encapsulate(matrix.MultiplyPoint3x4(v));
        }
    }

    void OnGUI()
    {
        float w=position.width*.5f,h=position.height-81;
        int selected=GUI.Toolbar(new Rect(8,7,338,24),mode,Modes);
        if((selected==3)!=(mode==3))ReleaseViews();
        mode=selected;
        int next=GUI.Toolbar(new Rect(355,7,318,24),pose,Poses);
        if(next!=pose){pose=next;pan=Vector2.zero;zoom=1;}
        if(GUI.Button(new Rect(2*w-108,7,100,24),"Весь кадр"))
        {pan=Vector2.zero;zoom=1;yaw=244;pitch=16;}
        bool anatomy=mode>=2;
        GUI.Label(new Rect(0,34,w,21),mode==2?"Сборщик игры":"Кубы · обычный вид",EditorStyles.centeredGreyMiniLabel);
        GUI.Label(new Rect(w,34,w,21),Modes[mode]+" · "+(mode==3?"Игровая оболочка":mode==2?"Опытная модель":mode==0?"Опытная оболочка":"Те же кубы"),EditorStyles.centeredGreyMiniLabel);
        GUI.Label(new Rect(0,h+57,2*w,20),"М2  ·  777  ·  1/16           ЛКМ · поворот     ПКМ · сдвиг     Колесо · масштаб",EditorStyles.centeredGreyMiniLabel);
        var e=Event.current;
        if(e.mousePosition.y>=54&&e.mousePosition.y<54+h)
        {
            if(e.type==EventType.ScrollWheel)
            {zoom=Mathf.Clamp(zoom*Mathf.Exp(-.08f*e.delta.y),.5f,6);e.Use();Repaint();}
            if(e.type==EventType.MouseDrag && e.button<=1)
            {
                if(e.button==0){yaw+=e.delta.x;pitch=Mathf.Clamp(pitch+e.delta.y,-90,90);}
                else pan+=new Vector2(e.delta.x/w,e.delta.y/h);
                e.Use();Repaint();
            }
        }
        if(e.type!=EventType.Repaint||w<1||h<1)return;
        if(meshes.Count==0)Prepare();
        if(!anatomy && views[2]==null)
        {
            EditorGUI.HelpBox(new Rect(8,60,2*w-16,40),"Недоступен шейдер "+M2MaterialSurface.ShaderPath,MessageType.Error);
            return;
        }
        int left=anatomy?0:1;
        transforms.Clear();
        foreach(var view in views)view?.parts.Clear();
        var rotate=Matrix4x4.Rotate(Quaternion.AngleAxis(pitch,V.right)*Quaternion.AngleAxis(yaw,V.up));
        Bounds frame=default;
        foreach(var (id,original,detailed) in meshes)
        {
            Mesh a=anatomy?original:detailed;
            var matrix=rotate*poses[pose][id];
            transforms[id]=matrix;
            if(views[left].parts.Count==0)frame=new Bounds(matrix.MultiplyPoint3x4(a.bounds.center),V.zero);
            Include(ref frame,a,matrix);
            views[left].parts.Add((a,matrix));
            if(anatomy)Include(ref frame,detailed,matrix);
            if(mode!=0)views[left+1].parts.Add((detailed,matrix));
        }
        if(mode==0)foreach(var mesh in surfaces[pose])views[2].parts.Add((mesh,rotate));
        for(int i=0;i<2;i++)
        {
            var rect=new Rect(i*w+3,54,w-6,h);
            EditorGUI.DrawRect(rect,new Color(.08f,.12f,.135f));
            var texture=views[left+i].Render((int)rect.width,(int)rect.height,zoom,pan,frame,
                mode==3 && i==1?transforms:null);
            if(texture)GUI.DrawTexture(rect,texture);
        }
    }

    void OnDisable()=>ReleaseViews();
    void ReleaseViews()
    {
        foreach(var view in views)view?.Dispose();
        views[2]=null;
        foreach(var item in meshes)
        {
            ResidentModel.Free(item.original);
            ResidentModel.Free(item.detailed);
        }
        if(surfaces!=null)foreach(var set in surfaces)foreach(var mesh in set)ResidentModel.Free(mesh);
        surfaces=null;
        meshes.Clear();
        foreach(var sample in poses)sample.Clear();
    }
}
#endif
