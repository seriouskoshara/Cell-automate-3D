using UnityEngine;
using Creature=VillagePopulation.Creature;

internal sealed partial class WorldAudio
{
    bool growthPlaying,wasPaused;
    internal static readonly string[] GrowthProfiles={
        "GrowthMaleYoung","GrowthMaleAdult","GrowthMaleSenior",
        "GrowthFemaleYoung","GrowthFemaleAdult","GrowthFemaleSenior"};

    internal static (string key,float pitch) GrowthVoice(Creature c)
    {
        var resident=c.resident;
        bool woman=resident?.woman??false;
        int age=resident?.age??45;
        string key=GrowthProfiles[(woman?3:0)+(age<35?0:age<60?1:2)];
        // Siblings from mitosis keep the parent's voice. No simulation RNG draws.
        return (key,.96f+.01f*((uint)c.root*37u%9));
    }

    internal static float[] ReadVoice(AudioClip clip)
    {
        if(!clip || clip.channels!=1)return null;
        var source=new float[clip.samples];
        if(source.Length==0 || !clip.GetData(source,0))return null;
        if(clip.frequency==VillageSynth.Rate)return source;
        double step=(double)clip.frequency/VillageSynth.Rate;
        var pcm=new float[(int)(source.Length/step)];
        for(int i=0;i<pcm.Length;i++)
        {
            double index=i*step;
            int j=(int)index;
            pcm[i]=Mathf.Lerp(source[j],source[System.Math.Min(j+1,source.Length-1)],(float)(index-j));
        }
        return pcm;
    }

    void BuildGrowthVoices()
    {
        var intake=ReadVoice(Pick("GrowthIn"));
        var release=ReadVoice(Pick("GrowthOut"));
        if(intake==null || release==null)return;
        var inhale=VillageSynth.Pressure(intake);
        var exhale=VillageSynth.Pressure(release);
        for(int i=0;i<GrowthProfiles.Length;i++)
        {
            var key=GrowthProfiles[i];
            var cry=ReadVoice(Pick(key));
            if(cry==null)continue;
            var air=VillageSynth.Reaction(cry,inhale,exhale,i);
            Generate("In"+key,air.inhale);
            Generate("Cry"+key,cry);
            Generate("Out"+key,air.exhale);
        }
    }

    internal void GrowthCues(GrowthScene shot,Creature c,float previous)
    {
        if(!growthPlaying)
        {
            wasPaused=paused;
            Listen(ears,right,true);
            growthPlaying=true;
        }
        bool Crossed(float at)=>previous<at && at<=shot.time;
        void CueAt(float at,string key,float gain,float pitch,SoundBus bus=SoundBus.Effect)
        {
            if(Crossed(at))Play(key,bus,ears,gain,1,pitch,local:true,preview:true,growthCue:true);
        }
        var (voice,pitch)=GrowthVoice(c);
        void Vocal(float at,string prefix,float gain)
        {
            if(!Crossed(at))return;
            string key=prefix+voice;
            if(prefix=="Cry" && !clips.ContainsKey(key))key=voice;
            Play(key,SoundBus.Speech,ears,gain,1,pitch,local:true,preview:true,growthCue:true);
        }
        CueAt(.04f,"Heart",.55f,.94f,SoundBus.Heart);
        Vocal(.21f,"In",.78f);
        CueAt(.83f,"Heart",.64f,1.08f,SoundBus.Heart);
        CueAt(1.11f,"GrowthStrain",shot.repair?.16f:.29f,.95f+.09f*shot.variation);
        Vocal(GrowthScene.Tear-.055f,"Cry",shot.repair?.36f:.83f);
        if(!shot.repair)
        {
            CueAt(GrowthScene.Tear,"GrowthTear",.71f,.93f+.12f*shot.variation);
            CueAt(GrowthScene.Sprout,"GrowthUnfold",shot.inside?.51f:.56f,.92f+.12f*shot.variation);
            // This low layer lasts through the exhale. Keep it below the
            // resident's breath even when the full mutation bus is enabled.
            CueAt(GrowthScene.Sprout,"Rattle",.105f,.99f+shot.variation*.1f,SoundBus.Mutant);
            if(shot.inside)CueAt(2.42f,"Heart",.37f,.97f,SoundBus.Heart);
            else CueAt(2.42f,"GrowthSnap",.42f,.84f+.17f*shot.variation);
        }
        Vocal(2.79f,"Out",.88f);
        CueAt(GrowthScene.Formed-.08f,"Heart",.41f,1.13f,SoundBus.Heart);
        if(shot.split)CueAt(GrowthScene.Separate,"GrowthSplit",.73f,.9f+.11f*shot.variation);
    }

    internal void StopGrowthCues()
    {
        if(!growthPlaying)return;
        foreach(var v in voices)if(v.growthCue)Stop(v);
        Listen(ears,right,wasPaused);
        growthPlaying=false;
    }
}
