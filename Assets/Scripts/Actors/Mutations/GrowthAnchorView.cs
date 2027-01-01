using UnityEngine;
using UnityEngine.Rendering;
using V=UnityEngine.Vector3;

internal sealed partial class VillagePopulation
{
    AnchorView anchorView;

    // LateUpdate can overlap simulation. Only read the frozen attack line
    // and the posed limb, never look for a surface in the voxel grid here.
    internal void DrawAnchors()
    {
        if(rooted.Count==0 || !SystemInfo.supportsInstancing)return;
        foreach(var c in rooted)
        {
            if(!c.anchor.Active || !c.Alive || c.body==null || c.body.HiddenFromPlayer ||
                c.anatomy==null || !c.anatomy.nodes.TryGetValue(c.anchor.node,out var node) || !node.Works)continue;
            var bounds=c.body.Bounds;
            bounds.Encapsulate(c.anchor.contact);
            bounds.Encapsulate(c.anchor.aim);
            bounds.Expand(vs*8);
            if(renderer!=null && !renderer.BodyVisible(bounds))continue;
            var actor=c.body.Actor;
            V start=actor && actor.Surfaces.TryGetValue(node.id,out var surface) && surface
                ?surface.transform.TransformPoint(node.bounds.center):c.body.Bounds.ClosestPoint(c.anchor.contact);
            anchorView??=new AnchorView();
            anchorView.Append(c,start,vs);
        }
        anchorView?.Flush();
    }

    void DisposeAnchors()
    {
        if(anchorView==null)return;
        Object.Destroy(anchorView.material);
        anchorView=null;
    }

    // Shared opaque, depth-tested pass used by fragments. _Tint.w controls
    // emission, so the warning stays readable at night and respects cover.
    sealed class AnchorView
    {
        const int Capacity=256;
        readonly Mesh cube=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        internal readonly Material material=new(Shader.Find("Hidden/ShotVoxel")){enableInstancing=true};
        readonly MaterialPropertyBlock props=new();
        readonly Matrix4x4[] poses=new Matrix4x4[Capacity];
        readonly Vector4[] tints=new Vector4[Capacity];
        int count;

        internal void Flush()
        {
            if(count==0)return;
            props.SetVectorArray("_Tint",tints);
            Graphics.RenderMeshInstanced(new RenderParams(material){matProps=props,
                shadowCastingMode=ShadowCastingMode.Off,receiveShadows=true},cube,0,poses,count);
            count=0;
        }

        void Stem(V from,V to,float width,Color tint,float glow=0)
        {
            var d=to-from;
            float length=d.magnitude;
            if(length<.0001f)return;
            tints[count]=new Vector4(tint.r,tint.g,tint.b,glow);
            poses[count++]=Matrix4x4.TRS((from+to)*.5f,Quaternion.FromToRotation(V.forward,d),
                new V(width,width,length+width*.24f));
            if(count==Capacity)Flush();
        }

        internal void Append(Creature c,V start,float unit)
        {
            ref var a=ref c.anchor;
            var palette=c.anatomy.materials??BodyMaterials.Default;
            var bark=palette.Get(90,c.Person).color;
            var bone=palette.Get(GrowthBody.Bone,c.Person).color;
            var sinew=palette.Get(GrowthBody.Muscle,c.Person).color;
            var ember=new Color(1,.38f,.09f);
            var p=a.contact;
            V n=a.normal;
            var up=a.wall?V.up:V.forward;
            var side=V.Cross(n,up);
            float charge=a.fired?1-a.Recovery:a.Progress;
            float strike=a.fired?1-Mathf.SmoothStep(0,1,(a.Recovery-.4f)/.6f):0;

            // A twisting cable splits into four claws that bite into the surface.
            var elbow=V.Lerp(start,p,.52f)+(side*.32f+n*.36f)*unit;
            var bulb=p+n*(.28f+.24f*charge)*unit;
            Stem(start,elbow,unit*.38f,bark);
            Stem(elbow,bulb,unit*.31f,bark);
            var vein=elbow-side*.27f*unit;
            Stem(start,vein,unit*.15f,sinew);
            Stem(vein,bulb,unit*.18f,sinew);
            Stem(p,bulb,unit*(.52f+.28f*charge),Color.Lerp(sinew,ember,charge),charge*.85f);
            for(int i=0;i<4;i++)
            {
                var axis=i==0?side:i==1?up:i==2?-side:-up;
                var knee=p+(axis*.66f+n*.23f)*unit;
                var nail=p+(axis*1.22f+V.Cross(axis,n)*.34f-n*.1f)*unit;
                Stem(bulb,knee,unit*.24f,bark);
                Stem(knee,nail,unit*.14f,bone);
            }

            V line=a.aim-p;
            float length=line.magnitude;
            if(length<unit*.25f)return;
            var dir=line/length;
            if(a.wall)
            {
                // The prongs open during windup, then fold back as the shaft extends.
                float reach=Mathf.Lerp(Mathf.Min(length,unit*(.9f+charge*1.4f)),length,strike);
                var tip=p+dir*reach;
                var neck=tip-dir*Mathf.Min(reach*.52f,unit*1.45f);
                Stem(p,neck,unit*.26f,sinew);
                Stem(neck,tip,unit*.32f,bone,charge*.38f);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var fin=neck+(V.up*sign*(.44f+charge*.55f)-dir*(.35f+strike))*unit;
                    Stem(neck,fin,unit*.18f,bone);
                    Stem(fin,V.Lerp(neck,tip,.45f),unit*.12f,ember,charge);
                }
                return;
            }

            // Small buds mark the whole danger line before it erupts.
            int steps=Mathf.Clamp(Mathf.CeilToInt(length/(unit*1.65f)),2,12);
            var across=V.Cross(V.up,dir);
            var previous=p;
            for(int i=1;i<=steps;i++)
            {
                float t=(float)i/steps;
                float pulse=Mathf.Clamp01(1+charge*2-t*2);
                float sign=(i&1)==0?1:-1;
                var basePoint=p+line*t+unit*(V.up*.08f+across*(i==steps?0:sign*.31f));
                var spine=V.up*(.26f+pulse*.45f+strike*(2.5f+sign*.45f))+dir*.34f;
                var joint=basePoint+spine*(unit*.58f);
                Stem(previous,basePoint,unit*.16f,bark);
                Stem(basePoint,joint,unit*(.31f+.16f*strike),sinew);
                Stem(joint,basePoint+spine*unit,unit*.22f,Color.Lerp(ember,bone,strike),.28f+pulse);
                previous=basePoint;
            }
        }
    }
}
