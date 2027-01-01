#if UNITY_EDITOR
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

public static class GrowthPortraitCheck
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    public static void VerifyDivision()
    {
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            var start=new GrowthBody(source);
            var signal=GrowthEvent.Signal("Mitosis",777,1,1,100,0,GrowthError.None);
            var result=GrowthRun.Apply(start,signal);
            var fingerprint=GrowthSeries.Digest(result);
            var scene=new GrowthScene(start,result,signal);
            var a=new System.Collections.Generic.Dictionary<int,Vector3>();
            var b=new System.Collections.Generic.Dictionary<int,Vector3>();
            scene.Sample(GrowthScene.Separate);
            var origin=scene.Pose(a,result,1);
            Check(origin==scene.Pose(b,result,-1) && a[14]==b[14] && a[6].x>45,"Начало митоза");
            scene.Sample(GrowthScene.Separate+1.24f);
            var left=scene.Pose(a,result,1);
            var right=scene.Pose(b,result,-1);
            Check(left.m03>0 && right.m03<0 && a[14].z*b[14].z<0 && a[10]!=b[10],"Разрыв и перенос веса");
            scene.Sample(scene.Duration);
            scene.Pose(a,result,1);scene.Pose(b,result,-1);
            Check(a[6].x<25 && a[5].y*b[5].y<0,"Взгляды после разделения");
            scene.Sample(GrowthScene.Separate);
            Check(scene.Pose(a,result,1)==origin && GrowthSeries.Digest(result)==fingerprint,"Повтор митоза");
            signal=GrowthEvent.Signal("Heal",777,1,1,100,4,GrowthError.None);
            start.nodes[4].injury=.5f;
            var heal=new GrowthScene(start,GrowthRun.Apply(start,signal),signal);
            heal.Sample(GrowthScene.SiteCut);Check(heal.wound>.95f,"Начало заживления");
            heal.Sample(GrowthScene.Formed);Check(heal.wound==0,"Закрытие раны");
            foreach(int root in new[]{3,1})
            {
                var injured=start.Copy();injured.Sever(root);
                var grow=GrowthEvent.Signal("Regrow",777,1,1,100,root,GrowthError.None);
                var restored=GrowthRun.Apply(injured,grow);
                var gesture=new GrowthScene(injured,restored,grow);
                gesture.Sample(3.98f);
                gesture.Pose(a,restored,0);
                gesture.Sample(GrowthScene.End);
                gesture.Pose(b,restored,0);
                int joint=root==3?10:6;
                Check(restored.Usable(joint) && Vector3.Distance(a[joint],b[joint])>30,"Проверка сустава после отрастания");
            }
            Debug.Log("Growth division and healing PASS");
        }
        finally{ResidentModel.Release(source);}
    }

    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        try
        {
            var shader=Resources.Load<Shader>("GrowthPortrait");
            Check(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader),"Материал мутации");
            VerifyDivision();
            Voices();
            Foley();
            var a=Capture("Arm",14,ResidentLook.Build.М2,ResidentLook.Beard.Нет);
            var b=Capture("Heart",14,ResidentLook.Build.Ж1,ResidentLook.Beard.Нет,2);
            var c=Capture("Spike",11,ResidentLook.Build.М3,ResidentLook.Beard.Окладистая,3);
            Check(a!=b && b!=c && a!=c,"Не сменилась поза");
            Check(!ShaderUtil.ShaderHasError(shader),"Ошибка шейдера после отрисовки");
            Debug.Log("Growth portrait PASS");
            EditorApplication.Exit(0);
        }
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }

    internal static void Foley()
    {
        foreach(var key in new[]{"GrowthStrain","GrowthTear","GrowthUnfold","GrowthSnap","GrowthSplit"})
        {
            for(int i=1;i<=(key=="GrowthSplit"?1:2);i++)
            {
                string name=key+"_"+i.ToString("00");
                var clip=Resources.Load<AudioClip>("VillageAudio/Effects/"+name);
                Check(clip && clip.channels==1 && clip.length>.2f && clip.length<1.2f,"Эффект "+name);
                var pcm=WorldAudio.ReadVoice(clip);
                Check(pcm!=null,"Нет данных "+name);
                var (rms,peak)=VillageSynth.VoiceLevel(pcm);
                Check(rms>.05 && rms<.18 && peak<.95,"Уровень эффекта "+name);
            }
        }
        Debug.Log("Growth foley PASS");
    }

    internal static void Voices()
    {
        float[] Read(string key)=>WorldAudio.ReadVoice(Resources.Load<AudioClip>("VillageAudio/Effects/"+key));
        var inhale=VillageSynth.Pressure(Read("GrowthIn"));
        var exhale=VillageSynth.Pressure(Read("GrowthOut"));
        for(int i=0;i<6;i++)
        {
            var c=new VillagePopulation.Creature{kind=Species.Human,root=37,
                resident=new VillagePopulation.Resident{age=new[]{34,35,60}[i%3],woman=i>=3}};
            var (voice,pitch)=WorldAudio.GrowthVoice(c);
            string expected="Growth"+(i<3?"Male":"Female")+new[]{"Young","Adult","Senior"}[i%3];
            Check(voice==expected && pitch>=.94f && pitch<=1.06f,"Профиль "+voice);
            var cry=Read(voice);
            Check(cry!=null,"Нет голоса "+voice);
            var air=VillageSynth.Reaction(cry,inhale,exhale,i);
            foreach(var (pcm,level) in new[]{(air.inhale,.058),(cry,.16),(air.exhale,.048)})
            {
                var (rms,peak)=VillageSynth.VoiceLevel(pcm);
                Check(Math.Abs(rms-level)<.004 && peak<=.73,"Громкость "+voice);
            }
        }
        Debug.Log("Growth voices PASS");
    }

    internal static GrowthScene.Reaction Capture(string recipe,int part,ResidentLook.Build build,ResidentLook.Beard beard,int cycle=1)
    {
        var source=ResidentModel.Create(new ResidentLook{build=build,eyes=ResidentLook.Eyes.Средняя,
            beard=beard,top=ResidentLook.Top.Рубашка});
        var view=new GrowthView(true);
        using var prepared=new GrowthFrames(source,Task.Factory);
        var frame=new Texture2D(768,364,TextureFormat.RGBA32,false);
        var prior=RenderTexture.active;
        try
        {
            var start=new GrowthBody(source);
            source.blocks.Clear(); // The live cycle uses a rig-only source.
            var fingerprint=GrowthSeries.Digest(start);
            var e=GrowthEvent.Signal(recipe,777,1,cycle,100,part,GrowthError.None);
            var result=GrowthRun.Apply(start,e);
            Check(result.tick>0,"Не выросло "+recipe);
            var shot=new GrowthScene(start,result,e);
            var face=new Material(Resources.Load<Shader>("GrowthPortrait"));
            try
            {
                shot.Light(face,start);
                var eyes=face.GetVector("_Eyes");
                float lips=face.GetVector("_Expression").w;
                Check(eyes.w>0 && eyes.w<=1f/16 && eyes.y-lips>.5f,"Веки захватили зубы "+beard);
                Check((face.GetFloat("_CoveredMouth")>.5f)==(beard==ResidentLook.Beard.Окладистая),
                    "Неверное перекрытие рта "+beard);
            }
            finally{ResidentModel.Free(face);}
            Debug.Log($"Portrait {recipe} / {shot.host} {shot.site} {shot.normal}");
            var stages=new GrowthBody[10];
            stages[0]=start;stages[9]=result;
            for(int i=1;i<9;i++)stages[i]=GrowthRun.Apply(start,e.Copy(),Math.Max(1,result.tick*i/9));
            foreach(var body in stages)prepared.Add(body);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            long first=0;
            while(!prepared.Complete)
            {
                prepared.Pump();
                if(first==0 && prepared.Ready(start))first=timer.ElapsedMilliseconds;
                Check(timer.ElapsedMilliseconds<60000,"Таймаут геометрии "+recipe);
                Thread.Sleep(1);
            }
            Check(prepared[start][5]==prepared[result][5],"Потеря общей сетки головы");
            Debug.Log($"Prepared {recipe} first={first}ms ahead={timer.ElapsedMilliseconds-first}ms reaction={shot.reaction}");
            foreach(float t in new[]{.2f,.74f,1.27f,1.43f,1.58f,2.08f,2.68f,3.37f,4.35f})
            {
                shot.Sample(t);
                int index=shot.Frame(10);
                Check(index>=0 && index<10 && (t>=GrowthScene.Sprout || index==0),"Порядок роста");
                if(t==2.08f)Check(shot.wound>.95f && index==0,"Раскрытие перед ростом");
                var body=stages[index];
                var watch=System.Diagnostics.Stopwatch.StartNew();
                var rt=view.Portrait(frame.width,frame.height,prepared,body,shot);
                Debug.Log($"Portrait {recipe} {t} took {watch.ElapsedMilliseconds}ms");
                Check(rt && rt.IsCreated(),"Не получен кадр");
                RenderTexture.active=rt;
                frame.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                frame.Apply();
                RenderTexture.active=prior;
                var pixels=frame.GetPixels32();
                int count=0;
                foreach(var pixel in pixels)if(pixel.a>0)count++;
                Check(count>300,recipe+" пустой кадр "+t);
                File.WriteAllBytes($"Logs/Growth-{recipe}-{Mathf.RoundToInt(t*100):000}.png",frame.EncodeToPNG());
            }
            Check(fingerprint==GrowthSeries.Digest(start),"Изменена исходная модель");
            return shot.reaction;
        }
        finally
        {
            RenderTexture.active=prior;view.Dispose();ResidentModel.Release(source);ResidentModel.Free(frame);
        }
    }
}
#endif
