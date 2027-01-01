using System;
using UnityEngine;

// Все петли лежат на одной целочисленной сетке. Длина фразы у каждого слоя своя.
[Serializable]
internal sealed class MusicLibrary
{
    internal const string Folder="AdaptiveMusic/";
    [Serializable] internal sealed class Layer
    {
        public string clip;
        public int bars;
        internal string PathInResources=>Folder+clip;
    }
    [Serializable] internal sealed class Gains
    {
        public float[] Still,Growth,Pressure,Peak;
        internal float[] For(MusicState state)=>state switch {
            MusicState.Peak=>Peak, MusicState.Pressure=>Pressure,
            MusicState.Growth=>Growth, _=>Still
        };
    }

    public string title;
    public int sample_rate,bar_frames;
    public Layer[] layers;
    public Gains gains_linear;
    public float[] mix_db;
    internal double BarSeconds=>(double)bar_frames/sample_rate;
    internal float Trim(MusicState state)=>Mathf.Pow(10,mix_db[(int)state]/20f);

    internal static MusicLibrary Load()
    {
        var file=Resources.Load<TextAsset>(Folder+"Layers");
        if(!file) return null;
        var lib=JsonUtility.FromJson<MusicLibrary>(file.text);
        if(lib?.layers==null || lib.layers.Length==0 || lib.gains_linear==null ||
            lib.sample_rate<=0 || lib.bar_frames<=0 || lib.mix_db?.Length!=4) return null;
        foreach(MusicState state in Enum.GetValues(typeof(MusicState)))
            if(lib.gains_linear.For(state)?.Length!=lib.layers.Length) return null;
        foreach(var layer in lib.layers)
            if(string.IsNullOrEmpty(layer?.clip) || layer.bars<=0) return null;
        return lib;
    }
}

// Время относительно общего старта DSP, без пауз. Подводим микс к атаке,
// чтобы первая бочка на доле уже звучала на нужной громкости.
internal sealed class MusicMix
{
    readonly MusicLibrary library;
    readonly float[] from;
    internal readonly float[] levels;
    internal MusicState State { get; private set; }
    MusicState pending;
    double begin,end,nextBegin,nextEnd;
    float trim;

    internal MusicMix(MusicLibrary catalog)
    {
        library=catalog;
        from=new float[catalog.layers.Length];
        levels=new float[from.Length];
    }

    internal void Start(MusicState state)
    {
        State=pending=state;
        begin=end=0;
        trim=library.Trim(state);
        var gains=library.gains_linear.For(state);
        for(int i=0;i<levels.Length;i++) levels[i]=gains[i]*trim;
    }

    internal void Tick(double time,MusicState target,bool immediate)
    {
        if(pending!=target || (immediate && State!=target))
        {
            pending=target;
            bool rise=target>State;
            double grid=library.BarSeconds/(rise ? 4 : 1);
            nextEnd=immediate ? time+.16 : Math.Ceiling(time/grid)*grid;
            nextBegin=immediate ? time : Math.Max(time,nextEnd-(rise ? .12 : .38));
            nextEnd=Math.Max(nextBegin+.04,nextEnd);
        }
        if(pending!=State && time>=nextBegin)
        {
            Array.Copy(levels,from,levels.Length);
            State=pending;
            trim=library.Trim(State);
            begin=nextBegin;
            end=nextEnd;
        }
        if(end<=begin) return;
        float t=Mathf.SmoothStep(0,1,(float)((time-begin)/(end-begin)));
        var gains=library.gains_linear.For(State);
        for(int i=0;i<levels.Length;i++) levels[i]=Mathf.Lerp(from[i],gains[i]*trim,t);
        if(time>=end) begin=end;
    }
}

