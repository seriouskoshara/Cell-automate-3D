using System.Collections.Generic;
using UnityEngine;

// Общая ортографическая камера для предметов и жителей. Part.matrix уже
// переводит вершины в оси камеры. Project возвращает координаты IMGUI.
internal sealed class ModelPreview
{
    internal readonly List<(Mesh mesh,Matrix4x4 matrix)> parts=new();
    RenderTexture target;
    Material material;
    internal Material Material=>material;
    Matrix4x4[] joints;
    Vector3 shift;
    float w,h;

    internal ModelPreview(Shader shader=null)
    {
        if(shader)material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
    }

    internal RenderTexture Cached(int width,int height) => target && target.IsCreated() &&
        target.width==width && target.height==height ? target : null;

    internal Vector2 Project(Vector3 point,Rect rect)
    {
        point+=shift;
        return rect.center+new Vector2(rect.width*point.x/(2*w),-rect.height*point.y/(2*h));
    }

    internal void Dispose()
    {
        parts.Clear();
        ReleaseTarget();
        ResidentModel.Free(material);
    }

    void ReleaseTarget()
    {
        if(!target)return;
        target.Release();
        ResidentModel.Free(target);
        target=null;
    }

    internal Bounds Measure()
    {
        // Границы считаем после поворота, включая выступающие рога, крылья и оружие.
        Bounds bounds=default;
        bool first=true;
        foreach(var (mesh,m) in parts)
        {
            var b=mesh.bounds;
            for(int i=0;i<8;i++)
            {
                var corner=new Vector3((i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z);
                var point=m.MultiplyPoint3x4(corner);
                if(first)bounds=new Bounds(point,Vector3.zero);
                else bounds.Encapsulate(point);
                first=false;
            }
        }
        return bounds;
    }

    internal void Skin(Dictionary<int,Matrix4x4> pose)
    {
        if(pose!=null)
        {
            joints??=new Matrix4x4[512];
            foreach(var pair in pose)if((uint)pair.Key<joints.Length)joints[pair.Key]=pair.Value;
            material.SetMatrixArray("_ShellPose",joints);
        }
        if(joints!=null)material.SetFloat("_ShellMoving",pose==null?0:1);
    }

    bool DrawParts()
    {
        if(!material || !material.SetPass(0))return false;
        foreach(var (mesh,transform) in parts)Graphics.DrawMeshNow(mesh,transform);
        return true;
    }

    internal RenderTexture Render(int width,int height,float zoom=1,Vector2 pan=default,Bounds? frame=null,
        Dictionary<int,Matrix4x4> pose=null,ModelPreview companion=null)
    {
        if(!material)
        {
            var shader=Resources.Load<Shader>("ResidentPreview");
            if(!shader || !shader.isSupported)return null;
            material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        }
        Skin(pose);
        var b=frame??Measure();
        if(parts.Count==0)return null;
        if(!target || target.width!=width || target.height!=height)
        {
            ReleaseTarget();
            target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32) {
                name="Xeno · Модель",hideFlags=HideFlags.HideAndDontSave
            };
        }
        if(!target.IsCreated() && !target.Create())return null;
        float aspect=(float)width/height;
        h=Mathf.Max(b.extents.y,b.extents.x/aspect)*1.12f/zoom;
        w=h*aspect;
        float distance=b.extents.z+1;
        shift=new Vector3(2*w*pan.x,-2*h*pan.y,distance)-b.center;
        var prior=RenderTexture.active;
        bool srgb=GL.sRGBWrite;
        GL.PushMatrix();
        try
        {
            RenderTexture.active=target;
            GL.sRGBWrite=target.sRGB;
            GL.Clear(true,true,Color.clear);
            GL.LoadProjectionMatrix(Matrix4x4.Ortho(-w,w,-h,h,.1f,distance*2));
            GL.modelview=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Translate(shift);
            if(!DrawParts())return null;
            if(companion!=null)companion.DrawParts();
        }
        finally
        {
            GL.PopMatrix();
            RenderTexture.active=prior;
            GL.sRGBWrite=srgb;
        }
        return target;
    }
}
