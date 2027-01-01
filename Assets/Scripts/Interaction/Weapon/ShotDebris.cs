using UnityEngine;

// Дым, гильзы и движение отделённых частей. Шаг до запуска фонового тика.
public partial class Projectiles
{
    // Отколовшиеся кубы наследуют движение цели до отбрасывания. Падение
    // персонажа и отделение частей тела обрабатывает существующая анимация.
    internal void Defeated(PlayerController target,Vector3 point,Vector3 motion,Vector3 direction,
        float power,float vs,Color32 light,ImpactWaves.Group group=null)
    {
        if(target.life.UsesTissue || fp==null || !fp.animateFragments || fp.DetailCount>=fp.detailBudget)return;
        byte stone=GunMaterial.Resolve(GunCard.Stone,library,reg);
        var bounds=target.Bounds;
        var model=target.Actor?target.Actor.model:null;
        Vector3Int origin=Vector3Int.FloorToInt(point);
        int start=fp.DetailCount;
        for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++)
        {
            Vector3 p=(Vector3)origin+new Vector3(x+.5f,y+.5f,z+.5f);
            float r=(p-point).magnitude;
            if(r>2.25f || !bounds.Contains(p*vs))continue;
            if(!fp.BreakVoxel(p,stone,DebrisKind.Actor,p-point,direction,power,1-r/2.5f,motion,light))return;
            Color tint=new Color(.39f,.35f,.31f,0);
            if(model && model.library && model.blocks.Count>0)
            {
                int id=model.blocks[((fp.DetailCount-start)*7919)%model.blocks.Count].materialId;
                if(id>0 && id<model.library.materials.Count)
                {
                    var mat=model.library.materials[id];
                    tint=mat.color;
                    tint.a=mat.glow;
                }
            }
            fp.ActorChip(tint,group);
        }
    }

    enum Kind : byte { Smoke, Shell }
    struct Chip
    {
        internal Vector3 p,v;
        internal Quaternion q;
        internal float life,duration,size,spin;
        internal Kind type;
        internal Color color,heat;
        internal int bounces;
        internal Vector3Int support;
    }
    readonly Chip[] chips=new Chip[384];
    int used,overwrite;
    uint visualSeed=7919;
    float Noise01()
    {
        visualSeed=CellRules.RuleBook.Mix(visualSeed+1);
        return (visualSeed&65535)/65535f;
    }
    Vector3 Jitter()=>new Vector3(Noise01()-.5f,Noise01()-.5f,Noise01()-.5f)*2;

    void EmitChip(Kind type,Vector3 position,Vector3 velocity,float size,float life,Color color,Color heat=default)
    {
        int i=used<chips.Length ? used++ : overwrite++%chips.Length;
        chips[i]=new Chip { type=type,p=position,v=velocity,q=Quaternion.Euler(180*Jitter()),
            size=size,life=life,duration=life,spin=270+Noise01()*600,color=color,heat=heat };
    }

    void Powder(Vector3 tip,Vector3 forward,Color heat)
    {
        for(int i=0;i<5;i++)
        {
            float s=Noise01();
            EmitChip(Kind.Smoke,tip+forward,forward*(7+16*s)+Jitter()*7+Vector3.up*5,
                1.65f+s*1.35f,.31f+s*.24f,Color.Lerp(new Color(.33f,.34f,.37f),new Color(.67f,.65f,.61f),s),heat);
        }
    }

    // После ореолов свободен их буфер. Дым собираем в один прозрачный пакет.
    void DrawSmoke(float unit)
    {
        haloCount=0;
        for(int i=0;i<used && haloCount<halos.Length;i++)
        {
            ref var c=ref chips[i];
            if(c.type!=Kind.Smoke || c.life<=0)continue;
            float t=1-c.life/c.duration;
            float light=Mathf.Max(0,1-t*3.6f);
            float width=c.size*(.46f+1.52f*t)*unit;
            var tint=Color.Lerp(c.color,c.heat,.69f*light);
            haloColors[haloCount]=Radiance(tint,.37f*(1-t)*(1-t));
            halos[haloCount++]=Matrix4x4.TRS(c.p*unit,Quaternion.identity,Vector3.one*width);
        }
        DrawHalos(true);
    }

    internal void Eject(WeaponMount weapon,int side,float vs)
    {
        var t=side==0 ? weapon.Left : weapon.Right;
        EjectCase(weapon.Breech(side)/vs,t.rotation,side,weapon.Scale/vs);
    }

    bool Obstacle(Vector3Int p)=>w.In(p.x,p.y,p.z) && (reg.Walkable(w.g[w.Idx(p.x,p.y,p.z)]) ||
        w.PaneAt(w.Idx(p.x,p.y,p.z)) || BodyManager.IsBodyCell(w,p.x,p.y,p.z));

    // Короткие подшаги нужны только для летящих частиц, иначе при низком FPS
    // гильзы оказываются за однослойным забором или под полом.
    bool Move(ref Vector3 p,ref Vector3 velocity,float dt,float radius,out Vector3 normal,out Vector3Int wall,
        float previousHeight=-1)
    {
        normal=default;wall=default;
        velocity.y-=54*dt;
        // При вращении нижняя точка иногда уже движется к полу, хотя центр
        // ещё поднимается. Проводим её от старой позы к новой подшагами.
        float bottom=previousHeight<0?radius:previousHeight;
        int n=Mathf.Clamp(Mathf.CeilToInt((velocity.magnitude*dt+Mathf.Abs(radius-bottom))*2),1,12);
        float change=(radius-bottom)/n;
        var step=velocity*(dt/n);
        for(int i=0;i<n;i++)
        {
            var next=p+step;
            wall=Vector3Int.FloorToInt(next-Vector3.up*(bottom+change));
            if(!Obstacle(wall)){p=next;bottom+=change;continue;}
            Vector3 face=Vector3Int.FloorToInt(p-Vector3.up*bottom)-wall;
            if(face==Vector3.zero)face=previousHeight>=0 && p.y>=wall.y+1?Vector3.up:-velocity;
            normal=Mathf.Abs(face.y)>=Mathf.Max(Mathf.Abs(face.x),Mathf.Abs(face.z))?
                Vector3.up*Mathf.Sign(face.y):Mathf.Abs(face.x)>Mathf.Abs(face.z)?
                Vector3.right*Mathf.Sign(face.x):Vector3.forward*Mathf.Sign(face.z);
            var contact=(Vector3)wall+Vector3.one*.5f+normal*(.524f+radius);
            p+=normal*Vector3.Dot(contact-p,normal);
            return true;
        }
        return false;
    }

    internal void StepDebris(float dt)
    {
        if(dt<=0) return;
        for(int i=used-1;i>=0;i--)
        {
            ref var c=ref chips[i];
            c.life-=dt;
            if(c.life<=0 || c.p.y<0 ||
                !w.ContainsXZ(Mathf.FloorToInt(c.p.x),Mathf.FloorToInt(c.p.z)))
            { c=chips[--used];continue; }
            if(c.type==Kind.Smoke)
            {
                c.p+=c.v*dt;
                c.v=Vector3.Lerp(c.v,Vector3.up*2,dt*7);
                continue;
            }
            if(c.bounces>=3)
            {
                if(!Obstacle(c.support)) c.life=0;
                continue;
            }
            c.q*=Quaternion.Euler(dt*c.spin,0,dt*c.spin*.47f);
            if(!Move(ref c.p,ref c.v,dt,.18f,out var normal,out c.support))continue;
            if(c.bounces++==0)w.sound?.Play("Case",SoundBus.Weapon,c.p*w.sound.Scale,.36f,11,.91f+Noise01()*.2f);
            c.v=Vector3.Reflect(c.v,normal)*.43f;
            c.spin*=.6f;
            if(normal.y<.9f)c.bounces=0;
            else c.q=Quaternion.Euler(0,Noise01()*360,0);
        }
        StepMotes(dt);
        StepLimbs(dt);
        StepSpray(dt);
        StepBleeding(dt);
    }

    void DrawDebris(float vs,ref int n)
    {
        DrawSpray(vs,ref n);
        for(int i=0;i<used;i++)
        {
            ref var c=ref chips[i];
            if(c.life<=0 || c.type==Kind.Smoke)continue;
            if(n+2>buf.Length){Draw(n,true);n=0;}
            float size=c.size*vs;
            Vector3 p=c.p*vs;
            var q=c.q;
            colors[n]=new Color(.91f,.64f,.24f,0);
            buf[n++]=Matrix4x4.TRS(p-q*Vector3.forward*(size*.36f),q,new Vector3(.42f,.42f,.2f)*size);
            var scale=new Vector3(.36f,.36f,.78f)*size;
            var tint=c.color;
            tint.a=0;
            colors[n]=tint;
            buf[n++]=Matrix4x4.TRS(p,q,scale);
        }
        // Уцелевшая оболочка остаётся со своим рисунком ткани и кожей.
        // Дальние и мелкие сколы используют общий пакет кубов.
        for(int i=0;i<limbCount;i++)
        {
            ref var l=ref limbs[i];
            if(l.count==0)continue;
            var pose=Matrix4x4.TRS(l.p*vs,l.q,Vector3.one*vs);
            if(!rangeCamera && DebrisSight.range>0 &&
               !DebrisSight.Overlaps(TissueBody.Enclose(pose,l.bounds),vs))continue;
            for(int j=0;j<l.count;j++)
            {
                ref var piece=ref l.pieces[j];
                if(piece.skin)
                {
                    if(!limbMaterial)limbMaterial=new Material(Resources.Load<Shader>(rangeCamera?"ResidentPreview":"BlockSurface"));
                    Graphics.DrawMesh(piece.skin,pose*piece.transform,limbMaterial,EffectLayer,rangeCamera,
                        0,null,UnityEngine.Rendering.ShadowCastingMode.Off,!rangeCamera);
                    continue;
                }
                if(n==buf.Length){Draw(n,true);n=0;}
                colors[n]=piece.color;
                buf[n++]=pose*piece.transform;
            }
        }
    }

    internal PlayerSight DebrisSight;
    Material limbMaterial;
    const int MaxPieces=48, MaxChips=5;
    struct Piece
    {
        public Matrix4x4 transform;
        public Color color;
        public Mesh skin;
    }
    struct Limb
    {
        internal Piece[] pieces;
        internal int count;
        internal Bounds bounds;
        internal Vector3 p,v,spin,cut;
        internal Drip drip;
        internal Quaternion q;
        internal float remaining,radius,height;
        internal int bounces;
        internal Vector3Int support;
    }
    readonly Limb[] limbs=new Limb[12];
    internal int limbCount {get;private set;}
    readonly Color[] debrisColors=new Color[256];
    readonly Piece[] scratchPieces=new Piece[MaxPieces];

    void Palette(BlockModelActor actor)
    {
        System.Array.Fill(debrisColors,new Color(.42f,.18f,.15f,0));
        if(!actor.model || !actor.model.library)return;
        foreach(var m in actor.model.library.materials)
            if(m!=null && (uint)m.id<256)
            {
                var color=m.color;
                color.a=0;
                debrisColors[m.id]=color;
            }
    }

    void PieceBox(ref int count, in Matrix4x4 basis,Bounds box,int material)
    {
        if(count==MaxPieces)return;
        scratchPieces[count++]=new Piece{
            transform=basis*Matrix4x4.TRS(box.center,Quaternion.identity,box.size),
            color=debrisColors[(uint)material<256?material:0]};
    }

    // Крупные ячейки смотрят в уже повреждённую сетку. Не развертываем
    // внутренние страницы и не читаем обратно загруженный меш персонажа.
    void PartBoxes(TissueBody.Grid grid,in Matrix4x4 basis,ref int count)
    {
        if(count==MaxPieces)return;
        var size=grid.bounds.size;
        float unit=Mathf.Max(size.x,Mathf.Max(size.y,size.z))*.25f;
        if(unit<=0)return;
        int nx=Mathf.Clamp(Mathf.CeilToInt(size.x/unit),1,4);
        int ny=Mathf.Clamp(Mathf.CeilToInt(size.y/unit),1,4);
        int nz=Mathf.Clamp(Mathf.CeilToInt(size.z/unit),1,4);
        var step=new Vector3(size.x/nx,size.y/ny,size.z/nz);
        var first=grid.bounds.min+step*.5f;
        int start=count;
        for(int y=0;y<ny;y++)for(int z=0;z<nz;z++)for(int x=0;x<nx;x++)
        {
            Vector3 p=first+Vector3.Scale(step,new Vector3(x,y,z));
            // Выбираем цвет наружного слоя, затем пробуем центр.
            var corner=new Vector3(x==0?-.44f:x==nx-1?.44f:0,
                y==0?-.44f:y==ny-1?.44f:0,z==0?-.44f:z==nz-1?.44f:0);
            byte id=grid.Get(Vector3Int.FloorToInt((p+Vector3.Scale(step,corner))*16));
            if(id==0)id=grid.Get(Vector3Int.FloorToInt(p*16));
            if(id==0)continue;
            PieceBox(ref count,basis,new Bounds(p,step),id);
            if(count==MaxPieces)return;
        }
        // Очень тонкая или почти разрушенная часть могла не попасть в выборку.
        if(start==count)
            for(int i=1;i<grid.counts.Length;i++)if(grid.counts[i]>0)
            {
                PieceBox(ref count,basis,grid.bounds,i);
                break;
            }
    }

    void LaunchLimb(int count,Bounds bounds,Vector3 origin,Vector3 cut,Vector3 axis,bool directed,
        float? volume=null,float power=1,Vector3 inherited=default,bool scrap=false)
    {
        if(limbCount==limbs.Length)
        {
            int oldest=0;
            for(int j=1;j<limbCount;j++)if(limbs[j].remaining<limbs[oldest].remaining)oldest=j;
            RemoveLimb(oldest);
        }
        ref var slot=ref limbs[limbCount++];
        var storage=slot.pieces;
        if(count>0)
        {
            storage??=new Piece[MaxPieces];
            System.Array.Copy(scratchPieces,storage,count);
            System.Array.Clear(scratchPieces,0,count);
        }
        var e=bounds.extents;
        var torque=Vector3.Cross((cut-origin).normalized,axis);
        slot=new Limb{pieces=storage,count=count,bounds=bounds,p=origin,
            v=inherited+axis*(15*power)+Vector3.up*(6+3*power)+Jitter()*5,
            spin=Vector3.ClampMagnitude(torque*(660*power)+Jitter()*360,950),
            q=Quaternion.identity,remaining=scrap?1.4f:Mathf.Max(14,blood.woundSeconds),
            radius=Mathf.Min(e.x,e.y,e.z),cut=cut-origin};
        if(volume.HasValue)slot.drip=LimitedDrip(volume.Value,blood.limbRate);
        else Blood(cut,axis,30,true,true,directed);
    }

    internal void ThrowLimb(BlockModelActor actor,ResidentLimbs.Joint joint,Vector3 axis,float vs,bool directed=false)
    {
        int mask=ResidentLimbs.Mask(joint);
        var cut=actor.Joint((int)joint).position/vs;
        Bounds bounds=default;
        bool found=false;
        int count=0;
        bool shown=!actor.GeometryHidden || rangeCamera;
        if(shown)Palette(actor);
        foreach(var pair in actor.Surfaces)
        {
            var surface=pair.Value;
            if((mask&(1<<pair.Key))==0 || !surface || !surface.gameObject.activeSelf || !surface.sharedMesh)continue;
            var basis=Matrix4x4.Scale(Vector3.one/vs)*surface.transform.localToWorldMatrix;
            var box=surface.sharedMesh.bounds;
            var b=TissueBody.Enclose(basis,box);
            if(found)bounds.Encapsulate(b);else bounds=b;
            found=true;
            if(shown && !CopySkin(surface,null,actor,basis,ref count))PieceBox(ref count,basis,box,8);
        }
        if(!found)return;
        Vector3 center=bounds.center;
        bounds.center=Vector3.zero;
        for(int j=0;j<count;j++)scratchPieces[j].transform=Matrix4x4.Translate(-center)*scratchPieces[j].transform;
        LaunchLimb(count,bounds,center,cut,axis,directed);
        BleedFromJoint(actor,(int)joint,vs);
    }


    void RemoveLimb(int i)
    {
        var spare=limbs[i].pieces;
        for(int j=0;j<limbs[i].count;j++)
        {
            if(spare[j].skin)ResidentModel.Free(spare[j].skin);
            spare[j]=default;
        }
        limbs[i]=limbs[--limbCount];
        limbs[limbCount]=new Limb{pieces=spare};
    }

    void StepLimbs(float dt)
    {
        for(int i=limbCount-1;i>=0;i--)
        {
            ref var l=ref limbs[i];
            l.remaining-=dt;
            if(l.remaining<=0 || l.p.y<0 || !w.ContainsXZ((int)l.p.x,(int)l.p.z)){RemoveLimb(i);continue;}
            DripBlood(ref l.drip,l.p+l.q*l.cut,l.v*.28f,blood.limbRate,blood.woundSeconds,dt);
            if(l.bounces>=2)
            {
                if(Obstacle(l.support))continue;
                l.bounces=0;
            }
            // За долгий полёт погрешность произведения выходит за допуск Matrix4x4.TRS.
            l.q=(l.q*Quaternion.Euler(l.spin*dt)).normalized;
            var up=Quaternion.Inverse(l.q)*Vector3.up;
            var e=l.bounds.extents;
            float height=Mathf.Abs(up.x)*e.x+Mathf.Abs(up.y)*e.y+Mathf.Abs(up.z)*e.z;
            float previous=l.height;
            l.height=height;
            if(!Move(ref l.p,ref l.v,dt,height,out var normal,out l.support,previous))continue;
            if(normal.y>.9f && l.v.y>=0)continue;
            if(l.bounces==0 && normal.y>.9f && e.sqrMagnitude>.38f)
                w.sound?.Play("Strike",SoundBus.Impact,l.p*w.sound.Scale,.36f,14,.62f);
            l.v=Vector3.Reflect(l.v,normal)*.32f;
            l.spin*=.48f;
            if(normal.y>.9f && ++l.bounces>=2)
            {
                var b=l.bounds.extents;
                var thin=b.x<=b.y && b.x<=b.z?Vector3.right:b.y<=b.z?Vector3.up:Vector3.forward;
                // Кладём ближайшей широкой гранью вниз, сохраняя азимут.
                var axis=l.q*thin;
                l.q=(Quaternion.FromToRotation(axis,axis.y<0?Vector3.down:Vector3.up)*l.q).normalized;
                l.p.y=l.support.y+1.024f+l.radius;
                l.height=l.radius;
                l.v=l.spin=Vector3.zero;
            }
        }
    }

    void ClearDebris()
    {
        used=overwrite=MoteCount=0;
        moteSeed=1057;
        ClearBleeding();
        while(limbCount>0) RemoveLimb(limbCount-1);
    }
}
