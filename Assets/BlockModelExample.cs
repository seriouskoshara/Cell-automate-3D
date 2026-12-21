using UnityEngine;

// A 12-cell rig for immediate testing, also available as an editable asset.
public static class BlockModelExample
{
    public static BlockModel Create(MaterialLibrary library)
    {
        var m = ScriptableObject.CreateInstance<BlockModel>();
        m.name = "Сельский механик";
        m.library = library;
        void Joint(int id, string name, float x, float y, int pair = 0)
        {
            m.parts.Add(new BlockModel.Part { id = id, name = name, pivot = new Vector3(x,y,0),
                lower = new Vector3(-90,-60,-50), upper = new Vector3(90,60,50), mirrorId = pair });
        }
        Joint(1, "Левая нога", -1, 5, 2);
        Joint(2, "Правая нога", 1, 5, 1);
        Joint(3, "Левая рука", -2.5f, 8.5f, 4);
        Joint(4, "Правая рука", 2.5f, 8.5f, 3);
        Joint(5, "Голова", 0, 9);
        Joint(6, "Левая голень", -1, 2.75f, 7);
        Joint(7, "Правая голень", 1, 2.75f, 6);
        Joint(8, "Левая стопа", -1, .5f, 9);
        Joint(9, "Правая стопа", 1, .5f, 8);
        Joint(10, "Левое предплечье", -2.5f, 6.75f, 11);
        Joint(11, "Правое предплечье", 2.5f, 6.75f, 10);
        Joint(12, "Левая кисть", -2.5f, 5, 13);
        Joint(13, "Правая кисть", 2.5f, 5, 12);
        Joint(14, "Туловище", 0, 5);
        m.GetPart(14).upper = new Vector3(90,75,55);
        m.GetPart(14).lower = -m.GetPart(14).upper;
        m.GetPart(5).parentId=14;
        for (int i=0;i<2;i++)
        {
            m.GetPart(6+i).parentId=1+i;
            m.GetPart(8+i).parentId=6+i;
            m.GetPart(3+i).parentId=14;
            m.GetPart(10+i).parentId=3+i;
            m.GetPart(12+i).parentId=10+i;
        }
        foreach (var p in m.parts)
            if (p.id != 5 && p.id != 14) { p.lower = -Vector3.one*180; p.upper = Vector3.one*180; }
        m.rig = new BlockRig {
            enabled=true, head=5, spine=14, primary="grip", support="front",
            leftLeg=new BlockRig.Chain(1,6,8), rightLeg=new BlockRig.Chain(2,7,9),
            leftArm=new BlockRig.Chain(3,10,12), rightArm=new BlockRig.Chain(4,11,13)
        };
        void Box(int id,int color,float x,float y,float z,int w,int h,int d,int n = 1)
        {
            for (int i=0;i<w;i++)
            for (int j=0;j<h;j++)
            for (int k=0;k<d;k++)
                m.blocks.Add(new BlockModel.Block { partId = id, materialId = color, divisions = n,
                    min = new Vector3(x,y,z) + new Vector3(i,j,k)/n });
        }
        for (int i=0;i<2;i++)
        {
            float x = i == 0 ? -2 : 0;
            Box(i+8, 14,x,0,-1,2,1,3);
            Box(i+6, 1,x,1,-1,2,2,2);
            Box(i+1, 1,x,3,-1,2,2,2);
            x = i == 0 ? -3 : 2;
            Box(i+12, 8,x,4.5f,-.5f,2,2,2,2);
            Box(i+10, 10,x,5.5f,-.5f,2,3,2,2);
            Box(i+3, 10,x,7,-.5f,1,2,1);
        }
        Box(0,14,-2,5,-1,4,1,2);
        Box(14,10,-2,6,-1,4,3,2);
        Box(14,1,-1,6,1,4,4,1,2);
        Box(5,3,-1.5f,9,-1,3,2,2);
        Box(5,14,-1,10,1,1,1,1,2);
        Box(5,14,.5f,10,1,1,1,1,2);
        Box(5,8,-1.5f,11,-1,3,1,2);
        Box(5,8,-1.5f,11,1,6,1,2,2);
        var prop=ScriptableObject.CreateInstance<BlockModel>();
        prop.name="Учебный макет";
        prop.library=library;
        for (int i=-3;i<11;i++)
            for (int j=0;j<2;j++)
                prop.blocks.Add(new BlockModel.Block { materialId=i<3 ? 8 : 14, divisions=2,
                    min=new Vector3(j*.5f-.5f,.5f,i*.5f) });
        prop.attachments.Add(new BlockModel.Attachment { name="Рукоять", key="handle" });
        prop.attachments.Add(new BlockModel.Attachment { name="Цевьё", key="front", position=Vector3.forward*1.25f });
        m.attachments.Add(new BlockModel.Attachment { partId=13, name="Хват", key="grip",
            position=m.GetPart(13).pivot, mounted=prop, socketKey="handle", socketName="Рукоять" });
        void Clip(string title, float duration, bool loop, params float[] swing)
        {
            var clip = new BlockMotion { name = title, duration = duration, loop = loop };
            for (int i=0;i<swing.Length;i++)
            {
                var key = new BlockMotion.Key { time = i*duration/(swing.Length-1) };
                float a = swing[i];
                for (int j=1;j<=5;j++)
                {
                    Vector3 angle = Vector3.right * (j == 1 || j == 4 ? a : -a);
                    if (j == 5) angle = Vector3.up * (title == "Покой" ? a*3 : 0);
                    if (title == "Выстрел") angle = j == 4 ? Vector3.left*a : Vector3.zero;
                    key.joints.Add(new BlockModel.JointAngle { id=j, degrees=angle });
                }
                clip.keys.Add(key);
            }
            m.motions.Add(clip);
        }
        Clip("Покой", 3, true, -2,2,-2);
        Clip("Ходьба", .8f, true, -26,26,-26);
        m.motions[1].events.Add(new BlockMotion.Marker { time=.2f,name="Шаг" });
        m.motions[1].events.Add(new BlockMotion.Marker { time=.6f,name="Шаг" });
        Clip("Прыжок", .45f, false, 0,35,18);
        Clip("Выстрел", .22f, false, 65,85,65);
        var reload = new BlockMotion { name=m.reloadClip, duration=1.35f };
        reload.events.Add(new BlockMotion.Marker { time=.1f, name=m.rig.releaseEvent });
        reload.events.Add(new BlockMotion.Marker { time=1.15f, name=m.rig.grabEvent });
        void ReloadPose(float time, float shoulder, float elbow, float lean)
        {
            var key = new BlockMotion.Key { time=time };
            key.joints.Add(new BlockModel.JointAngle { id=3, degrees=new Vector3(shoulder,0,20) });
            key.joints.Add(new BlockModel.JointAngle { id=10, degrees=new Vector3(elbow,-25,0) });
            key.joints.Add(new BlockModel.JointAngle { id=5, degrees=new Vector3(lean,0,0) });
            reload.keys.Add(key);
        }
        ReloadPose(0,-35,-50,0);
        ReloadPose(.55f,20,-68,22);
        ReloadPose(.95f,-12,-95,16);
        ReloadPose(1.35f,-35,-50,0);
        m.motions.Add(reload);
        return m;
    }
}
