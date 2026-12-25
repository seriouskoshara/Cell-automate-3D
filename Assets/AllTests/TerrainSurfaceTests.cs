#if UNITY_EDITOR
using UnityEngine;

public static class TerrainSurfaceTests
{
    public static void CheckViewLimit(MaterialLibrary library,MaterialRegistry reg)
    {
        var w=new VoxelWorld(32,64,32);
        w.SetWindow(31,31);
        var vr=new VoxelRenderer(w,reg) { cullChunks=false, shadows=false };
        try
        {
            vr.Refresh(library);
            byte stone=(byte)library.materials.FindIndex(m=>m.name=="Stone");
            var ops=new CellOperations(w);
            ops.SetKinds(reg.kind);
            int Cell(int y) => w.Idx(512,y,512);
            int Trace() => vr.TraceView(new Vector3(512.5f,18.5f,512.5f)*vr.voxelSize,
                new Vector3(512.5f,80,512.5f)*vr.voxelSize);
            // Участок породы вдали от луча. После среза открывается вся
            // плоскость, включая ранее закрытую клетку в центре.
            for (int x=500;x<503;x++)
            for (int z=500;z<503;z++)
            for (int y=30;y<=32;y++) ops.Create(w.Idx(x,y,z),stone);
            ops.Create(Cell(58),stone);
            ops.Create(Cell(37),stone);
            void View(int limit,int cubes)
            {
                if (Trace()!=limit) throw new System.Exception("Неверная граница среза "+limit);
                vr.SetViewLimit(limit);
                vr.Render();
                if (vr.drawn!=cubes || Trace()!=limit)
                    throw new System.Exception($"Срез {limit}, видно {vr.drawn} вместо {cubes}");
            }
            View(32,18);
            ops.Clear(Cell(37));
            View(48,26);
            ops.Clear(Cell(58));
            View(64,26);
            ops.Create(Cell(20),stone);
            View(16,0);
            ops.Clear(Cell(20));
            View(64,26);
        }
        finally { vr.Dispose(); }
        Debug.Log("PASS Срез мира, две преграды, верх грунта, восстановление обзора");
    }

    // В открытом мире под сплошным грунтом нет меша дна, который скрыл бы щели.
    public static void CheckShot(MaterialLibrary library, MaterialRegistry reg, Camera cam)
    {
        var w = new VoxelWorld(32,32,32);
        w.SetWindow(31,31);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        var gen = new ColumnGenerator(12345,w.sy,new GenSettings {
            baseHeight=16, amplitude=0, detail=0, waterLevel=2, grassDensity=1, treeCount=0
        },library);
        var column = new WorldColumn(w.ncy);
        for (int z=31; z<=32; z++)
        for (int x=31; x<=32; x++)
        {
            column.Reset(x,z);
            gen.Fill(column);
            column.IndexMaterials();
            column.Install(w,ops,null);
        }

        var fp = new FreeParticles(w,ops,reg,128);
        var shots = new Projectiles(w,reg,fp,ops,library);
        var renderer = new VoxelRenderer(w,reg) { shadows=false };
        var previous = RenderTexture.active;
        var image = new Texture2D(cam.targetTexture.width,cam.targetTexture.height,TextureFormat.RGB24,false);
        try
        {
            fp.SetLibrary(library);
            // Попадание на пересечении границ чанков по всем трём осям.
            var center = new Vector3(512.5f,16.5f,512.5f);
            var round = new Shotgun(library,reg).Build(0).round;
            shots.Spawn(center + Vector3.up*4,Vector3.down*round.speed,center,round);
            shots.Step(.05f);
            if (w.g[w.Idx(512,17,512)] != 0 || w.g[w.Idx(512,16,512)] != 0)
                throw new System.Exception("Выстрел не вскрыл грунт");

            renderer.Refresh(library);
            renderer.Configure(new RenderOptions { rounded=true, frustumCulling=false, cellLight=false, dustLimit=0 },fp);
            cam.backgroundColor = Color.magenta;
            cam.orthographicSize = 3 * renderer.voxelSize;
            cam.transform.position = (center + new Vector3(3,10,-4)) * renderer.voxelSize;
            cam.transform.LookAt(center * renderer.voxelSize);
            renderer.BeginLights(cam,0);
            renderer.Render();
            renderer.EndLights();
            cam.Render();
            RenderTexture.active = cam.targetTexture;
            image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);
            foreach (var pixel in image.GetPixels32())
                if (pixel.r > 240 && pixel.b > 240 && pixel.g < 15)
                    throw new System.Exception("В стыке блоков после выстрела виден фон камеры");
            Debug.Log("TERRAIN SHOT PASS");
        }
        finally
        {
            RenderTexture.active = previous;
            Object.Destroy(image);
            renderer.Dispose();
            shots.Dispose();
            fp.Dispose();
        }
    }
}
#endif
