using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

internal sealed class GrowthView
{
    internal static readonly string[] layers={"Внешность","Покровы","Мышцы","Органы","Кости","Суставы","Срез X","Срез Y","Срез Z","Зоны удара","Опоры","Новая ткань","Вытеснение","Утраты","Кубы 1/16","Жир"};
    readonly ModelPreview camera;
    internal GrowthView(bool cinematic=false)
    {
        camera=new ModelPreview(cinematic?Resources.Load<Shader>("GrowthPortrait"):null);
    }
    readonly Dictionary<int,Mesh> meshes=new();
    readonly Dictionary<int,Matrix4x4> transforms=new();
    readonly Dictionary<int,V> poseAngles=new();
    GrowthBody last;
    int mode,depth;
    BlockModel copy;
    Bounds rest;
    internal void Dispose(){Clear();camera.Dispose();}
    void Clear()
    {
        camera.parts.Clear();
        foreach(var m in meshes.Values)ResidentModel.Free(m);
        meshes.Clear();
        ResidentModel.Release(copy);copy=null;last=null;
    }

    void Refresh(BlockModel source,GrowthBody body,int layer,int plane)
    {
        if(last==body && mode==layer && depth==plane)return;
        Clear();mode=layer;last=body;depth=plane;copy=body.Materialize(source);
        copy.anatomyShell&=layer is 0 or 5 or 10;
        rest=BlockModelActor.ModelBounds(copy);
        if(layer is 12 or 13)
        {
            copy.blocks.Clear();
            copy.blocks.AddRange(layer==12?body.displaced:body.erased);
        }
        else if(layer==15)copy.blocks.RemoveAll(b=>b.materialId!=GrowthBody.Fat);
        else if(layer>=6 && layer<=8)new ResidentSection().Cut(copy,layer-6,plane);
        else if(layer is 1 or 2 or 3 or 4 or 11)
            copy.blocks.RemoveAll(b=>layer switch{
                1=>!ResidentModel.Garment(b.materialId) && b.materialId is not (81 or 84 or 85 or 86 or
                    GrowthBody.Horn or GrowthBody.Chitin or GrowthBody.Down or GrowthBody.Fur or
                    GrowthBody.Undercoat or GrowthBody.GuardHair) && b.materialId>8,
                2=>b.materialId is not (55 or 80 or 89 or GrowthBody.Tendon or GrowthBody.Raw or GrowthBody.Blood or GrowthBody.Gum),
                3=>!ResidentModel.Organ(b.materialId) && b.materialId is not (83 or 89) &&
                    body.nodes[b.partId].kind!=GrowthKind.Sac,
                4=>!GrowthBody.IsBone(b.materialId),
                _=>b.partId<32 && (b.materialId<80 || ResidentModel.Soft(b.materialId))});
        var groups=ResidentSurface.Group(copy);
        foreach(var n in body.nodes.Values)
        {
            if(layer!=13 && (!n.present || n.volume==0))continue;
            var mesh=BlockModelMesh.Build(copy,n.id,out _,null,groups?[n.id]);
            if(mesh)meshes.Add(n.id,mesh);
        }
    }

    void Articulate(GrowthBody body,Matrix4x4 root,Dictionary<int,Mesh> parts)
    {
        Matrix4x4 Pose(int part)
        {
            if(transforms.TryGetValue(part,out var matrix))return matrix;
            var n=body.nodes[part];
            matrix=n.parent>0?Pose(n.parent):root;
            if(poseAngles.TryGetValue(n.id,out var a))
                matrix*=Matrix4x4.Translate(n.pivot)*Matrix4x4.Rotate(Quaternion.Euler(a))*Matrix4x4.Translate(-n.pivot);
            transforms[part]=matrix;
            return matrix;
        }
        foreach(var pair in parts)camera.parts.Add((pair.Value,Pose(pair.Key)));
    }

