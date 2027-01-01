using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class BlockRigTests
{
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new System.Exception("Rig: "+reason);
    }

    public static void Run(StringBuilder log)
    {
        var m=BlockModelExample.Create(null);
        try
        {
            var r=m.rig;
            var pose=new Dictionary<int,Vector3>();
            var input=new BlockRig.Input { grounded=true, leftGround=1, aim=1, pitch=12, direction=Vector3.forward };
            var drop=r.Evaluate(m,pose,input);
            Vector3 Joint(int id) => m.JointPose(id,pose).MultiplyPoint3x4(m.GetPart(id).pivot);
            Check(Mathf.Abs(Joint(8).y+drop-1.5f)<.002f && Mathf.Abs(Joint(9).y+drop-.5f)<.002f,"uneven floor");
            var landing=input;
            landing.landing=1;
            pose.Clear();
            float compressed=r.Evaluate(m,pose,landing);
            Check(compressed<drop-.4f && Mathf.Abs(Joint(8).y+compressed-1.5f)<.002f &&
                Mathf.Abs(Joint(9).y+compressed-.5f)<.002f,"стопы при приземлении");
            var side=new BlockRig.Input { grounded=true, speed=1, direction=Vector3.right, stepLength=4 };
            for(int i=0;i<24;i++)
            {
                side.phase=i/24f;
                Check(r.Step(side,true).x<=0 && r.Step(side,false).x>=0,"перекрещивание стоп");
            }
            pose.Clear();
            r.Evaluate(m,pose,input);
            var point=r.MainPoint(m);
            Check(point.Resolve(out var grip),"grip");
            var weapon=point.Mount(m.JointPose(point.partId,pose),grip);
            var expected=weapon.MultiplyPoint3x4(r.SupportPoint(point.mounted).position);
            Check(Vector3.Distance(Joint(12),expected)<.01f,"foregrip "+Joint(12)+" target "+expected);
            var before=Joint(13);
            input.recoil=1;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(Vector3.Distance(before,Joint(13))>.04f,"recoil");
            for (int i=-60;i<=60;i+=15)
            {
                input.pitch=i;
                input.phase=(i+60)/135f;
                input.speed=1;
                pose.Clear();
                r.Evaluate(m,pose,input);
                var mount=point.Mount(m.JointPose(point.partId,pose),grip);
                float gap=Vector3.Distance(Joint(12),mount.MultiplyPoint3x4(r.SupportPoint(point.mounted).position));
                Check(gap<.012f,"moving grip at "+i+" gap "+gap);
            }
            input.release=true;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(!pose.ContainsKey(12),"release");
            input.rightGround=float.NaN;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(!pose.ContainsKey(9) && pose.ContainsKey(8),"unsupported foot");
            input.grounded=false;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(!pose.ContainsKey(8),"airborne");
            var melee=new BlockRig.Input { grounded=true, weaponHidden=true, windup=1 };
            pose.Clear();
            r.Evaluate(m,pose,melee);
            var loaded=Joint(r.rightArm.end);
            melee.windup=0;
            melee.thrust=1;
            pose.Clear();
            r.Evaluate(m,pose,melee);
            Check(Joint(r.rightArm.end).z>loaded.z+2,"вынос кулака из замаха");
            pose.Clear();
            float duck=r.Evaluate(m,pose,new BlockRig.Input { grounded=true, dodge=Vector3.right, aim=1 });
            Check(duck<-.6f && Mathf.Abs(Joint(8).y+duck-.5f)<.003f,"уклонение с опорой");
            pose.Clear();
            float low=r.Evaluate(m,pose,new BlockRig.Input { grounded=true, crouch=1, crouchDrop=3.6f, weaponHidden=true });
            Check(Mathf.Abs(low+3.6f)<.001f && Mathf.Abs(Joint(8).y+low-.5f)<.01f &&
                Mathf.Abs(Joint(9).y+low-.5f)<.01f && Joint(6).z>1,"опора в приседе");
            pose.Clear();
            r.Evaluate(m,pose,new BlockRig.Input { grounded=true, shoulder=1, weaponHidden=true });
            Check(Joint(3).z-Joint(4).z>2,"удар плечом");
            input.kickWeight=1;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(Joint(9).z>4 && Joint(9).y>3,"пинок правой ногой");
            input.kickWeight=0;
            input.climb=.15f;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(Joint(12).y>Joint(3).y && Joint(13).y>Joint(4).y,"захват двумя руками");
            r.enabled=false;
            pose.Clear();
            r.Evaluate(m,pose,input);
            Check(pose.Count==0,"disabled");
            BlockRig.Solve(m,pose,r.leftLeg,Vector3.up*100,Vector3.forward,Quaternion.identity,1);
            Check(Vector3.Distance(Joint(8),Joint(1))<=4.501f,"reach");
            log.AppendLine("BlockRig PASS");
            LocomotionTests.Run(log);
        }
        finally
        {
            Object.DestroyImmediate(m.attachments[0].mounted);
            Object.DestroyImmediate(m);
        }
    }
}
