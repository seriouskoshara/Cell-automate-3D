using UnityEngine;

// Одни и те же матрицы используются в руке и в окне сборки. На верстаке
// координаты заданы в клетках модели, в мире — в метрах после анимации.
internal static class GunGeometry
{
    internal static readonly Vector3 Optic=new(0,.5f,-3.3f), Special=new(.5f,.5f,-4f),
        Pad=new(-.25f,.5f,-1.8f), Loader=new(0,-.55f,-4f);

    internal static int Attachments(Shotgun gun,MaterialLibrary library,MaterialRegistry reg,
        Vector3 tip,Quaternion axis,float unit,Vector3 grip,Quaternion gripRotation,Vector3 third,
        Matrix4x4[] buf,Vector4[] colors)
    {
        int n=0;
        if (gun.precision || gun.damper)
        {
            colors[n] = new Color(.22f,.43f,.48f);
            buf[n++] = Matrix4x4.TRS(grip + gripRotation * Pad * unit, gripRotation,
                new Vector3(1.15f,1.65f,.5f) * unit);
        }
        void Box(Vector3 center, Vector3 size, Color tint)
        {
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(center, axis, size * unit);
        }
        if (gun.triple)
            Box(third - axis * Vector3.forward * unit, new Vector3(.5f,.5f,2),new Color(.1f,.14f,.19f));
        if (gun.scope || gun.guidance)
            Box(tip + axis * Optic * unit, new Vector3(.5f,.5f,1.3f),
                gun.guidance ? Color.green : Color.gray);
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            var b = gun.blocks[i];
            if (b == BarrelBlock.Empty) continue;
            Box(tip + axis * new Vector3(0,.25f,i-2.7f) * unit, new Vector3(1.2f,.4f,.5f), BlockTint(b,library,reg));
        }
        if(gun.rack!=null)
        {
            for(int side=0;side<2;side++)
            for(int slot=0;slot<ArtifactRack.Slots;slot++)
            for(int node=0;node<2;node++)
            {
                int id=gun.rack.At((GunNode)node,side,slot);
                if(id<0) continue;
                var tint=node==0 ? new Color(.93f,.57f,.17f) : new Color(.24f,.83f,.77f);
                if(gun.rack.Reversed(id)) tint=Color.Lerp(tint,Color.white,.45f);
                var local=new Vector3((side-.5f)*.65f,.34f,(node==0 ? -4.7f : -2.35f)+slot*.56f);
                Box(tip+axis*local*unit,new Vector3(.44f,.24f,.38f),tint);
            }
        }
        if (gun.fastReload) Box(tip + axis * Loader*unit, new Vector3(.65f,.4f,.9f), Color.yellow);
        if (gun.relic != GunRelic.None)
            Box(tip + axis * Special*unit, new Vector3(.4f,.6f,.8f),
                gun.relic == GunRelic.Fork ? Color.cyan : gun.relic == GunRelic.Mark ? Color.red : Color.green);
        if (gun.Shield) Box(tip - axis * Vector3.forward * (.4f * unit),new Vector3(1.5f,1,.25f),Color.cyan);
        return n;
    }

    static Color BlockTint(BarrelBlock b,MaterialLibrary library,MaterialRegistry reg)
    {
        if (b == BarrelBlock.Split) return Color.yellow;
        if (b == BarrelBlock.Sine) return Color.magenta;
        byte id = GunMaterial.Resolve(b, library, reg);
        return id == 0 ? Color.white : library.materials[id].color;
    }

    internal static int Fallback(Vector3 origin,Quaternion aim,float vs,Shotgun gun,MaterialLibrary library,
        MaterialRegistry reg,Matrix4x4[] buf,Vector4[] colors,float open)
    {
        int n = 0;
        var wood = new Color(.42f,.16f,.05f);
        var steel = new Color(.1f,.14f,.19f);
        Quaternion hinge = Quaternion.Euler(32 * open,0,0);
        void Box(Vector3 center, Vector3 size, Color tint, bool front = false)
        {
            Quaternion rotation = front ? aim * hinge : aim;
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS((origin + rotation * center) * vs, rotation, size * vs);
        }
        Box(new Vector3(0,-.3f,-1.7f),new Vector3(.9f,1,2.6f),gun.precision ? steel : wood);
        Box(Vector3.zero,new Vector3(1.4f,1,1.3f),Color.gray);
        Box(new Vector3(0,.65f,0),gun.scope ? new Vector3(.5f,.5f,1.6f) : Vector3.one * .25f,
            gun.guidance ? Color.green : steel);
        Box(new Vector3(0,-.4f,1.75f),new Vector3(1.2f,.4f,2),wood,true);
        for (int i = 0; i < gun.Muzzles; i++)
        {
            float x = (i - (gun.Muzzles-1)*.5f)*.65f;
            Box(new Vector3(x,0,2.5f),new Vector3(.6f,.6f,5),steel,true);
            Box(new Vector3(x,0,5),new Vector3(.5f,.5f,.04f),Color.black,true);
        }
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            BarrelBlock b = gun.blocks[i];
            if (b == BarrelBlock.Empty) continue;
            Color tint = BlockTint(b,library,reg);
            Box(new Vector3(0,.3f,1.4f+i),new Vector3(.7f*gun.Muzzles,.35f,.5f),tint,true);
        }
        if (gun.Shield) Box(new Vector3(0,0,4.2f),new Vector3(2.2f,1,.25f),Color.cyan,true);
        return n;
    }
}
