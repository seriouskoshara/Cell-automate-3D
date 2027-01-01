using UnityEngine;

// До контакта капля несёт объём в общем пуле частиц, затем в смеси клетки.
public partial class FreeParticles
{
    // Быстрая мелкая взвесь долетает дальше тяжёлых капель. Только отпечаток на
    // первой встреченной поверхности, без новой массы и без расхода слотов пула.
    internal void SprayBlood(Vector3 origin,Vector3 direction)
    {
        if(!reg.stainStyles[reg.blood].enabled)return;
        var cell=Vector3Int.FloorToInt(origin);
        if(!w.In(cell.x,cell.y,cell.z))return;
        int start=w.Idx(cell.x,cell.y,cell.z);
        if(!w.chunkLoaded[w.ChunkOf(start)] || !Passable(w.g[start]) || w.PaneAt(start) ||
            BodyManager.IsBodyCell(w,cell.x,cell.y,cell.z))return;
        var p=origin;
        var step=direction.normalized*.5f;
        for(int s=0;s<36;s++)
        {
            step.y-=.004f;
            for(int axis=0;axis<3;axis++)
            {
                p[axis]+=step[axis];
                int next=Mathf.FloorToInt(p[axis]);
                if(next==cell[axis])continue;
                cell[axis]=next;
                if(!w.In(cell.x,cell.y,cell.z))return;
                int i=w.Idx(cell.x,cell.y,cell.z);
                if(!w.chunkLoaded[w.ChunkOf(i)] || w.PaneAt(i) ||
                    BodyManager.IsBodyCell(w,cell.x,cell.y,cell.z))return;
                if(Passable(w.g[i]))continue;
                w.stains.Splash(i,reg.blood,axis,step[axis]*120,p);
                return;
            }
        }
    }

    internal bool ReleaseBlood(Vector3 pos,Vector3 velocity,float volume)
    {
        if(reg.blood==0 || !(volume>0))return false;
        if(TryAddTrail(pos,reg.blood,velocity,volume))
        {
            ref var drop=ref visuals[count-1];
            drop.bleeding=true;
            drop.touchedActor=true;
            return true;
        }
        // Рана уже в воде, касается пола или все слоты частиц заняты.
        return DepositBlood(pos,LiquidMix.Pure(reg.blood,volume),true);
    }

    bool DepositBlood(Vector3 pos,LiquidMix drop,bool created)
    {
        var cell=Vector3Int.FloorToInt(pos);
        if(!w.In(cell.x,cell.y,cell.z))return false;
        for(int y=cell.y;y<w.sy;y++)
        {
            int i=w.Idx(cell.x,y,cell.z), chunk=w.ChunkOf(i);
            if(!w.chunkLoaded[chunk] || w.PaneAt(i))return false;
            bool body=BodyManager.IsBodyCell(w,cell.x,y,cell.z);
            if(!body && ops.TryDeposit(i,drop,0,chunk))
            {
                if(created)ops.AddCreated(chunk,drop.Total);
                return true;
            }
            // Если капля села внутри проходимой травы, ищем поверхность над
            // стеблем, как над полной жидкостью. Твёрдую опору не пересекаем.
            if(!body && (IsLiquidId(w.g[i]) || Passable(w.g[i])))continue;
            // Срез лежащей конечности иногда попадает внутрь самой опоры.
            if(!created || y!=cell.y)return false;
        }
        return false;
    }
}

public partial class Projectiles
{
    internal BloodSettings blood=new();

    internal void Blood(Vector3 position,Vector3 axis,float loss,bool lethal,bool sever=false,bool directed=true)
    {
        if(!blood.enabled || fp==null || reg.blood==0 || blood.splashVolume<=0)return;
        float scale=sever?blood.sever:lethal?blood.fatal:blood.impact;
        int count=Mathf.RoundToInt((lethal?17:Mathf.Clamp(2+Mathf.RoundToInt(loss*.13f),3,10))*Mathf.Clamp(scale,0,4));
        axis.Normalize();
        if(sever)SeverSpray(position,axis);
        directed &= axis!=Vector3.zero;
        for(int i=0;i<count;i++)
        {
            float speed=Noise01();
            var scatter=Jitter();
            Vector3 velocity;
            if(directed)
            {
                // Первая капля летит по оси снаряда, остальные отклоняются только поперёк.
                // Гравитацию и столкновения считает обычный шаг частиц.
                var radial=scatter-axis*Vector3.Dot(scatter,axis);
                var ray=i==0 ? axis : (axis+Vector3.ClampMagnitude(radial,1)*.23f).normalized;
                velocity=ray*(30+speed*18);
                // В норме цвет появляется в момент удара самой капли.
                if(i<14 && fp.count>=fp.cap)fp.SprayBlood(position,ray);
            }
            else
            {
                velocity=axis*(5+speed*15)+scatter*8+Vector3.up*(lethal?6:3);
                if(i<14 && axis!=Vector3.zero)fp.SprayBlood(position,axis+scatter*(i==0?0:.32f));
            }
            fp.ReleaseBlood(position,velocity,Mathf.Min(.5f,blood.splashVolume));
        }
    }

