using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

[Serializable]
public class SoundSettings
{
    [Range(0,1)] public float master=.8f, weapons=.85f, steps=.78f, impacts=.75f, animals=.78f, speech=.9f, ambience=.55f, effects=.7f;
    public bool occlusion=true;
    internal float Gain(SoundBus bus) => master * (bus switch
    {
        SoundBus.Weapon=>weapons, SoundBus.Step=>steps, SoundBus.Impact=>impacts,
        SoundBus.Animal=>animals, SoundBus.Speech=>speech, SoundBus.Ambient=>ambience,
        _=>effects
    });
}

internal enum SoundBus { Weapon, Step, Impact, Animal, Speech, Ambient, Effect }

public partial class VoxelWorld
{
    // Только живой мир. Воркеры не обращаются к проигрывателю.
    internal WorldAudio sound;
}

internal sealed partial class WorldAudio : IDisposable
{
    internal const int Capacity=32;
    sealed class Voice
    {
        internal AudioSource source;
        internal AudioLowPassFilter filter;
        internal Vector3 position;
        internal SoundBus bus;
        internal float gain, radius, delay, left, priority, obstruction;
        internal bool started, preview, local;
        internal string key;
    }

    readonly VoxelWorld world;
    readonly MaterialRegistry reg;
    readonly MaterialLibrary library;
    readonly SoundSettings settings;
    readonly float vs;
    internal float Scale=>vs;
    readonly GameObject root;
    readonly Voice[] voices=new Voice[Capacity];
    readonly Dictionary<string,List<AudioClip>> clips=new();
    readonly Dictionary<string,int> last=new();
    readonly List<AudioClip> generated=new();
    readonly System.Random random=new(739);
    Vector3 ears, right;
    float time, nextSpeech, nextCall, nextBlast, nextImpact;
    bool paused, submerged;
    int previewLine, checkStart, previousCall=-1;
    float nextFragment, nextEmitter, nextShield;

    internal WorldAudio(VoxelWorld w,MaterialRegistry registry,MaterialLibrary lib,float scale,SoundSettings config,Transform parent)
    {
        world=w; reg=registry; library=lib; vs=scale; settings=config;
        root=new GameObject("Звуки мира");
        root.transform.SetParent(parent,false);
        foreach(var clip in Resources.LoadAll<AudioClip>("VillageAudio"))
            Add(clip.name.Split('_')[0],clip);
        BuildSynth();
        for(int i=0;i<voices.Length;i++)
        {
            var obj=new GameObject("Канал "+i);
            obj.transform.SetParent(root.transform,false);
            var src=obj.AddComponent<AudioSource>();
            src.playOnAwake=false;
            // Камера высоко над землёй. За панораму, затухание и стены отвечает Mix.
            src.spatialBlend=0;
            src.dopplerLevel=0;
            var filter=obj.AddComponent<AudioLowPassFilter>();
            filter.enabled=false;
            voices[i]=new Voice { source=src,filter=filter };
        }
    }

    void Add(string key,AudioClip clip)
    {
        if(!clips.TryGetValue(key,out var list)) clips.Add(key,list=new List<AudioClip>());
        list.Add(clip);
    }

    AudioClip Pick(string key)
    {
        if(!clips.TryGetValue(key,out var list)) return null;
        if(list.Count==1) return list[0];
        int i=random.Next(list.Count);
        if(last.TryGetValue(key,out int prev) && prev==i) i=(i+1)%list.Count;
        last[key]=i;
        return list[i];
    }

    internal void Suspend()
    {
        Reset();
        foreach(var v in ambient) if(v?.source) v.source.Pause();
        paused=true;
    }

    internal void Reset()
    {
        foreach(var v in voices) Stop(v);
        time=nextSpeech=nextCall=nextBlast=nextImpact=nextScan=0;
        nextFragment=nextEmitter=nextShield=nextBreak=0;
        foreach(var v in ambient) if(v?.source) v.gain=v.source.volume=0;
    }

    static void Stop(Voice v)
    {
        if(v.source) { v.source.Stop(); v.source.clip=null; }
        v.key=null;
    }

    public void Dispose()
    {
        Reset();
        Object.Destroy(root);
        foreach(var clip in generated) Object.Destroy(clip);
    }

    float Vary(float spread=.05f) => 1+spread*((float)random.NextDouble()*2-1);
    internal bool Near(Vector3 point,float radius) => (point-ears).sqrMagnitude<radius*radius;

