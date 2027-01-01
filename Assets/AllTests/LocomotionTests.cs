using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

internal static class LocomotionTests
{
    static void Check(bool ok,string detail)
    {
        if(!ok)throw new InvalidOperationException("Движение · "+detail);
    }

    internal static void Run(StringBuilder log)
    {
        int count=0;
        foreach(Species kind in Enum.GetValues(typeof(Species)))
        {
            if(kind==Species.Human)continue;
            var m=AnimalModel.Create(kind);
            try
            {
                var rig=m.rig;
                bool bird=AnimalModel.Bird(kind);
                Check(m.anatomyShell && m.GetPart(6).flexibleJoint && m.GetPart(7).flexibleJoint &&
                    m.blocks.Exists(b=>b.materialId==GrowthBody.Muscle) &&
                    m.blocks.Exists(b=>b.materialId==GrowthBody.Fat) &&
                    m.blocks.Exists(b=>b.materialId==GrowthBody.Tendon),kind+" оболочка и ткани");
                var knee=BlockModelMesh.Build(m,6,out _);
                try
                {
                    Check(knee && knee.bindposeCount==3 && knee.boneWeights.Length==knee.vertexCount &&
                        System.Array.Exists(knee.boneWeights,w=>w.weight1>0),kind+" сгиб лапы");
                }
                finally{ResidentModel.Free(knee);}
                Check(m.residentGrid && rig.enabled && rig.animal==kind && rig.leftLeg.Valid(m) &&
                    rig.rightLeg.Valid(m) && (bird || rig.leftArm.Valid(m) && rig.rightArm.Valid(m)),kind+" скелет");
                var parts=new HashSet<int>();
                var palette=new HashSet<int>();
                foreach(var mat in m.library.materials)palette.Add(mat.id);
                foreach(var b in m.blocks)
                {
                    Check(palette.Contains(b.materialId) && b.divisions<=16 && b.min.y>=0,"сетка и цвет");
                    parts.Add(b.partId);
                }
                Check(parts.Count==m.parts.Count && m.parts.Count==(bird?14:16),kind+" пустой сустав");
                foreach(var part in m.parts)
                {
                    Check(m.CanParent(part.id,part.parentId) && parts.Contains(part.id),kind+" "+part.name);
                    if(part.mirrorId!=0) Check(m.GetPart(part.mirrorId).mirrorId==part.id,kind+" симметрия");
                }
                var profile=new CreatureProfile(kind,1);
                var bsize=BlockModelActor.ModelBounds(m).size;
                var size=Vector3.Scale(bsize,AnimalModel.Scale(profile,m))*(profile.height/bsize.y);
                Check(size.z>0 && Mathf.Abs(size.y-profile.height)<.001f &&
                    Mathf.Abs(size.x-(kind==Species.Crow?5:kind==Species.Cat?1.15f:profile.diameter))<.001f,kind+" размер");

                var pose=new Dictionary<int,Vector3>();
                var p=new BlockRig.Input {grounded=true,stepLength=rig.stride,direction=Vector3.forward,speed=1};
                float min=float.MaxValue,max=float.MinValue;
                for(int n=0;n<64;n++)
                {
                    p.phase=n/64f;
                    p.time=n/60f;
                    pose.Clear();
                    float drop=rig.Evaluate(m,pose,p);
                    Check(float.IsFinite(drop) && pose.Count==m.parts.Count,kind+" поза");
                    foreach(var angle in pose.Values)Check(float.IsFinite(angle.sqrMagnitude),"угол");
                    if(kind==Species.Crow)
                    {
                        Check(Mathf.Abs(pose[11].z+pose[14].z)<.001f,"взмах крыльев");
                        min=Mathf.Min(min,pose[11].z);
                        max=Mathf.Max(max,pose[11].z);
                    }
                    else
                    {
                        var foot=m.JointPose(7,pose).MultiplyPoint3x4(m.GetPart(7).pivot);
                        min=Mathf.Min(min,foot.z);
                        max=Mathf.Max(max,foot.z);
                    }
                }
                Check(max-min>rig.stride*.48f,kind+" размах");
                p.phase=.1f;
                var a=AnimalRig.Step(rig,p,false,true,out _);
                p.phase+=.01f;
                var bstep=AnimalRig.Step(rig,p,false,true,out _);
                Check(Mathf.Abs(bstep.z-a.z+rig.stride*.02f)<.0001f,kind+" опорная фаза");
                count++;
            }
            finally{ResidentModel.Release(m);}
        }
        log.AppendLine("PASS Скелет, сетка, габариты, опора и цикл движения животных · "+count);
        Transitions();
        log.AppendLine("PASS Смешивание поз, прерывание клипа, смена опоры, прыжок и плавание");
    }

    static void Transitions()
    {
        var m=BlockModelExample.Create(null);
        var obj=new GameObject("Проверка смены позы");
        try
        {
            var a=obj.AddComponent<BlockModelActor>();
            a.model=m;
            a.WeaponHidden=true;
            a.startClip=m.idleClip;
            a.Rebuild();
            Quaternion Rotation(int part)=>a.Surfaces[part].transform.parent.localRotation;
            void Continuous(Action change)
            {
                var before=new Quaternion[m.parts.Count];
                for(int i=0;i<before.Length;i++)before[i]=Rotation(m.parts[i].id);
                change();
                for(int i=0;i<before.Length;i++)
                {
                    var p=m.parts[i];
                    Check(Quaternion.Angle(before[i],Rotation(p.id))<.1f,"скачок · "+p.name);
                }
            }
            Continuous(()=>a.SetLocomotion(m.walkClip));
            a.Advance(.06f);
            Continuous(()=>a.SetLocomotion(m.idleClip));
            a.Advance(.03f);
            Continuous(()=>a.PlayUpper(m.shotClip));
            a.Advance(.4f);
            Continuous(()=>a.SetLocomotion(m.idleClip));
            const float dt=1/60f;
            for(int i=0;i<30;i++)
            {
                a.PrepareRig(dt,Vector3.forward*.06f,true,false,0,v=>0);
                a.Advance(dt);
            }
            void Frame(bool grounded,bool wet,float height)
            {
                var before=Rotation(6);
                a.PrepareRig(dt,Vector3.zero,grounded,false,0,v=>height,swimming:wet,verticalSpeed:5);
                a.Advance(dt);
                Check(Quaternion.Angle(before,Rotation(6))<30,"рывок колена");
            }
            Frame(true,false,.25f);
            Frame(true,false,float.NaN);
            for(int j=0;j<20;j++)Frame(false,false,0);
            for(int j=0;j<30;j++)Frame(false,true,0);
            var stroke=Rotation(3);
            for(int j=0;j<20;j++)Frame(false,true,0);
            Check(Quaternion.Angle(stroke,Rotation(3))>5,"гребок");
            for(int j=0;j<30;j++)Frame(true,false,0);
            Check(Mathf.Abs(a.BodyDrop)<.001f,"возврат в покой");
        }
        finally
        {
            ResidentModel.Free(obj);
            ResidentModel.Free(m.attachments[0].mounted);
            ResidentModel.Free(m);
        }
    }
}
