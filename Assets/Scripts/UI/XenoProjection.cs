using UnityEngine;

// Локальная сетка окна 300 × 94. Нижняя часть с расшифровкой
// раскрывается только при переходе из мира в экранную плоскость.
internal sealed class XenoProjection
{
    bool expanded;
    float progress;
    internal float Open => Mathf.SmoothStep(0,1,progress);

    internal void Update(bool toggle,bool hidden,float dt)
    {
        if(hidden) expanded=false;
        else if(toggle) expanded=!expanded;
        progress=Mathf.MoveTowards(progress,expanded?1:0,dt/.22f);
    }

    // Анимация Tab начинается у физической дальней плоскости проектора.
    internal readonly struct Layout
    {
        readonly Vector4 origin,forward,right,vertical;
        readonly float width,height,distance,reach;
        internal readonly float face;

        internal Layout(Camera cam,XenoProjector.Beam beam)
        {
            width=cam.pixelWidth;
            height=cam.pixelHeight;
            distance=beam.offset;
            reach=beam.reach;
            origin=Project(cam,beam.origin);
            forward=Project(cam,beam.origin+beam.axis)-origin;
            right=Project(cam,beam.origin+beam.right)-origin;
            face=Mathf.InverseLerp(.025f,.22f,Mathf.Abs(Vector3.Dot(cam.transform.forward,beam.axis)));
            vertical=(Project(cam,beam.origin+beam.up)-origin)*face;
        }

        static Vector4 Project(Camera cam,Vector3 p)
        {
            var s=cam.WorldToScreenPoint(p);
            float z=cam.orthographic ? 1 : s.z;
            return new Vector4(s.x*z,(cam.pixelHeight-s.y)*z,0,z);
        }

        internal Matrix4x4 Panel(int side,bool lower,float open)
        {
            float w=Mathf.Min(460,Mathf.Min(width*.23f,height*.37f));
            float h=w*156/300;
            float x=side<0 ? width*.029f : width*.971f-w;
            float y=lower ? height*.954f-h : height*.046f;
            float rows=94+62*open;
            var flat=Matrix4x4.TRS(new Vector3(x,y,0),Quaternion.identity,new Vector3(w/300,h/rows,1));
            // В виде из глаз нет предварительной проекции на сцену.
            if(open>=1 || reach<=0) return flat;

            var center=side*distance*right+reach*forward;
            var across=XenoProjector.HalfWidth*right;
            var up=XenoProjector.HalfHeight*vertical;
            var start=origin+center-across+up*(lower?-.06f:1);
            var dx=2*across;
            var dy=-.94f*up;
            float depth=start.w+(dx.w+dy.w)*.5f;
            if(depth<=0) return flat;
            var m=Matrix4x4.identity;
            m.SetColumn(0,Vector4.Lerp(dx/(300*depth),flat.GetColumn(0),open));
            m.SetColumn(1,Vector4.Lerp(dy/(rows*depth),flat.GetColumn(1),open));
            m.SetColumn(3,Vector4.Lerp(start/depth,flat.GetColumn(3),open));
            // Два торца на одном вертикальном стекле разделяем на несколько
            // пикселей, чтобы были видны оба источника света.
            float offset=(lower?1:-1)*Mathf.Clamp(height*.0038f,3,7)*(1-face)*(1-open);
            m.SetRow(1,m.GetRow(1)+m.GetRow(3)*offset);
            return m;
        }
    }
}
