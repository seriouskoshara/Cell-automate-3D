using System.Collections.Generic;
using UnityEngine;
using static GunPaint;

internal sealed class WeaponPreview
{
    internal enum Pin { Stock, Special, Optic, Receiver, Mechanism, Barrel, None }
    static readonly string[] Names={"Приклад","Особый паз","Прицел","Колодка","Механизмы","Дула"};
    readonly ModelPreview view=new();
    readonly List<Mesh> meshes=new();
    readonly List<int> meshParts=new();
    readonly Matrix4x4[] boxes=new Matrix4x4[32];
    readonly Vector4[] colors=new Vector4[32];
    readonly Vector3[] anchors=new Vector3[6];
    readonly MaterialLibrary library;
    readonly MaterialRegistry reg;
    readonly BlockModel model;
    readonly BlockModel.Attachment left,right,grip,extra;
    Mesh fittings;
    bool changed=true,dirty=true;
    int drag;
    float yaw=DefaultYaw,pitch=DefaultPitch;
    const float DefaultYaw=-77, DefaultPitch=13;

    internal WeaponPreview(BlockModel weapon,MaterialLibrary library,MaterialRegistry reg)
    {
        this.library=library;
        this.reg=reg;
        if(!weapon)return;
        left=weapon.attachments.Find(p=>p.key=="left");
        right=weapon.attachments.Find(p=>p.key=="right");
        grip=weapon.attachments.Find(p=>p.key=="handle" || p.name=="Рукоять");
        extra=weapon.attachments.Find(p=>p.key=="extra");
        if(left==null || right==null || grip==null)return;
        model=weapon;
        void Add(int part)
        {
            var mesh=BlockModelMesh.Build(model,part,out _);
            if(mesh){meshes.Add(mesh);meshParts.Add(part);}
        }
        Add(0);
        foreach(var part in model.parts)Add(part.id);
    }

    internal void Invalidate()=>changed=true;

    // Каналы стволов и места установки деталей берутся из той же модели,
    // что и в мастерской. Начало локальных координат — между срезами.
    internal void SetMuzzles(WeaponRange range)
    {
        if(!model)return;
        var offsets=range.ports;
        var tip=(left.position+right.position)*.5f;
        var inv=Quaternion.Inverse(Quaternion.Euler(left.euler));
        offsets[0]=inv*(left.position-tip);
        offsets[1]=inv*(right.position-tip);
        offsets[2]=extra!=null?inv*(extra.position-tip):Vector3.down*.5f;
        var hinge=model.GetPart(left.partId);
        if(hinge==null)return;
        range.pivot=inv*(hinge.pivot-tip);
        range.breakAngle=inv*Quaternion.Euler(hinge.upper)*Quaternion.Euler(left.euler);
        range.lengths=new Vector3(left.position.z,right.position.z,extra?.position.z??left.position.z)
            -Vector3.one*hinge.pivot.z;
    }

    internal bool DrawInRange(Camera camera,Material material,Shotgun gun,Vector3 tip,Quaternion aim,float unit)
    {
        if(!model || meshes.Count==0)return false;
        if(changed)Rebuild(gun,gun.Next);
        var pivot=(left.position+right.position)*.5f;
        var root=Matrix4x4.TRS(tip*unit,aim*Quaternion.Inverse(Quaternion.Euler(left.euler)),Vector3.one*unit)
            *Matrix4x4.Translate(-pivot);
        var hinge=model.GetPart(left.partId);
        var front=root;
        if(hinge!=null && gun.OpenAmount>0)
            front*=Matrix4x4.TRS(hinge.pivot,Quaternion.Euler(hinge.upper*gun.OpenAmount),Vector3.one)
                *Matrix4x4.Translate(-hinge.pivot);
        void Draw(Mesh mesh,Matrix4x4 pose)=>Graphics.DrawMesh(mesh,pose,material,31,camera,0,null,
            UnityEngine.Rendering.ShadowCastingMode.Off,false);
        for(int i=0;i<meshes.Count;i++)Draw(meshes[i],meshParts[i]==left.partId?front:root);
        if(fittings && fittings.vertexCount!=0)Draw(fittings,root);
        return true;
    }
    internal void Dispose()
    {
        if(drag!=0 && GUIUtility.hotControl==drag)GUIUtility.hotControl=0;
        foreach(var mesh in meshes)ResidentModel.Free(mesh);
        ResidentModel.Free(fittings);
        view.Dispose();
    }