internal sealed class AdaptiveMusic
{
    const double Lead=.12;
    readonly SoundSettings settings;
    readonly MusicLibrary library;
    readonly MusicMix mix;
    readonly AudioSource[] channels;
    readonly ResourceRequest[] requests;
    internal readonly MusicActivity Activity=new();
    internal int Preview { get; set; }=-1;
    internal float Tension { get; set; }
    internal float FocusGain=>Preview>=0 ? 1 : 1-.32f*Tension;
    internal MusicState State=>mix.State;
    internal string Title=>library.title;
    double start,pauseTime;
    bool paused,wasPreview,scheduled,failed;

    internal AdaptiveMusic(Transform root,SoundSettings config,MusicLibrary catalog)
    {
        library=catalog;
        settings=config;
        mix=new MusicMix(catalog);
        channels=new AudioSource[catalog.layers.Length];
        requests=new ResourceRequest[channels.Length];
        var group=new GameObject("Музыка");
        group.transform.SetParent(root,false);
        for(int i=0;i<channels.Length;i++)
        {
            var source=group.AddComponent<AudioSource>();
            source.playOnAwake=false;
            source.loop=true;
            source.spatialBlend=0;
            source.priority=16;
            source.volume=0;
            channels[i]=source;
        }
    }

    internal void Reset()
    {
        foreach(var source in channels)
            if(source) { source.Stop(); source.volume=0; }
        Activity.Reset();
        Preview=-1;
        mix.Start(MusicState.Still);
        Tension=0;
        paused=wasPreview=scheduled=false;
        if(failed) Array.Clear(requests,0,requests.Length);
        failed=false;
    }

    bool Ready()
    {
        if(failed) return false;
        if(requests[0]==null)
            for(int i=0;i<channels.Length;i++)
                requests[i]=Resources.LoadAsync<AudioClip>(library.layers[i].PathInResources);
        for(int i=0;i<channels.Length;i++)
        {
            if(!requests[i].isDone) return false;
            var clip=requests[i].asset as AudioClip;
            if(clip && clip.loadState==AudioDataLoadState.Unloaded) clip.LoadAudioData();
            if(clip && clip.loadState==AudioDataLoadState.Loading) return false;
            var layer=library.layers[i];
            if(!clip || clip.loadState!=AudioDataLoadState.Loaded || clip.channels!=2 ||
                clip.frequency!=library.sample_rate || clip.samples!=layer.bars*library.bar_frames)
            {
                Debug.LogWarning("Не удалось загрузить слой музыки "+layer.clip);
                failed=true;
                return false;
            }
        }
        return true;
    }

    // В настройках можно слушать микс на паузе. Прочие меню замораживают все слои.
    internal void Tick(float dt,double now,bool freeze,bool settingsOpen)
    {
        if(!settingsOpen) Preview=-1;
        bool preview=Preview>=0;
        bool suspend=freeze && !preview;
        if(paused!=suspend)
        {
            paused=suspend;
            if(paused) pauseTime=now;
            else start+=now-pauseTime;
            // Пауза до первого сэмпла отменяет отложенный старт целиком.
            if(scheduled && paused && now<start)
            {
                foreach(var source in channels) source.Stop();
                scheduled=false;
            }
            else if(scheduled)
                foreach(var source in channels)
                    if(paused) source.Pause(); else source.UnPause();
        }
        if(paused) return;

        var target=preview ? (MusicState)Preview : Activity.State;
        if(!scheduled)
        {
            if(!Ready()) return;
            mix.Start(target);
            scheduled=true;
            start=now+Lead;
            for(int i=0;i<channels.Length;i++)
            {
                channels[i].clip=(AudioClip)requests[i].asset;
                channels[i].volume=0;
                channels[i].PlayScheduled(start);
            }
        }
        double time=Math.Max(0,now-start);
        mix.Tick(time,target,preview || wasPreview);
        wasPreview=preview;
        float volume=settings.master*settings.music*FocusGain*Mathf.Clamp01((float)time*2);
        for(int i=0;i<channels.Length;i++)
            channels[i].volume=volume*mix.levels[i];
    }
}
