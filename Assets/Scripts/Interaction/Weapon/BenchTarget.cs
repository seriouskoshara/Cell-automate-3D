using UnityEngine;

// Изолированная мишень. Никаких ссылок на игрока, его мир или очередь событий.
internal sealed class BenchTarget
{
    internal readonly ActorLife life=new();
    internal bool armored => life.settings.physical>0;

    internal void Reset(bool armor)
    {
        life.Reset();
        life.settings.physical=armor ? .25f : 0;
    }

    internal string Hit(GunRound round, MaterialLibrary library, MaterialRegistry registry)
    {
        if(life.Dead) return "Мишень поражена";
        float hp=life.HP;
        byte body=GunMaterial.Resolve(round.body,library,registry);
        ActorCombat.HitByRound(life,registry.surfaces,round,body,round.effect,Vector3.zero,Vector3.zero);
        float direct=hp-life.HP;
        float before=life.HP;
        if(round.Explodes(GunCard.Contact))
            life.Hit(new ActorHit(round.BlastDamage,DamageType.Blast,"Взрыв"));
        string coating="";
        for(int i=1;i<registry.n;i++)
            if(life.surface[i]>0) coating+=(coating=="" ? "" : ", ")+library.materials[i].name;
        return $"Удар −{direct:0.##} HP    /    Взрыв −{before-life.HP:0.##} HP    /    Слой · "+(coating==""?"нет":coating);
    }
}