    void PreparePortrait(GrowthFrames frames,GrowthBody body,GrowthScene shot,int twin)
    {
        transforms.Clear();camera.parts.Clear();poseAngles.Clear();
        Articulate(body,shot.Pose(poseAngles,body,twin),frames[body]);
        shot.Light(camera.Material,body,twin);
    }

    internal RenderTexture Portrait(int width,int height,GrowthFrames frames,GrowthBody body,GrowthScene shot)
    {
        PreparePortrait(frames,body,shot,0);
        var bounds=shot.FrameBounds(camera.Measure(),transforms,body,(float)width/height);
        return camera.Render(width,height,frame:bounds,pose:transforms);
    }

    // Both skeletons keep their own skinning palette, but share the lens and depth buffer.
    internal RenderTexture Twins(GrowthView other,int width,int height,GrowthFrames frames,
        GrowthBody left,GrowthBody right,GrowthScene shot)
    {
        PreparePortrait(frames,left,shot,1);
        other.PreparePortrait(frames,right,shot,-1);
        if(!other.camera.Material)return null;
        other.camera.Skin(other.transforms);
        var bounds=camera.Measure();
        bounds.Encapsulate(other.camera.Measure());
        return camera.Render(width,height,frame:bounds,pose:transforms,companion:other.camera);
    }