    // Если деталь снята, метка остаётся на ближайшем вокселе посадочного места.
    Vector3 Seat(Vector3 point)
    {
        float nearest=float.MaxValue;
        Vector3 seat=point;
        foreach(var block in model.blocks)
        {
            float distance=(block.Centroid-point).sqrMagnitude;
            if(distance>=nearest)continue;
            nearest=distance;
            seat=block.Centroid;
        }
        return seat;
    }

    int Assemble(Shotgun gun,int side)
    {
        if(!model)
        {
            int count=GunGeometry.Fallback(Vector3.zero,Quaternion.identity,1,gun,library,reg,boxes,colors,0);
            for(int i=0;i<6;i++)anchors[i]=boxes[i switch {0=>0,1=>1,2=>2,3=>1,4=>3,_=>5}].GetColumn(3);
            return count;
        }
        var tip=(left.position+right.position)*.5f;
        var axis=Quaternion.Euler(left.euler);
        var handle=Quaternion.Euler(grip.euler);
        var hinge=model.parts.Find(p=>p.id==left.partId);
        Vector3 Locate(string key,Vector3 fallback)=>model.attachments.Find(p=>p.key==key)?.position??fallback;
        Vector3 Fitting(Vector3 offset,bool installed)=>installed?tip+axis*offset:Seat(tip+axis*offset);
        anchors[(int)Pin.Stock]=gun.precision || gun.damper ? grip.position+handle*GunGeometry.Pad :
            Seat(Locate("butt",grip.position+handle*GunGeometry.Pad));
        anchors[(int)Pin.Optic]=Fitting(GunGeometry.Optic,gun.scope || gun.guidance);
        anchors[(int)Pin.Special]=Fitting(GunGeometry.Special,gun.relic!=GunRelic.None);
        anchors[(int)Pin.Receiver]=Seat(hinge?.pivot??grip.position);
        anchors[(int)Pin.Mechanism]=gun.fastReload ? tip+axis*GunGeometry.Loader :
            Seat(Locate("front",tip+axis*GunGeometry.Loader));
        anchors[(int)Pin.Barrel]=Seat(side==0?left.position:side==1?right.position:extra?.position??tip);
        var third=extra?.position??tip-axis*Vector3.up*.5f;
        return GunGeometry.Attachments(gun,library,reg,tip,axis,1,grip.position,handle,third,boxes,colors);
    }

    void Rebuild(Shotgun gun,int side)
    {
        int count=Assemble(gun,side);
        if(fittings)fittings.Clear();
        if(count>0)
        {
            var cube=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var instances=new CombineInstance[count];
            var tints=new Color32[count*cube.vertexCount];
            for(int i=0;i<count;i++)
            {
                instances[i]=new CombineInstance{mesh=cube,transform=boxes[i]};
                for(int j=0;j<cube.vertexCount;j++)tints[i*cube.vertexCount+j]=(Color)colors[i];
            }
            if(!fittings)fittings=new Mesh{name="ТОЗ · Оснащение",hideFlags=HideFlags.HideAndDontSave};
            fittings.CombineMeshes(instances);
            fittings.colors32=tints;
        }
        changed=false;
        dirty=true;
    }

