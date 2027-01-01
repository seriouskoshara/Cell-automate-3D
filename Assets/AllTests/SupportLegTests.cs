#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

public static class SupportLegTests
{
    static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException("Мутировавшие опоры · "+message);
    }

    public static void Run()
    {
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            var basis=new GrowthBody(source);
            basis.Sever(1);basis.Sever(2);
            foreach(var program in new[]{"VaultLegs","BoneStilts"})
            {
                var signal=GrowthEvent.Signal(program,777,1,1,0,forced:GrowthError.None);
                signal.control=100;
                var body=GrowthRun.Apply(basis,signal);
                GrowthSeries.Validate(body);
                Check(GrowthSeries.Digest(body)==GrowthSeries.Digest(GrowthRun.Apply(basis,signal.Copy())),
                    program+" · повтор");
                var mixed=GrowthMotor.Assess(body);
                var motor=GrowthMotor.Assess(body,roles:new GrowthMotor.Roles{hands=0});
                bool vault=program=="VaultLegs";
                Check(motor.normal==V.up && motor.footCount==(vault?2:4) && !motor.Crawling && motor.margin>0,
                    program+" · опора без родных ног");
                Check(mixed.supports>=motor.supports && V.Distance(mixed.Pose*mixed.normal,V.up)<.001f,
                    program+" · совместная опора");
                var fx=GrowthEffects.Read(body,motor,.25f,false);
                Check(vault?fx.jump>1.5f && fx.spring==2:fx.traction>1.8f,program+" · усилие");
                var model=body.Materialize(source);
                try
                {
                    Walk(model,body,motor,program);
                    if(mixed.UsesHands)Walk(model,body,mixed,program);
                }
                finally{ResidentModel.Release(model);}

                int foot=motor.planted[0];
                body.Sever(body.nodes[foot].parent);
                var injured=GrowthMotor.Assess(body);
                var reduced=GrowthEffects.Read(body,injured,.25f,false);
                Check(!injured.planted.Contains(foot) && (vault?reduced.spring<fx.spring:reduced.traction<fx.traction),
                    program+" · после потери голени");
            }
        }
        finally{ResidentModel.Release(source);}
    }

    static void Walk(BlockModel model,GrowthBody body,GrowthMotor motor,string program)
    {
        var p=new BlockRig.Input{grounded=true,weaponHidden=true};
        var motion=new GrowthMotion();
        var angles=new Dictionary<int,V>();
        var moving=new HashSet<int>();
        const float dt=1/60f;
        V origin=V.zero;
        for(int i=0;i<150;i++)
        {
            V delta=i<30?V.zero:V.forward*(2*dt);
            origin+=delta;p.time+=dt;
            model.rig.AdvanceGait(ref p,dt,delta,1,true);
            motion.Prepare(body,motor,model.rig,p,dt,Matrix4x4.Translate(origin),null);
            angles.Clear();
            motion.Evaluate(model,body,motor,p,angles,out V root);
            if(i<20)continue;
            Check(motion.Contacts>0,program+" · потеря контакта");
            foreach(int id in motor.planted)
            {
                Check(motion.Contact(id,out var target,out bool step),program+" · цель стопы");
                if(step){moving.Add(id);continue;}
                var n=body.nodes[id];
                var pose=Matrix4x4.Rotate(motor.Pose)*model.JointPose(id,angles);
                var e=n.bounds.extents;
                float depth=Mathf.Abs(pose.m10)*e.x+Mathf.Abs(pose.m11)*e.y+Mathf.Abs(pose.m12)*e.z;
                V sole=root+pose.MultiplyPoint3x4(n.bounds.center)-V.up*depth;
                Check(float.IsFinite(sole.y) && (i>=30 || V.Distance(sole,target)<.1f),program+" · положение подошвы");
            }
        }
        Check(moving.Count==motor.supports,program+" · очередность шага");
    }
}
#endif
