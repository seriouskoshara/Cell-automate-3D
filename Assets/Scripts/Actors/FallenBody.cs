using UnityEngine;

// Здоровье, добыча и место гибели фиксируются в момент удара. Состояние
// физического тела и накопленное время переживают выгрузку модели.
internal sealed class FallenBody
{
    const float Interval=1f/120;
    readonly FallMotion motion;
    PlayerController body;
    float remainder,probeDelay;

    internal bool Visible=>body!=null;
    internal bool Resting=>motion.Resting;
    internal bool Sleeping=>motion.Sleeping;
    internal Vector3 Center=>motion.Center;

    internal FallenBody(PlayerController source,float voxelSize,Projectiles effects=null)
    {
        motion=new FallMotion(source,voxelSize);
        Attach(source);
        effects?.BleedAfterDeath(source,this,voxelSize);
    }

    internal void Attach(PlayerController source)
    {
        body=source;
        body.SetHiddenFromPlayer(false);
        probeDelay=0;
        if(body.Actor)
        {
            body.Actor.BeginFall();
            new WeaponMount(body.Actor).SetVisible(false);
        }
        else body.Visual.localScale=new Vector3(body.radius*2,body.StandingHeight*.5f,body.radius*2);
        motion.Apply(body);
    }

    internal void Unload()
    {
        body?.Dispose();
        body=null;
    }

    internal void Step(float dt)
    {
        if(dt<=0 || body==null)return;
        if(motion.Sleeping)
        {
            probeDelay-=dt;
            if(probeDelay>0)return;
            probeDelay=.2f;
            if(motion.Supported(body))return;
        }
        remainder+=dt;
        if(remainder<Interval)return;
        while(remainder>=Interval && !motion.Sleeping)
        {
            remainder-=Interval;
            motion.Step(body,Interval);
        }
        if(motion.Sleeping)remainder=0;
        motion.Apply(body);
    }
}