    // Воксельное тело выдаёт только объём разрушенной ткани. Следы
    // на поверхностях не расходуют слоты частиц и не добавляют жидкость.
    internal void TissueBlood(TissueBody body,ActorHit hit,float vs)
    {
        if(body.channel.cells>0)TissueImpact(body,vs);
        if(!blood.enabled || fp==null || reg.blood==0 || body.BloodTenths==0)return;
        float volume=body.BloodVolume(vs);
        var point=body.BloodPoint(body.channel.cells>0?default:hit.point);
        var axis=body.channel.cells>0?body.channel.axis:hit.WoundAxis.normalized;
        float intensity=body.Alive?blood.impact:blood.fatal;
        bool splash=intensity>0 && blood.splashVolume>0;
        if(!splash || volume>=.125f)
        {
            // Небольшие ранения не заводят отдельный источник на каждую каплю.
            float slow=splash?Mathf.Min(1,volume*.25f):volume;
            if(woundCount<wounds.Length && StartWound(body.actor,body.Stump(body.BloodPart),point,vs,slow))
                volume-=slow;
        }
        if(!(volume>0) || !splash)return;
        var origin=point/vs;
        StainWound(origin,axis,intensity);
        // Порции собираются на весь залп. Даже микроскопическая рана даёт
        // не больше одной частицы, крупное попадание не теряет остаток.
        float size=Mathf.Clamp(blood.splashVolume,1f/64,.5f);
        int count=Mathf.Max(1,Mathf.CeilToInt(volume/size));
        float drop=volume/count;
        for(int i=0;i<count;i++)
        {
            var scatter=Jitter();
            Vector3 velocity;
            if(hit.FromShot)
            {
                var radial=scatter-axis*Vector3.Dot(scatter,axis);
                var ray=i==0?axis:(axis+Vector3.ClampMagnitude(radial,1)*.23f).normalized;
                velocity=ray*(30+Noise01()*18);
            }
            else velocity=axis*(5+Noise01()*15)+scatter*8+Vector3.up*3;
            fp.ReleaseBlood(origin,velocity,i+1==count?volume-drop*i:drop);
        }
    }

    void StainWound(Vector3 origin,Vector3 axis,float intensity)
    {
        if(intensity<=0)return;
        if(axis==Vector3.zero)axis=Vector3.down;
        int n=Mathf.Clamp(Mathf.CeilToInt(intensity),1,4);
        fp.SprayBlood(origin,axis);
        for(int i=1;i<n;i++)fp.SprayBlood(origin,axis+Jitter()*.32f);
    }

    struct Drip
    {
        internal float age,credit;
        internal bool limited;
        internal float volume,seconds;
        internal int count,emitted;
    }

    Drip LimitedDrip(float volume,int rate)
    {
        var drip=new Drip{limited=true};
        if(!blood.enabled || reg.blood==0 || volume<=0 || rate<=0 ||
            blood.dripVolume<=0 || blood.woundSeconds<=0)return drip;
        drip.volume=volume;
        drip.seconds=Mathf.Min(blood.woundSeconds,Mathf.Clamp(volume*4,.5f,6));
        int drops=Mathf.CeilToInt(volume/Mathf.Clamp(blood.dripVolume,1f/64,1f/16));
        drip.count=Mathf.Clamp(drops,1,Mathf.Max(1,Mathf.CeilToInt(rate*drip.seconds*.6f)));
        return drip;
    }

