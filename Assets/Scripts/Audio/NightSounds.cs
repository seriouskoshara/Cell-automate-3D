using UnityEngine;

internal sealed partial class WorldAudio
{
    float nightLevel,tension,nextBeat,nextNight,nextRattle,nextSnarl;
    string lastNight;
    Vector3 changedAt;
    bool changed,divided;

    void ResetNight()
    {
        nightLevel=tension=nextBeat=nextNight=nextRattle=nextSnarl=0;
        lastNight=null;
        changed=false;
    }

    // При массовой мутации оставляем ближайший источник. Публикация
    // может произойти на паузе, позицию озвучим в первом кадре мира.
    internal void MutationAt(Vector3 position,bool split)
    {
        if(!Near(position,18) || changed && (position-ears).sqrMagnitude>=(changedAt-ears).sqrMagnitude) return;
        changed=true;
        changedAt=position;
        divided=split;
    }

    void AfterMutation()
    {
        changed=false;
        Play(divided?"Bellow":"Rattle",SoundBus.Mutant,changedAt,.71f,18,Vary(.13f));
        nextRattle=time+2.6f;
        Music?.Activity.Raise(MusicState.Growth);
    }

    // Учащается ритм пар ударов, а не только высота записи.
    void Tension(float dt,float health,float warning)
    {
        float stress=health>0 ? Mathf.Max(warning,Mathf.InverseLerp(.36f,.06f,health)) : 0;
        tension=Mathf.MoveTowards(tension,stress,dt*(stress>tension?2:.58f));
        if(Music!=null) Music.Tension=tension;
        if(health<=0 || tension<.08f || time<nextBeat) return;
        float pitch=(.97f+.25f*tension)*Vary(.025f);
        nextBeat=time+Mathf.Lerp(.99f,.57f,tension)*Vary(.035f);
        Play("Heart",SoundBus.Heart,ears,.09f+.45f*tension,1,pitch,local:true);
    }

    // Только звуковой фон. У скрипа есть реальная точка на деревянной
    // конструкции, у далёкого голоса — неподвижное направление в мире.
    void NightCall(float night,float sky,bool wood,Vector3 timber)
    {
        if(night<.55f || submerged || tension>.15f)
        {
            nextNight=0;
            return;
        }
        if(nextNight==0) nextNight=time+random.Next(6,13);
        if(time<nextNight) return;
        nextNight=time+random.Next(17,38);
        if(wood)
        {
            Play("Timber",SoundBus.Ambient,timber,.49f*night,13,Vary(.16f));
            return;
        }
        if(sky<.5f) return;
        float angle=(float)random.NextDouble()*2*Mathf.PI;
        var position=ears+new Vector3(Mathf.Cos(angle),.14f,Mathf.Sin(angle))*random.Next(19,31);
        bool howl=lastNight!="Howl" && random.Next(3)!=0;
        lastNight=howl?"Howl":"Owl";
        Play(lastNight,SoundBus.Ambient,position,.65f*night*sky,70,Vary(.12f));
    }

    // Циклы могут пройти мимо носителя. Учитываем его собственные
    // изменения, включая наследуемые, и потерю человечности.
    internal static float MutationVoice(VillagePopulation.Creature c)
    {
        int count=c.traits.Count;
        if(count==0) return 0;
        if(c.HasGrowth)
        {
            foreach(var e in c.history) if(e.failed && !e.divided) count--;
            if(count<=0) return 0;
        }
        return Mathf.Clamp01(.22f+.11f*count+(100-c.humanity)*.006f);
    }

    void MutantCall(VillagePopulation.Creature c,float mutation,bool pain)
    {
        if(mutation<=0 || time<nextSnarl || !Near(c.position,25)) return;
        nextSnarl=time+1.35f;
        Play(pain?"Bellow":"Snarl",SoundBus.Mutant,c.position,.21f+.53f*mutation,
            25,(1.13f-.34f*mutation)*Vary(.07f),pain?.08f:.035f);
    }

    void Rattle(VillagePopulation.Creature c,float mutation,bool ambush)
    {
        if(time<nextRattle || mutation<=0 || !Near(c.position,11)) return;
        nextRattle=time+(ambush?1.6f:3.6f);
        Play("Rattle",SoundBus.Mutant,c.position,(ambush?.69f:.38f)*(.62f+.38f*mutation),
            11,(1.09f-.24f*mutation)*Vary(.06f));
    }
}
