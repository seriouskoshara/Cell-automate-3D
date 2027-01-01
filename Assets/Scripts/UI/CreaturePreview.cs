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
            readonly List<Mesh> posed=new();
            readonly ModelPreview view=new();
            readonly List<Mesh> owned=new();
            Creature subject;
            PlayerController player;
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

            internal void Select(Creature c,PlayerController hero=null)
            {
                if(subject==c && player==hero)return;
                ClearMeshes();
                subject=c;
                player=hero;
                large=false;
                Reset();
            }

            void ClearMeshes()
            {
                foreach(var mesh in posed) ResidentModel.Free(mesh);
                posed.Clear();
                foreach(var mesh in owned) ResidentModel.Free(mesh);
                owned.Clear();
                filters.Clear();
                view.parts.Clear();
                dirty=true;
            }

            internal void Dispose()
            {
                ClearMeshes();
                view.Dispose();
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

            void Collect(VillagePopulation pop)
            {
                var actor=player!=null?player.Actor:subject.body?.Actor;
                view.parts.Clear();
                var turn=Matrix4x4.Rotate(Quaternion.Inverse(Quaternion.Euler(pitch,yaw,0)));
                if(actor)
                {
                    if(owned.Count>0)ClearMeshes();
                    actor.GetComponentsInChildren(false,filters);
                    var root=actor.transform;
                    var local=turn*Matrix4x4.Scale(root.lossyScale)*root.worldToLocalMatrix;
                    int index=0;
                    foreach(var f in filters)
                    {
                        // HideGeometry отключает рендереры вне обзора, но портрет рисует меши напрямую.
                        if(!f.sharedMesh || !f.TryGetComponent<Renderer>(out var r) ||
                            (!r.enabled && !(actor.GeometryHidden && r.forceRenderingOff)))continue;
                        var mesh=f.sharedMesh;
                        if(r is SkinnedMeshRenderer skin)
                        {
                            // В компактной игровой сетке UV0 содержит только два компонента.
                            // Берём позу из костей, не применяя повторно деформацию по UV0.zw.
                            if(index==posed.Count)posed.Add(new Mesh {hideFlags=HideFlags.HideAndDontSave});
                            mesh=posed[index++];
                            skin.BakeMesh(mesh,useScale:true);
                        }
                        view.parts.Add((mesh,local*f.transform.localToWorldMatrix));
                    }
                }
                else
                {
                    if(owned.Count==0)BuildStill(pop,subject);
                    var scale=subject.Person?Vector3.one:pop.AnimalScale(subject);
                    foreach(var mesh in owned)view.parts.Add((mesh,turn*Matrix4x4.Scale(scale)));
                }
            }

            internal RenderTexture Render(VillagePopulation pop,int width,int height)
            {
                // У выгруженной модели поза постоянна, но мутации могут измениться
                // при очередном цикле даже за пределами игрового окна.
                if(player!=null && !player.Actor)return null;
                if(player==null && !subject.body?.Actor)
                {
                    var m=subject.morph;
                    var shape=(m.torso,m.lungs,m.legs,m.extra,subject.missing,subject.growing);
                    if(posed.Count>0 || stillShape!=shape)ClearMeshes();
                    stillShape=shape;
                    var cached=view.Cached(width,height);
                    if(!dirty && owned.Count>0 && cached)return cached;
                }
                Collect(pop);
                var frame=view.Render(width,height,zoom,pan);
                dirty=!frame;
                return frame;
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