    internal bool StartWound(BlockModelActor actor,int part,Vector3 point,float vs,float volume,bool limb=false)
    {
        var drip=LimitedDrip(volume,limb?blood.limbRate:blood.woundRate);
        if(drip.count==0 || !actor)return false;
        var anchor=actor.Joint(part);
        if(!anchor)return false;
        AddSource(new Source{actor=actor,root=actor.transform,part=part,vs=vs,
            local=anchor.InverseTransformPoint(point),drip=drip});
        return true;
    }

    // Кровь от разрыва сосудов делится между срезами, независимо от
    // числа дочерних суставов. Объём самих уцелевших тканей не расходуем.
    internal float SeverBlood(BlockModelActor actor,int part,Vector3 point,float vs,Vector3 axis,float share=1)
    {
        // У отрыва взрывом или реакцией нет пулевого канала. При совпадении
        // с попаданием WorldAudio оставляет один акцент на весь залп.
        w.sound?.Wound(point,false,true,false);
        if(!blood.enabled || fp==null || reg.blood==0)return 0;
        StainWound(point/vs,axis,blood.sever);
        SeverSpray(point/vs,axis.normalized,share);
        float extra=Mathf.Clamp(blood.severVolume,0,4)*share;
        float detached=extra/3;
        StartWound(actor,part,point,vs,extra-detached);
        return detached;
    }

    // Отдельный пул и генератор, чтобы брызги не меняли баллистику и объём жидкости.
    struct BloodFleck
    {
        internal Vector3 p,v;
        internal float life,size;
        internal Color tint;
    }

    readonly BloodFleck[] flecks=new BloodFleck[512];
    readonly System.Random sprayRandom=new System.Random(731);
    int fleckCount;
    internal int SprayCount=>fleckCount;
    float SprayUnit()=>(float)sprayRandom.NextDouble();

    // Веер у входа и узкая струя за выходом канала — только изображение.
    // Без выхода оставляем лишь обратный веер. Физические капли и следы
    // по-прежнему оплачены единственным объёмом разрушенной ткани.
    void TissueImpact(TissueBody body,float vs)
    {
        var c=body.channel;
        bool sever=body.lostParts.Count>0;
        w.sound?.Wound(c.entry,c.bone,sever,!body.Alive);
        if(body.actor.GeometryHidden && !rangeCamera)return;
        int outer=c.outer;
        if((body.human?ResidentModel.Garment(outer) || outer is >=12 and <=18:outer<=16) ||
            outer is 85 or 86 or 90 or 97 or 98 or >=102 and <=105)
        {
            Palette(body.actor);
            ScatterMotes(c.entry/vs,-c.axis,debrisColors[outer],6,1.9f,15,.17f,false);
        }
        float weight=body.Alive?blood.impact:blood.fatal;
        if(!blood.enabled || reg.blood==0 || blood.splashVolume<=0 || weight<=0 || body.BloodTenths<=0)return;
        float strength=Mathf.Clamp01(Mathf.Sqrt(c.cells/1400f));
        int count=Mathf.RoundToInt((3+strength*14)*Mathf.Clamp(weight,0,4));
        // Один лимит на весь залп. Распределяем визуальные капли между
        // реальными входами, не умножая расход крови и число источников.
        int channels=Mathf.Max(1,body.ChannelCount);
        int perTrace=(count+channels-1)/channels;
        var frame=Quaternion.identity;
        float phase=6.28f*SprayUnit();
        for(int i=0;i<count && fleckCount<flecks.Length;i++)
        {
            if(i%perTrace==0)
            {
                if(body.ChannelCount>1)c=body.ChannelAt(i/perTrace);
                frame=Quaternion.FromToRotation(Vector3.forward,c.axis);
            }
            bool exit=c.through && (i%perTrace)%3!=0;
            var lateral=Radial(frame,phase+2.399963f*i);
            float s=SprayUnit();
            var ray=((exit?c.axis:-c.axis)+lateral*((exit?.52f:1.55f)*s)).normalized;
            var speed=(exit?38:18)*(.42f+SprayUnit()*.67f);
            flecks[fleckCount++]=new BloodFleck{
                p=(exit?c.exit:c.entry)/vs,v=ray*speed+Vector3.up*3,
                life=.13f+SprayUnit()*.21f,size=.035f+SprayUnit()*.075f,
                tint=new Color(.39f+.53f*SprayUnit(),.018f,.033f,0)
            };
        }
    }