    internal static float Attenuate(float distance,float radius)
    {
        float t=Mathf.Clamp01(distance/radius);
        return (1-t*t)/(1+4*t);
    }

    // Запросы из FixedUpdate и Update хранят координаты в метрах. Стены проверяются
    // только в Update контроллера до запуска фонового тика, включая отложенные звуки.
    internal void Play(string key,SoundBus bus,Vector3 position,float gain,float radius,
        float pitch=1,float delay=0,bool local=false,bool preview=false)
    {
        if((paused && !preview) || settings.Gain(bus)<=0 || (!local && !Near(position,radius))) return;
        float priority=(local?1:Attenuate(Vector3.Distance(ears,position),radius))*gain;
        if(preview) priority+=3;
        else if(bus is SoundBus.Weapon or SoundBus.Speech) priority+=.3f;
        Voice best=null;
        foreach(var v in voices)
        {
            if(v.key==null) { best=v; break; }
            if(v.priority<priority && (best==null || best.priority>v.priority)) best=v;
        }
        if(best==null) return;
        var clip=Pick(key);
        if(!clip) return;
        Stop(best);
        best.key=key;
        best.bus=bus;
        best.preview=preview;
        best.local=local;
        best.priority=priority;
        best.position=position;
        best.radius=radius;
        best.gain=gain;
        best.obstruction=0;
        best.started=false;
        best.delay=delay;
        best.source.clip=clip;
        best.source.pitch=Mathf.Clamp(pitch,.35f,2.4f);
        best.left=clip.length/best.source.pitch;
    }

    void Mix(Voice v,bool check)
    {
        Vector3 delta=v.position-ears;
        float distance=v.local?0:delta.magnitude;
        if(check && !v.preview)
            v.obstruction=distance>1.3f && settings.occlusion ? Obstruction(ears,v.position) : 0;
        float muffled=submerged && !v.preview ? 1:v.obstruction;
        v.filter.enabled=muffled>.01f;
        if(v.filter.enabled) v.filter.cutoffFrequency=Mathf.Lerp(5500,700,muffled);
        v.source.volume=Mathf.Clamp01(settings.Gain(v.bus)*v.gain*Attenuate(distance,v.radius)*(1-.59f*muffled));
        v.source.panStereo=v.local?0:Mathf.Clamp(Vector3.Dot(delta,right)/Mathf.Max(2,distance),-.94f,.94f);
    }

    internal void Listen(Vector3 position,Vector3 cameraRight,bool pause)
    {
        ears=position;
        right=cameraRight;
        if(pause!=paused)
        {
            paused=pause;
            foreach(var v in voices)
                if(v.key!=null && v.started && !v.preview)
                {
                    if(pause) v.source.Pause(); else v.source.UnPause();
                }
            foreach(var a in ambient)
                if(a!=null) { if(pause) a.source.Pause(); else a.source.UnPause(); }
        }
    }

    internal void Update(float dt)
    {
        if(!paused)
        {
            time+=dt;
            submerged=Liquid(Cell(ears));
            Environment(dt);
        }
        for(int i=0;i<voices.Length;i++)
        {
            var v=voices[i];
            if(v.key==null || paused && !v.preview) continue;
            if(v.started)
            {
                v.left-=dt;
                if(v.left<-.1f && !v.source.isPlaying) { Stop(v); continue; }
            }
            else if((v.delay-=dt)>0) continue;
            Mix(v,!v.started || (i&3)==checkStart);
            if(!v.started) { v.source.Play(); v.started=true; }
        }
        checkStart=(checkStart+1)&3;
    }

    internal void PreviewAnimal(Species species)
    {
        foreach(var v in voices) if(v.preview) Stop(v);
        var (key,pitch)=Animal(species,false);
        if(key!=null) Play(key,SoundBus.Animal,ears,.68f,1,pitch,local:true,preview:true);
    }

    internal void Preview(SoundBus bus)
    {
        foreach(var v in voices) if(v.preview) Stop(v);
        string key=bus switch
        {
            SoundBus.Weapon=>"Shotgun", SoundBus.Step=>"Gravel", SoundBus.Impact=>"Heavy",
            SoundBus.Animal=>"Dog", SoundBus.Speech=>CallKeys[previewLine++%CallKeys.Length],
            SoundBus.Ambient=>"Wings", _=>"Pulse"
        };
        Play(key,bus,ears,.76f,1,local:true,preview:true);
    }
}
