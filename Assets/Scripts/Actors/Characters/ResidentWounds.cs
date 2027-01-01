using UnityEngine;
using Joint=ResidentLimbs.Joint;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal float stagger;
        internal WoundBurst wounds;
        internal float LegPace
        {
            get
            {
                if(motor!=null && anatomy!=null)return motor.MoveFactor;
                if(life?.tissue!=null)return life.tissue.Pace;
                bool left=(missing&(1<<8))!=0,right=(missing&(1<<9))!=0;
                if(!left && !right)return 1;
                if(!Person)return left && right ? .18f : .53f;
                const int forearms=(1<<10)|(1<<11);
                return (missing&forearms)==forearms?0:.18f;
            }
        }
    }

    // Учитываем попадания по каждой части отдельно. Порядок обхода
    // дробин в массиве не должен обнулять уже набранный урон по руке.
    internal struct WoundBurst
    {
        internal float remaining,loss;
        float[] damage;
        Joint strongest;

        internal Joint Record(int hitPart,float amount,bool lethal,int missing)
        {
            if(remaining<=0)
            {
                loss=0;
                strongest=default;
                if(damage!=null)System.Array.Clear(damage,0,damage.Length);
            }
            remaining=.11f;
            loss+=amount;
            var part=(Joint)hitPart;
            if((ResidentLimbs.Mask(part)&~missing)!=0)
            {
                damage??=new float[14];
                damage[(int)part]+=amount;
                if(damage[(int)part]>damage[(int)strongest])strongest=part;
                if(damage[(int)part]>=48 && (part!=Joint.Head || lethal))return part;
            }
            return lethal && loss>=64 && (ResidentLimbs.Mask(strongest)&~missing)!=0 ? strongest : default;
        }
    }

    // Снаряд сначала встречает общий объём тела. Только при подтверждённом
    // попадании проверяем луч против локальных границ частей текущей позы.
    internal static int StruckPart(BlockModelActor actor,Vector3 point,Vector3 direction)
    {
        if(!actor)return 0;
        if(actor.tissue!=null)return actor.tissue.Part(point);
        if(actor.grown!=null && actor.grown.Part(point) is int hit && hit>0)return hit;
        int part=0;
        float best=float.PositiveInfinity;
        float back=actor.ModelUnit*.5f;
        foreach(var pair in actor.Surfaces)
        {
            var surface=pair.Value;
            if(!surface || !surface.gameObject.activeSelf || !surface.sharedMesh)continue;
            var inv=surface.transform.worldToLocalMatrix;
            var d=inv.MultiplyVector(direction);
            var ray=new Ray(inv.MultiplyPoint3x4(point-direction*back),d);
            var b=surface.sharedMesh.bounds;
            float t;
            var contact=inv.MultiplyPoint3x4(point);
            if(b.Contains(contact))
            {
                // У согнутой руки и груди границы пересекаются. Выбираем объём,
                // внутри которого находится сама точка контакта.
                t=-1+Mathf.Clamp01((contact-b.center).sqrMagnitude/Mathf.Max(.001f,b.extents.sqrMagnitude));
            }
            else if(b.Contains(ray.origin))t=0;
            else if(b.IntersectRay(ray,out t)) t/=d.magnitude;
            else continue;
            if(t<best){best=t;part=pair.Key;}
        }
        return part;
    }

    void Wound(Creature c,ActorHit hit,float loss)
    {
        if(c.body==null || loss<=0 || hit.point==default)return;
        var axis=hit.WoundAxis;
        // Damaged вызывается уже после учёта защиты, перед списанием HP.
        bool lethal=c.life.UsesTissue?c.life.Dead:loss>=c.life.HP;
        var fx=shooter.Shots;
        // Для воксельной анатомии кровь выдаётся в ApplyWounds один раз за залп.
        if(!c.life.UsesTissue)fx.Blood(hit.point/vs,axis,loss,lethal,directed:hit.FromShot);
        if(c.life.UsesTissue)
        {
            if(c.wounds.remaining<=0)c.wounds.loss=0;
            c.wounds.remaining=.11f;c.wounds.loss+=loss;
            if(c.wounds.loss>=30 && c.stagger<=0)
            {
                c.body.BreakStrike();CancelAim(c);c.charge=0;c.drive=default;
                c.stagger=.2f;c.cooldown=Mathf.Max(c.cooldown,.38f);
            }
            return;
        }
        WoundGrowth(c,c.body.ImpactPart,loss);
        if(!c.Person || !c.body.Actor || c.growing>0)return;
        var joint=c.wounds.Record(c.body.ImpactPart,loss,lethal,c.missing);
        if(c.wounds.loss>=30 && c.stagger<=0)
        {
            c.body.BreakStrike();
            CancelAim(c);
            c.charge=0;
            c.drive=Vector3.zero;
            c.stagger=Mathf.Min(.28f,.12f+c.wounds.loss*.002f);
            c.cooldown=Mathf.Max(c.cooldown,.38f);
        }
        if(!c.dressed || joint==default)return;
        int mask=ResidentLimbs.Mask(joint);
        if((mask&~c.missing)==0)return;
        if(Autonomy(c.anatomy,(int)joint)==null)fx.ThrowLimb(c.body.Actor,joint,axis,vs,hit.FromShot);
        if(Detach(c,joint,out _,true))
        {
            world.sound?.Play("Strike",SoundBus.Impact,hit.point,.64f,23,.72f,.018f);
        }
    }
}
