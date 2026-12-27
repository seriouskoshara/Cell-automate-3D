using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        // Камера предпросмотра существует только как матрица. Модель не перемещается,
        // в сцену не добавляются источники света, коллайдеры или второй актёр.
        sealed class CreaturePreview
        {
            readonly List<MeshFilter> filters=new();
            readonly List<(Mesh mesh,Matrix4x4 matrix)> parts=new();
            readonly List<Mesh> owned=new();
            Creature subject;
            RenderTexture target;
            Material material;
            (int torso,int lungs,int legs,int extra,int missing,float growth) stillShape;
            bool dirty;
            float yaw,pitch,zoom;
            Vector2 pan;
            int drag;
            internal bool large;

            internal void Reset()
            {
                yaw=154;
                pitch=9;
                zoom=1;
                pan=default;
                dirty=true;
            }

            internal void Select(Creature c)
            {
                if(subject==c)return;
                ClearMeshes();
                subject=c;
                large=false;
                Reset();
            }

            void ClearMeshes()
            {
                foreach(var mesh in owned) ResidentModel.Free(mesh);
                owned.Clear();
                filters.Clear();
                parts.Clear();
                dirty=true;
            }

            void ReleaseTarget()
            {
                if(!target)return;
                target.Release();
                ResidentModel.Free(target);
                target=null;
            }

            internal void Dispose()
            {
                ClearMeshes();
                ReleaseTarget();
                ResidentModel.Free(material);
                if(drag!=0 && GUIUtility.hotControl==drag) GUIUtility.hotControl=0;
                drag=0;
            }

            // Снимок для реестра. Appearance заполняет кэш, данные роста и одежды
            // на временной записи, оставляя отложенные изменения существа нетронутыми.
            void BuildStill(VillagePopulation pop,Creature c)
            {
                var copy=new Creature {
                    id=c.id,root=c.root,kind=c.kind,profile=c.profile,resident=c.resident,
                    missing=c.missing,morph=c.morph,generation=c.generation,side=c.side,
                    growing=c.growing,originalSides=c.originalSides
                };
                try
                {
                    var model=pop.Appearance(copy);
                    if(!model)return;
                    void Add(int id)
                    {
                        var mesh=BlockModelMesh.Build(model,id,out _);
                        if(mesh)owned.Add(mesh);
                    }
                    Add(0);
                    foreach(var part in model.parts)Add(part.id);
                }
                finally
                {
                    ResidentModel.Free(copy.altered);
                    pop.ReleaseLook(copy);
                }
            }

            Bounds Collect(VillagePopulation pop)
            {
                var actor=subject.body?.Actor;
                parts.Clear();
                var turn=Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(pitch,yaw,0)));
                if(actor)
                {
                    if(owned.Count>0)ClearMeshes();
                    actor.GetComponentsInChildren(false,filters);
                    var root=actor.transform;
                    var local=turn*Matrix4x4.Scale(root.lossyScale)*root.worldToLocalMatrix;
                    foreach(var f in filters)
                        if(f.sharedMesh && f.TryGetComponent<MeshRenderer>(out var r) && r.enabled)
                            parts.Add((f.sharedMesh,local*f.transform.localToWorldMatrix));
                }
                else
                {
                    if(owned.Count==0)BuildStill(pop,subject);
                    var scale=subject.Person?Vector3.one:pop.AnimalScale(subject);
                    foreach(var mesh in owned)parts.Add((mesh,turn*Matrix4x4.Scale(scale)));
                }

                // Границы считаем после поворота, включая выступающие рога, крылья и оружие.
                Bounds bounds=default;
                bool first=true;
                foreach(var (mesh,m) in parts)
                {
                    var b=mesh.bounds;
                    for(int i=0;i<8;i++)
                    {
                        var corner=new Vector3((i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z);
                        var point=m.MultiplyPoint3x4(corner);
                        if(first)bounds=new Bounds(point,Vector3.zero);
                        else bounds.Encapsulate(point);
                        first=false;
                    }
                }
                return bounds;
            }

            internal RenderTexture Render(VillagePopulation pop,int width,int height)
            {
                if(!material)
                {
                    var shader=Resources.Load<Shader>("ResidentPreview");
                    if(!shader || !shader.isSupported)return null;
                    material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                }
                // У выгруженной модели поза постоянна, но мутации могут измениться
                // при очередном цикле даже за пределами игрового окна.
                if(!subject.body?.Actor)
                {
                    var m=subject.morph;
                    var shape=(m.torso,m.lungs,m.legs,m.extra,subject.missing,subject.growing);
                    if(stillShape!=shape)ClearMeshes();
                    stillShape=shape;
                    if(!dirty && owned.Count>0 && target && target.IsCreated() &&
                        target.width==width && target.height==height)return target;
                }
                var b=Collect(pop);
                if(parts.Count==0)return null;
                if(!target || target.width!=width || target.height!=height)
                {
                    ReleaseTarget();
                    target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32) {
                        name="F8 · Модель",hideFlags=HideFlags.HideAndDontSave
                    };
                }
                if(!target.IsCreated() && !target.Create())return null;
                float aspect=(float)width/height;
                float h=Mathf.Max(b.extents.y,b.extents.x/aspect)*1.12f/zoom;
                float w=h*aspect;
                float distance=b.extents.z+1;
                var shift=new Vector3(2*w*pan.x,-2*h*pan.y,distance)-b.center;
                var prior=RenderTexture.active;
                bool srgb=GL.sRGBWrite;
                GL.PushMatrix();
                try
                {
                    RenderTexture.active=target;
                    GL.sRGBWrite=target.sRGB;
                    GL.Clear(true,true,Color.clear);
                    GL.LoadProjectionMatrix(Matrix4x4.Ortho(-w,w,-h,h,.1f,distance*2));
                    GL.modelview=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Translate(shift);
                    if(!material.SetPass(0))return null;
                    foreach(var (mesh,transform) in parts) Graphics.DrawMeshNow(mesh,transform);
                    dirty=false;
                }
                finally
                {
                    GL.PopMatrix();
                    RenderTexture.active=prior;
                    GL.sRGBWrite=srgb;
                }
                return target;
            }

            internal void Handle(Rect area)
            {
                var e=Event.current;
                int id=GUIUtility.GetControlID("CreaturePreview".GetHashCode(),FocusType.Passive,area);
                if(area.Contains(e.mousePosition))
                {
                    if(e.type==EventType.ScrollWheel)
                    {
                        float next=Mathf.Clamp(zoom*Mathf.Exp(-e.delta.y*.06f),.65f,5);
                        var point=(e.mousePosition-area.center)/area.size;
                        pan=point+(pan-point)*(next/zoom);
                        zoom=next;
                        dirty=true;
                        e.Use();
                    }
                    if(e.type==EventType.MouseDown && e.button<=1)
                    {
                        if(e.clickCount==2)Reset();
                        drag=GUIUtility.hotControl=id;
                        e.Use();
                    }
                }
                if(drag==0 || GUIUtility.hotControl!=drag)return;
                if(e.type==EventType.MouseDrag)
                {
                    dirty=true;
                    if(e.button==1)pan+=e.delta/area.size;
                    else
                    {
                        yaw-=e.delta.x*.75f;
                        pitch=Mathf.Clamp(pitch+e.delta.y*.6f,-85,85);
                    }
                    e.Use();
                }
                if(e.rawType==EventType.MouseUp || e.type==EventType.Ignore)
                {
                    drag=GUIUtility.hotControl=0;
                    if(e.type==EventType.MouseUp)e.Use();
                }
            }
        }
    }
}