    void SeverSpray(Vector3 origin,Vector3 axis,float share=1)
    {
        int total=Mathf.RoundToInt(24*share*Mathf.Clamp(blood.sever,0,4));
        if(total==0)return;
        if(axis==Vector3.zero)axis=Vector3.up;
        for(int i=0;i<total && fleckCount<flecks.Length;i++)
        {
            var scatter=new Vector3(SprayUnit()-.5f,SprayUnit()-.5f,SprayUnit()-.5f).normalized;
            var ray=(scatter+axis*(i%3==0?-.65f:1.15f)).normalized;
            if(i%4==0)fp.SprayBlood(origin,ray+Vector3.down*.55f);
            ref var f=ref flecks[fleckCount++];
            f.p=origin;
            f.v=ray*(9+24*SprayUnit())+Vector3.up*6;
            f.life=.28f+.42f*SprayUnit();
            f.size=.075f+.16f*SprayUnit();
            f.tint=new Color(.32f+.55f*SprayUnit(),.008f,.018f,0);
        }
    }

    void StepSpray(float dt)
    {
        if(!blood.enabled){fleckCount=0;return;}
        for(int i=fleckCount-1;i>=0;i--)
        {
            ref var f=ref flecks[i];
            f.life-=dt;
            if(f.life<=0 || Move(ref f.p,ref f.v,dt,0,out _,out _))
                f=flecks[--fleckCount];
        }
    }

    void DrawSpray(float vs,ref int n)
    {
        if(fleckCount==0)return;
        if(n>0){Draw(n,true);n=0;}
        var shape=fp?.DropMesh;
        for(int i=0;i<fleckCount;i++)
        {
            ref var f=ref flecks[i];
            if(n==buf.Length){Draw(n,true,shape);n=0;}
            float width=f.size*vs*Mathf.Min(1,f.life*10)*(fromEyes?.68f:1);
            float length=width*(1+Mathf.Min(2,f.v.magnitude*.065f));
            colors[n]=f.tint;
            buf[n++]=Matrix4x4.TRS(f.p*vs,Quaternion.FromToRotation(Vector3.forward,f.v),
                new Vector3(width,width,length));
        }
        if(n>0){Draw(n,true,shape);n=0;}
    }

    void LimitedFlow(ref Drip drip,Vector3 position,Vector3 velocity,float dt)
    {
        if(drip.emitted>=drip.count)return;
        if(!blood.enabled || fp==null || reg.blood==0){drip.emitted=drip.count;return;}
        drip.age+=dt;
        float t=Mathf.Min(1,drip.age/drip.seconds);
        // Интеграл убывающего расхода. Падение FPS не умножает дозу.
        int due=t>=1?drip.count:Mathf.FloorToInt(drip.count*t*(2-t));
        float drop=drip.volume/drip.count;
        while(drip.emitted<due)
        {
            float amount=drip.emitted+1==drip.count?drip.volume-drop*drip.emitted:drop;
            var flow=velocity+Vector3.down*(2+Noise01()*3)+Jitter()*(1.9f+3*(1-t));
            if(!fp.ReleaseBlood(position,flow,amount))break;
            drip.emitted++;
        }
    }

    struct Source
    {
        internal BlockModelActor actor;
        internal Transform root;
        internal ActorLife life;
        internal FallenBody corpse;
        internal int part;
        internal Vector3 local;
        internal float vs;
        internal Drip drip;
        internal float restTime,released;
    }

    readonly Source[] wounds=new Source[64];
    int woundCount;

    void ClearBleeding()
    {
        System.Array.Clear(wounds,0,woundCount);
        woundCount=0;
        fleckCount=0;
    }

    void AddSource(Source source)
    {
        if(woundCount<wounds.Length){wounds[woundCount++]=source;return;}
        int oldest=0;
        for(int i=1;i<woundCount;i++)if(wounds[i].drip.age>wounds[oldest].drip.age)oldest=i;
        wounds[oldest]=source;
    }

    void BleedFromJoint(BlockModelActor actor,int part,float vs)
    {
        if(!blood.enabled || reg.blood==0 || blood.woundRate<=0 || blood.woundSeconds<=0)return;
        // После потери оружия пересобирается иерархия. Храним номер сустава,
        // а не Transform старого предплечья.
        AddSource(new Source{actor=actor,root=actor.transform,part=part,vs=vs});
    }