    internal int Draw(Rect rect,BlockModel source,GrowthBody body,Quaternion rotation,float zoom,
        Vector2 pan,int layer,int plane,int selected,GrowthMotor motor=null,GrowthArena arena=null,
        GrowthBody fullSize=null)
    {
        var e=Event.current;
        if(e.type==EventType.Repaint)
        {
            // Giant changes only the physical size of a cell. Reuse its
            // final mesh for all sixteen steps, including manual scrubbing.
            Refresh(source,fullSize??body,layer,plane);
            transforms.Clear();camera.parts.Clear();poseAngles.Clear();
            var root=Matrix4x4.Rotate(rotation);
            var tilt=motor?.Pose??Quaternion.identity;
            var supportFrame=root;
            if(arena!=null)
            {
                camera.parts.Add((arena.Scenery(),root));
                copy.rig=arena.PreviewRig(source.rig);
                arena.motion.Evaluate(copy,body,motor,arena.input,poseAngles,out var offset);
                supportFrame=root*Matrix4x4.TRS(arena.displacement,arena.Facing,V.one);
                root=supportFrame*Matrix4x4.Translate(offset);
            }
            root*=Matrix4x4.Rotate(tilt);
            Articulate(body,root,meshes);
            if(camera.parts.Count==0)
            {
                GUI.Label(new Rect(rect.center.x-80,rect.center.y-12,180,25),"На слое нет клеток");return 0;
            }
            Bounds? frame=arena?.Frame(rotation,rest);
            if(fullSize!=null)frame=GrowthScene.GrowthFrame(camera.Measure(),body.SizeFactor/fullSize.SizeFactor);
            var texture=camera.Render(Mathf.Max(1,(int)rect.width),Mathf.Max(1,(int)rect.height),zoom,pan,
                frame,copy.anatomyShell && arena!=null?transforms:null);
            if(texture)GUI.DrawTexture(rect,texture);
            bool roles=layer==10 && motor!=null;
            bool striking=roles && arena!=null && (arena.input.windup>0 || arena.input.thrust>0);
            foreach(var p in meshes.Keys)
            {
                var n=body.nodes[p];
                bool attack=roles && p==motor.attacker;
                bool planted=roles && motor.planted.Contains(p);
                if(p!=selected && layer is not (5 or 9) && !attack && !planted &&
                    !(layer==10 && (n.foot || n.hand)))continue;
                var m=transforms[p];
                var q=camera.Project(m.MultiplyPoint3x4(layer==5?n.pivot:n.bounds.center),rect);
                var tint=new Color(.25f,.94f,.78f);
                if(roles && !planted)tint=Color.gray;
                if(planted && arena!=null && (n.id>=32 || !n.foot || GrowthMotion.Rotated(motor)))
                {
                    if(arena.motion.Contact(n.id,out V target,out bool moving))
                    {
                        q=camera.Project(supportFrame.MultiplyPoint3x4(target),rect);
                        if(moving)tint=new Color(1,.51f,.22f);
                    }
                    else tint=Color.gray;
                }
                if(striking && p==motor.attackSupport)tint=Color.gray;
                if(attack)tint=striking?new Color(1,.27f,.24f):new Color(1,.76f,.37f);
                if(!rect.Contains(q))continue;
                var old=GUI.color;
                if(roles && p==selected)
                {
                    GUI.color=Color.white;
                    GUI.DrawTexture(new Rect(q.x-5,q.y-5,10,10),Texture2D.whiteTexture);
                }
                GUI.color=!roles && p==selected?new Color(1,.75f,.24f):tint;
                GUI.DrawTexture(new Rect(q.x-3,q.y-3,6,6),Texture2D.whiteTexture);
                GUI.Label(new Rect(q.x+5,q.y-11,48,22),attack?"! "+p:p.ToString());
                GUI.color=old;
            }
            if(arena?.previewTarget is V mark)
            {
                var q=camera.Project(supportFrame.MultiplyPoint3x4(mark),rect);
                if(rect.Contains(q) && rect.xMin+10<q.x && q.x<rect.xMax-10 && rect.yMin+10<q.y && q.y<rect.yMax-10)
                {
                    bool inside=arena.Attacking && arena.input.thrust>.8f &&
                        arena.motion.TryStrikeContact(out var center,out var extents) &&
                        new Bounds(center,extents*2).Contains(mark);
                    var old=GUI.color;
                    GUI.color=inside?new Color(.25f,.94f,.78f):new Color(1,.75f,.24f);
                    GUI.DrawTexture(new Rect(q.x-10,q.y-1,7,2),Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(q.x+3,q.y-1,7,2),Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(q.x-1,q.y-10,2,7),Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(q.x-1,q.y+3,2,7),Texture2D.whiteTexture);
                    GUI.color=old;
                }
            }
            if(layer is 5 or 11)foreach(var anchor in body.roots)
            {
                var point=camera.Project(root.MultiplyPoint3x4(anchor),rect);
                if(!rect.Contains(point))continue;
                var color=GUI.color;GUI.color=new Color(1,.37f,.24f);
                GUI.DrawTexture(new Rect(point.x-2,point.y-2,4,4),Texture2D.whiteTexture);GUI.color=color;
            }
            if(roles)
            {
                var center=arena==null?motor.center:arena.motion.MassCenter;
                string balance=arena==null?"":$"   •   запас {arena.motion.Margin:F2}";
                GUI.Label(new Rect(rect.x+6,rect.yMax-26,rect.width-12,23),"ЦМ  "+center.ToString("F1")+balance);
            }
        }
        else if(e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition) && copy)
        {
            // Invert the projected orthographic ray in each articulated part's frame.
            Vector2 zero=camera.Project(V.zero,rect);
            float unit=camera.Project(V.right,rect).x-zero.x;
            if(unit<=0)return 0;
            Vector2 q=(e.mousePosition-zero)/unit;
            float best=float.MaxValue;int hit=0;
            var rays=new Dictionary<int,Ray>();
            foreach(var pair in transforms)
            {
                var inv=pair.Value.inverse;
                rays.Add(pair.Key,new Ray(inv.MultiplyPoint3x4(new V(q.x,-q.y,-1024)),inv.MultiplyVector(V.forward)));
            }
            foreach(var b in copy.blocks)if(rays.TryGetValue(b.partId,out var ray) &&
                b.Box.IntersectRay(ray,out float distance) && distance<best){best=distance;hit=b.partId;}
            if(hit>0)e.Use();
            return hit;
        }
        return 0;
    }
}