    void Rotate(Rect rect)
    {
        var e=Event.current;
        int id=GUIUtility.GetControlID("WeaponPreview".GetHashCode(),FocusType.Passive,rect);
        if(e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition))
        {
            if(e.clickCount==2){yaw=DefaultYaw;pitch=DefaultPitch;dirty=true;}
            GUIUtility.hotControl=drag=id;
            e.Use();
        }
        if(drag==0 || GUIUtility.hotControl!=drag)return;
        if(e.type==EventType.MouseDrag)
        {
            yaw=Mathf.Clamp(yaw-e.delta.x*.5f,-132,-48);
            pitch=Mathf.Clamp(pitch+e.delta.y*.6f,-52,65);
            dirty=true;
            e.Use();
        }
        if(e.rawType==EventType.MouseUp || e.type==EventType.Ignore)
        {
            GUIUtility.hotControl=drag=0;
            if(e.type==EventType.MouseUp)e.Use();
        }
    }

    internal Pin Draw(Rect rect,Shotgun gun,int side,Pin selected,bool sandbox=false)
    {
        XenoMenu.Card(rect,Panel,Edge);
        XenoMenu.Grid(rect,XenoMenu.Alpha(Ice,.19f));
        var image=new Rect(rect.x+5,rect.y+44,rect.width-10,rect.height-88);
        Rotate(image);
        var turn=Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(pitch,yaw,0)));
        bool repaint=Event.current.type==EventType.Repaint;
        if(repaint)
        {
            if(changed)Rebuild(gun,side);
            int w=Mathf.RoundToInt(image.width*2),h=Mathf.RoundToInt(image.height*2);
            var frame=view.Cached(w,h);
            if(dirty || !frame)
            {
                view.parts.Clear();
                foreach(var mesh in meshes)view.parts.Add((mesh,turn));
                if(fittings && fittings.vertexCount>0)view.parts.Add((fittings,turn));
                frame=view.Render(w,h,1.08f);
                dirty=!frame;
            }
            if(frame)GUI.DrawTexture(image,frame);
            else Label(image.x,image.y,image.width,image.height,"Модель недоступна",Soft,15,false,TextAnchor.MiddleCenter);
        }
        Pin clicked=Pin.None;
        for(int i=0;i<Names.Length;i++)
        {
            var pin=(Pin)i;
            bool top=i<3;
            float x=rect.x+rect.width*(top ? .16f+.34f*i : i==3 ? .275f : i==4 ? .54f : .84f);
            var tag=new Rect(x-70,top?rect.y+9:rect.yMax-41,140,32);
            bool active=selected==pin;
            bool over=tag.Contains(Event.current.mousePosition);
            var title=sandbox && pin==Pin.Special?"Патрон":Names[i];
            if(MenuControls.Key(tag,title,active))clicked=pin;
            bool installed=pin switch
            {
                Pin.Optic=>gun.scope || gun.guidance,
                Pin.Stock=>gun.precision || gun.damper,
                Pin.Special=>!sandbox && gun.relic!=GunRelic.None,
                Pin.Mechanism=>gun.fastReload || gun.Shield || gun.coldGrip || gun.brace || gun.reserve,
                _=>false
            };
            if(installed)Box(tag.x+16,tag.yMax-3,tag.width-32,3,Mint);
            if(!repaint || dirty)continue;
            var point=view.Project(turn.MultiplyPoint3x4(anchors[i]),image);
            var end=new Vector2(x,top?tag.yMax:tag.y);
            var bend=new Vector2(x,Mathf.Lerp(end.y,point.y,.24f));
            var tint=active?Gold:over?Text:Ice;
            var line=XenoMenu.Alpha(tint,active || over?1:.66f);
            void Stroke(Vector2 a,Vector2 b)
            {
                MenuControls.Line(a,b,XenoMenu.Alpha(Ink,.73f),3.5f,rect.max);
                MenuControls.Line(a,b,line,active || over?2.3f:1.55f,rect.max);
            }
            Stroke(end,bend);
            Stroke(bend,point);
            float r=active || over?6:4;
            Box(point.x-r-1,point.y-r-1,2*r+2,2*r+2,Ink);
            Box(point.x-r,point.y-r,2*r,2*r,tint);
            Box(point.x-2,point.y-2,4,4,Ink);
        }
        return clicked;
    }
}