    internal void BleedAfterDeath(PlayerController target,FallenBody corpse,float vs)
    {
        // У анатомического тела оставшаяся доза из ран следует за позой
        // при падении. Смерть сама по себе не создаёт ещё одну лужу.
        if(target.life.UsesTissue || !blood.enabled || reg.blood==0 || blood.corpseSeconds<=0)return;
        var actor=target.Actor;
        int part=target.ImpactPart;
        var point=target.life.Last.point;
        Vector3 local=default;
        if(actor)
        {
            if(part==0)part=actor.model.rig?.spine??0;
            var anchor=actor.Joint(part);
            if(actor.Surfaces.TryGetValue(part,out var surface) && surface && surface.gameObject.activeSelf)
            {
                var b=surface.sharedMesh.bounds;
                var p=point==default?b.center:b.ClosestPoint(surface.transform.InverseTransformPoint(point));
                local=anchor.InverseTransformPoint(surface.transform.TransformPoint(p));
            }
        }
        AddSource(new Source{actor=actor,root=target.Visual,life=target.life,part=part,local=local,vs=vs,corpse=corpse});
    }

    void DripBlood(ref Drip drip,Vector3 position,Vector3 velocity,int rate,float duration,float dt)
    {
        if(drip.limited){LimitedFlow(ref drip,position,velocity,dt);return;}
        float start=drip.age;
        drip.age+=dt;
        if(!blood.enabled || fp==null || reg.blood==0 || blood.dripVolume<=0 || rate<=0 || duration<=start)return;
        // Интеграл линейного затухания, без округления «капель за кадр».
        float end=Mathf.Min(drip.age,duration);
        drip.credit+=Mathf.Min(rate,50)*(end-start)*(1-.4f*(start+end)/duration);
        // При небольшом расходе последняя капля может быть неполной.
        while(drip.credit>=1 || end==duration && drip.credit>1e-5f)
        {
            float portion=Mathf.Min(1,drip.credit);
            drip.credit-=portion;
            float t=Noise01();
            var flow=velocity+Vector3.down*(2+t*3)+Jitter()*(1.9f+3*(1-start/duration));
            fp.ReleaseBlood(position,flow,portion*Mathf.Min(.5f,blood.dripVolume));
        }
    }

    void StepBleeding(float dt)
    {
        if(!blood.enabled || fp==null || reg.blood==0){ClearBleeding();return;}
        for(int i=woundCount-1;i>=0;i--)
        {
            ref var s=ref wounds[i];
            bool dead=s.corpse!=null;
            float duration=dead?blood.corpseSeconds:blood.woundSeconds;
            if(!s.root || !s.root.gameObject.activeInHierarchy || dead && (!s.life.Dead || !s.corpse.Visible) ||
                (s.drip.limited ? s.drip.emitted>=s.drip.count || s.drip.age>s.drip.seconds+1 :
                    s.drip.age>=duration && (!dead || blood.poolVolume<=0 || s.restTime>=duration)))
            {
                s=wounds[--woundCount];
                wounds[woundCount]=default;
                continue;
            }
            var node=s.actor?s.actor.Joint(s.part):s.root;
            if(!node)continue;
            var p=node.TransformPoint(s.local)/s.vs;
            DripBlood(ref s.drip,p,Vector3.zero,dead?blood.corpseRate:blood.woundRate,duration,dt);
            if(dead && blood.poolVolume>0 && s.corpse.Resting) Drain(ref s,p,duration,dt);
        }
    }

    // Интеграл убывающего расхода. Выдаём по четверти клетки и точный
    // остаток в конце, чтобы ни число кадров, ни высота раны не меняли объём.
    void Drain(ref Source s,Vector3 position,float duration,float dt)
    {
        s.restTime=Mathf.Min(duration,s.restTime+dt);
        float t=s.restTime/duration;
        float expected=Mathf.Min(blood.poolVolume,24)*t*(2-t);
        float left=expected-s.released;
        while(left>=LiquidSystem.Unit || t>=1 && left>0)
        {
            float amount=Mathf.Min(left,LiquidSystem.Unit);
            if(!fp.ReleaseBlood(position,Vector3.down*4,amount))break;
            s.released+=amount;
            left-=amount;
        }
    }
}
