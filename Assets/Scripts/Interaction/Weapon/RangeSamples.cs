using UnityEngine;
using Source=RangeCatalog.Source;

public partial class Projectiles
{
    internal void ResidentShot(int id,Vector3 start,Vector3 barrel,Vector3 direction,Vector3 target)
    {
        var round=Shooter.ResidentRound;
        MuzzleFlash(start+barrel,direction,round,resident:true);
        Spawn(start,direction*round.speed,target,round,barrel,id);
    }

    internal bool EmitSubstance(Vector3 cell,byte material,Vector3 velocity,bool special)
    {
        var q=Vector3Int.FloorToInt(cell);
        if(material==0 || material>=reg.n || !w.In(q.x,q.y,q.z))return false;
        int idx=w.Idx(q.x,q.y,q.z);
        if(!w.chunkLoaded[w.ChunkOf(idx)] || w.g[idx]!=0 || w.PaneAt(idx))return false;
        if(reg.kind[material] is MatKind.Effect or MatKind.Gas)
        {
            ops.Create(idx,material);
            if(special)
            {
                var color=ShotAppearance.Neon(library.materials[material].color,new Color(.72f,.28f,1));
                ops.TrackShot(idx,material,color);
            }
            w.TouchAwake(idx);
            return true;
        }
        if(!fp.TryAddTrail(cell,material,velocity))return false;
        if(special)fp.IlluminateLast(ShotAppearance.Neon(library.materials[material].color,new Color(.72f,.28f,1)),contact:true);
        return true;
    }

    internal void EjectCase(Vector3 breech,Quaternion frame,int side,float scale)
    {
        var launch=frame*new Vector3(side==0?-5:5,4,-12);
        EmitChip(Kind.Shell,breech,launch,scale,3.8f,new Color(.72f,.08f,.026f));
    }
}

internal sealed partial class WeaponRange
{
    internal Source source;
    int drops;
    float nextDrop;
    internal PlayerController Victim=>combat.Enemy;
    internal bool CanSample=>nextDrop<=0 && drops==0;
    internal byte Substance=>GunMaterial.Resolve(gun.programs[0][0],lib,reg);
    internal float ContactAmount=>Life==null?0:Life.surface[
        reg.surfaces.profiles[Substance].role==SurfaceRole.Heat?reg.surfaces.fire:Substance];

    internal void Reload()
    {
        if(Nodes!=null){Nodes.Reload();return;}
        pair=false;
        if(!gun.Manual){gun.Reload();return;}
        gun.LoadChamber();
    }

    // Стрелянные гильзы освобождаются при полном открытии шарнира, как в Shooter.
    void Eject(int spent)
    {
        var frame=Quaternion.LookRotation(aim-muzzle);
        for(int i=0;i<2;i++)
        {
            if((spent&(1<<i))==0)continue;
            var breech=ports[i]-Vector3.forward*lengths[i];
            var open=pivot+breakAngle*(breech-pivot);
            shots.EjectCase(muzzle+frame*open,frame*breakAngle,i,1);
        }
    }

    bool FireSample()
    {
        if(!CanSample)return false;
        Vector3 axis=(aim-muzzle).normalized;
        if(source==Source.Touch)
        {
            if(Life==null)return false;
            Life.ApplyMaterial(Substance,.3f,reg.surfaces,aim*Unit);
        }
        else if(source==Source.Rifle)
            shots.ResidentShot(1,muzzle-axis*4,axis*4,axis,aim);
        else if(source==Source.Pickup)
            shots.Effects.Pickup(aim,muzzle,null,gun.Appearance(gun.Preview(0).round).core);
        else
        {
            drops=source switch {
                Source.Projectile=>1,Source.Pulse or Source.Death or Source.Wound=>12,_=>10
            };
            Drop();
        }
        nextDrop=.055f;
        ShotsFired++;
        dirty=true;
        return true;
    }

    void StepSample(float h)
    {
        nextDrop-=h;
        if(drops>0 && nextDrop<=0){Drop();nextDrop=.055f;}
        if(source==Source.Shield || gun.Shield)particles.ReflectIncoming(muzzle,6);
    }

    void Drop()
    {
        bool radial=source is Source.Pulse or Source.Death or Source.Wound;
        bool special=source is Source.Jet or Source.Projectile or Source.Pulse;
        byte substance=Substance;
        var axis=(aim-muzzle).normalized;
        do
        {
            drops--;
            Vector3 p=aim-axis*9;
            Vector3 v=axis*6;
            if(radial)
            {
                var dir=Quaternion.Euler(0,drops*30,0)*Vector3.forward;
                p+=dir*2;
                v=dir*6;
            }
            else switch(source)
            {
                case Source.Projectile:p=aim-axis*17;v=axis*60;break;
                case Source.Jet:p=aim-axis*8;v=axis*28;break;
                case Source.Trail:p-=axis*drops;v=default;break;
                case Source.Shield:p=muzzle+axis*16;v=-axis*52;break;
            }
            shots.EmitSubstance(p,substance,v,special);
        }while(radial && drops>0);
    }
}
