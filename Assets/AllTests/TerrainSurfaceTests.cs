#if UNITY_EDITOR
using UnityEngine;

public static class TerrainSurfaceTests
{
    // Смотрим только на доски через стык чанков. Ни сама клетка огня,
    // ни её силуэт в контрольную область не попадают.
    public static void CheckFireLight(MaterialLibrary lib,MaterialRegistry reg,Camera cam)
    {
        var smokeWorld=new VoxelWorld(32,64,32);
        smokeWorld.SetWindow(251,251);
        var smokeOps=new CellOperations(smokeWorld);
        smokeOps.SetKinds(reg.kind);
        var light=new GridLighting(smokeWorld);
        try
        {
            var settings=new RenderOptions{cellLight=true};
            byte smoke=(byte)lib.materials.FindIndex(m=>m.name=="Smoke");
            byte fire=(byte)lib.materials.FindIndex(m=>m.name=="Fire");
            int low=smokeWorld.Idx(smokeWorld.MinX+8,4,smokeWorld.MinZ+8);
            int high=smokeWorld.Idx(smokeWorld.MinX+8,42,smokeWorld.MinZ+8);
            light.Refresh(lib);
            smokeOps.Create(low,fire);
            if (!light.Update(settings,.25f,.2f,1)) throw new System.Exception("Нет сетки света");
            smokeOps.Create(low+1,smoke);
            smokeOps.Create(high,smoke);
            light.Update(settings,.25f,.2f,2);
            if (light.dispatches!=0) throw new System.Exception("Дым вызвал лишний пересчёт освещения");
            smokeOps.Create(high,fire);
            light.Update(settings,.25f,.2f,3);
            if (light.dispatches==0 || Shader.GetGlobalTexture("_WorldIrradiance").height<43)
                throw new System.Exception("Пропал огонь над столбом дыма");
        }
        finally { light.Dispose(); }

        var savedFill=Shader.GetGlobalVector("_CellNightFill");
        var savedPalette=Shader.GetGlobalVector("_NightPalette");
        var old=RenderTexture.active;
        var image=new Texture2D(12,12,TextureFormat.RGB24,false);
        try
        {
            foreach (bool grid in new[]{true,false})
            {
                var w=new VoxelWorld(32,16,32);
                w.SetWindow(251,251);
                var ops=new CellOperations(w);
                ops.SetKinds(reg.kind);
                int x=w.MinX+15,z=w.MinZ+15;
                byte wood=(byte)lib.materials.FindIndex(m=>m.name=="Wood");
                byte source=(byte)lib.materials.FindIndex(m=>m.name==(grid ? "Fire" : "BurningWood"));
                for(int i=-8;i<=8;i++)
                for(int j=-8;j<=8;j++) ops.Create(w.Idx(x+i,3,z+j),wood);
                ops.Create(w.Idx(x,4,z),source);
                var vr=new VoxelRenderer(w,reg){shadows=false,voxelSize=.25f};
                try
                {
                    var center=new Vector3(x+.5f,4,z+.5f)*vr.voxelSize;
                    cam.orthographic=true;
                    cam.orthographicSize=2;
                    cam.transform.SetPositionAndRotation(center+Vector3.up*10,Quaternion.Euler(90,0,0));
                    vr.Refresh(lib);
                    var options=new RenderOptions{cellLight=grid,frustumCulling=false,gpuInstances=true};
                    vr.Configure(options,null,.2f);
                    vr.BeginLights(cam,4);
                    vr.Render();
                    vr.EndLights();
                    Shader.SetGlobalVector("_CellNightFill",new Vector4(0,0,0,1));
                    Shader.SetGlobalVector("_NightPalette",new Vector4(1,4,0,vr.HasPointLights?1:0));
                    cam.Render();
                    RenderTexture.active=cam.targetTexture;
                    Color Floor(int cells)
                    {
                        var p=cam.WorldToScreenPoint(center+Vector3.right*(cells*vr.voxelSize));
                        image.ReadPixels(new Rect(p.x-6,p.y-6,12,12),0,0);
                        return image.GetPixel(6,6);
                    }
                    var near=Floor(2);
                    var far=Floor(8);
                    Debug.Log($"FIRE LIGHT grid={grid} near={near} far={far}");
                    if (near.r<far.r+.08f || near.g<far.g+.015f || near.r<=near.b)
                        throw new System.Exception("Огонь не освещает пол ночью");
                }
                finally { vr.Dispose(); }
            }
        }
        finally
        {
            Shader.SetGlobalVector("_CellNightFill",savedFill);
            Shader.SetGlobalVector("_NightPalette",savedPalette);
            RenderTexture.active=old;
            Object.Destroy(image);
        }
    }

    // Один прожектор и четыре участка пола за проёмом, листом, блоками Glass и стеной.
    // Камера сверху видит сам пол, стекло пересекает только луч фонаря.
    public static void CheckGlassLight(MaterialLibrary lib,MaterialRegistry reg,Camera cam)
    {
        const int start=3200;
        const float vs=.25f;
        var w=new VoxelWorld(32,16,32);
        w.SetWindow(start/16,start/16);
        var ops=new CellOperations(w);
        ops.SetKinds(reg.kind);
        byte wood=(byte)lib.materials.FindIndex(m=>m.name=="Wood");
        for(int x=4;x<28;x++)
        for(int z=20;z<26;z++) ops.Create(w.Idx(start+x,3,start+z),wood);
        w.panes=new WindowPanes(w,new[]{new BoundsInt(start+13,4,start+12,3,11,1),
            new BoundsInt(start+7,8,start+4,1,8,4)});
        w.panes.Refresh();
        for(int x=16;x<22;x++)
        for(int y=4;y<15;y++) ops.Create(w.Idx(start+x,y,start+12),x<19 ? reg.glass : wood);

        var vr=new VoxelRenderer(w,reg){voxelSize=vs,shadows=true};
        var spot=new GameObject("Glass light test").AddComponent<Light>();
        var air=new Material(Resources.Load<Shader>("ChestShaft"));
        var old=RenderTexture.active;
        var image=new Texture2D(8,8,TextureFormat.RGB24,false);
        string[] names={"_ChestSource","_ChestAxis","_BeamSpread","_ChestShadowIndex","_CellNightFill","_NightPalette"};
        var saved=System.Array.ConvertAll(names,name=>Shader.GetGlobalVector(name));
        try
        {
            var center=new Vector3(start+16,4,start+23)*vs;
            var origin=center+new Vector3(0,9,-21)*vs;
            cam.orthographic=true;
            cam.orthographicSize=4;
            cam.transform.SetPositionAndRotation(center+Vector3.up*10,Quaternion.Euler(90,0,0));
            spot.type=LightType.Spot;
            spot.color=Color.black;
            spot.shadows=LightShadows.Hard;
            spot.spotAngle=85;
            spot.range=16;
            spot.transform.SetPositionAndRotation(origin,Quaternion.LookRotation(center-origin));
            vr.Refresh(lib);
            vr.Configure(new RenderOptions{cellLight=false,frustumCulling=false},null);
            vr.BeginLights(cam,0);
            vr.Render();
            vr.EndLights();
            Shader.SetGlobalVector("_ChestSource",new Vector4(origin.x,origin.y,origin.z,1f/14));
            Shader.SetGlobalVector("_ChestAxis",(center-origin).normalized);
            Shader.SetGlobalVector("_BeamSpread",new Vector4(.675f,.425f,vs,0));
            Shader.SetGlobalVector("_ChestShadowIndex",new Vector4(0,.55f,0,0));
            Shader.SetGlobalVector("_CellNightFill",new Vector4(0,0,0,1));
            Shader.SetGlobalVector("_NightPalette",Vector4.zero);
            cam.Render();
            RenderTexture.active=cam.targetTexture;
            float Sample(Vector3 at)
            {
                var p=cam.WorldToScreenPoint(at);
                image.ReadPixels(new Rect(p.x-4,p.y-4,8,8),0,0);
                float sum=0;
                foreach(var c in image.GetPixels()) sum+=c.r;
                return sum/64;
            }
            float Floor(int x)=>Sample(center+Vector3.right*(x*vs));
            float open=Floor(-9),pane=Floor(-3),glass=Floor(3),wall=Floor(9);
            Debug.Log($"GLASS LIGHT open={open:F3} pane={pane:F3} glass={glass:F3} wall={wall:F3}");
            if(open<.1f || wall>open*.3f || pane<open*.6f || glass<open*.6f)
                throw new System.Exception("Проверьте тени фонаря за стеклом и стеной");

            // Второй лист стоит между камерой и пучком, за пределами конуса.
            // Смотрим сбоку на свет в воздухе через стекло и рядом с ним.
            var axis=spot.transform.forward;
            cam.transform.SetPositionAndRotation(origin+axis-Vector3.right*10,Quaternion.LookRotation(Vector3.right));
            cam.orthographicSize=2;
            cam.backgroundColor=Color.black;
            Shader.SetGlobalVector("_ChestShadowIndex",new Vector4(0,.55f,1f/6,0));
            Shader.SetGlobalVector("_BeamSpread",new Vector4(.675f,.425f,vs,.45f));
            var cube=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Graphics.RenderMesh(new RenderParams(air),cube,0,
                Matrix4x4.TRS(origin+axis*3,spot.transform.rotation,new Vector3(12*.675f,12*.425f,6)));
            cam.Render();
            RenderTexture.active=cam.targetTexture;
            float behind=Sample(origin+axis),beside=Sample(origin+axis*1.9f);
            Debug.Log($"GLASS SHAFT behind={behind:F3} beside={beside:F3}");
            if(beside<.03f || behind<beside*.5f)
                throw new System.Exception("Стекло скрывает свет фонаря в воздухе");
        }
        finally
        {
            for(int i=0;i<names.Length;i++) Shader.SetGlobalVector(names[i],saved[i]);
            RenderTexture.active=old;
            spot.enabled=false;
            Object.Destroy(spot.gameObject);
            Object.Destroy(air);
            Object.Destroy(image);
            vr.Dispose();
        }
    }

    public static void CheckChestLight()
    {
        var source=new Vector3(1010.25f,10.6f,998.5f);
        var forward=new Vector3(.6f,0,.8f);
        foreach (float height in new[]{-3f,0,6f})
        {
            var target=source+forward*5+Vector3.up*height+Vector3.right*.3f;
            var axis=ChestLight.Direction(source,forward,target,23);
            if((axis-(target-source).normalized).sqrMagnitude>1e-6f)
                throw new System.Exception("Луч отклонился от точки прицеливания");
        }
        var walking=ChestLight.Direction(source,forward,null,23);
        var overhead=ChestLight.Direction(source,forward,source+Vector3.up,23);
        if(Mathf.Abs(walking.y+Mathf.Sin(23*Mathf.Deg2Rad))>.0001f ||
            overhead.y<.95f || Vector3.Dot(overhead,forward)<.1f)
            throw new System.Exception("Неверный наклон нагрудного фонаря");
    }

    // Две одинаковые фигуры в одном кадре. Слева обычные матрицы,
    // справа отбор compute-шейдером и одна матрица на всё тело.
    public static void CheckIndirect(MaterialLibrary library,MaterialRegistry reg,Camera cam)
    {
        if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsIndirectArgumentsBuffer) return;
        var world=new VoxelWorld(16,16,16);
        var cpu=new VoxelRenderer(world,reg) { shadows=false };
        var gpu=new VoxelRenderer(world,reg) { shadows=false };
        var fp=new FreeParticles(world,new CellOperations(world),reg,32);
        var target=cam.targetTexture;
        var old=RenderTexture.active;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try
        {
            fp.SetLibrary(library);
            cam.orthographic=true;
            cam.orthographicSize=1.5f;
            cam.backgroundColor=Color.magenta;
            cam.transform.SetPositionAndRotation(new Vector3(30,2,20),Quaternion.identity);
            float offset=cam.orthographicSize*target.width/target.height*.5f;
            var surface=new System.Collections.Generic.List<VoxelRenderer.BodyVoxel>();
            for (int i=0;i<9;i++)
            {
                int joined=(i%3>0?1:0) | (i%3<2?2:0) | (i>=3?4:0) | (i<6?8:0);
                surface.Add(new VoxelRenderer.BodyVoxel {
                    joined=(byte)joined,
                    center=new Vector3(i%3-1,i/3-1,0)*.25f, index=i, material=(byte)(i%2+1), noise=(i+1)*.1f });
            }
            var damage=new byte[]{0,0,90,0,0,0,0,0,0};
            gpu.CheckBufferGrowth();
            gpu.CheckWaveRanges(GunMaterial.Resolve(GunCard.Stone,library,reg));
            long before=PerfStats.gpuInstances;
            foreach (var vr in new[]{cpu,gpu})
            {
                vr.Refresh(library);
                vr.Configure(new RenderOptions { gpuInstances=vr==gpu,cellLight=false,
                    frustumCulling=false,rounded=true },null);
                vr.BeginLights(cam,0);
                vr.Render();
                var center=new Vector3(30+(vr==gpu ? offset : -offset),2,25);
                vr.QueueBody(surface,Matrix4x4.TRS(center,Quaternion.Euler(12,21,30),Vector3.one),
                    .25f,.25f,vr.heightShade,damage,1,new Bounds(center,Vector3.one*2));
                vr.FlushBodies();
            }
            // Вызываем также процедурный вариант шейдера искр.
            fp.BodyDebris(new Vector3(120,12,100),1,Vector3.up,12);
            fp.Render(.25f,true);
            cam.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            var pixels=image.GetPixels32();
            int solid=0,different=0;
            for (int y=target.height/3;y<2*target.height/3;y++)
            for (int x=target.width/6;x<target.width/3;x++)
            {
                var a=pixels[y*target.width+x];
                var b=pixels[y*target.width+x+target.width/2];
                if (a.g>15 || a.b<200) solid++;
                if (Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)>36) different++;
            }
            Debug.Log($"INDIRECT CHECK solid={solid} differences={different} candidates={PerfStats.gpuInstances-before}");
            if (PerfStats.gpuInstances-before!=9 || solid<1000 || different>solid/12)
                throw new System.Exception("Несовпадение изображения физического тела на CPU и GPU");
        }
        finally
        {
            RenderTexture.active=old;
            Object.Destroy(image);
            cpu.Dispose(); gpu.Dispose(); fp.Dispose();
        }
    }

    // Слева CPU и справа GPU. Стебель пересекает границу двух чанков.
    // Сравниваем силуэты под круглой и наклонённой опорой.
    public static void CheckGrass(MaterialLibrary library, MaterialRegistry reg, Camera cam)
    {
        if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsIndirectArgumentsBuffer) return;
        var target=cam.targetTexture;
        var old=RenderTexture.active;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        const int start=1600;
        cam.orthographic=true;
        cam.orthographicSize=8f*target.height/target.width;
        cam.backgroundColor=Color.magenta;
        cam.transform.SetPositionAndRotation(new Vector3(start+8,16,start-6),Quaternion.identity);
        long before=PerfStats.gpuInstances;
        var renderers=new VoxelRenderer[2];
        try
        {
            for(int side=0;side<2;side++)
            {
                var w=new VoxelWorld(32,32,32);
                w.SetWindow(start/16,start/16);
                var ops=new CellOperations(w);
                ops.SetKinds(reg.kind);
                int x=start+3+side*8;
                for(int y=14;y<19;y++) ops.Create(w.Idx(x,y,start+4),17);
                for(int y=14;y<17;y++) ops.Create(w.Idx(x+2,y,start+4),17);
                var vr=renderers[side]=new VoxelRenderer(w,reg) { voxelSize=1, shadows=false };
                vr.Refresh(library);
                vr.Configure(new RenderOptions { gpuInstances=side==1, cellLight=false,
                    frustumCulling=false, rounded=true, grassRecovery=1 },null);
                vr.BeginLights(cam,0);
                vr.PlantContact(new Vector3(x+.3f,15,start+4.5f),Vector3.one*.4f,Quaternion.identity,true);
                vr.PlantContact(new Vector3(x+2.7f,15,start+4.5f),Vector3.one*.4f,Quaternion.Euler(25,10,40));
                vr.Render();
            }
            cam.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            var pixels=image.GetPixels32();
            int solid=0,different=0,colors=0;
            bool Filled(Color32 c)=>c.g>15 || c.b<200;
            for(int y=0;y<target.height;y++)
            for(int x=0;x<target.width/2;x++)
            {
                int i=y*target.width+x;
                var a=pixels[i];
                var b=pixels[i+target.width/2];
                bool used=Filled(a);
                if(used) solid++;
                if(used!=Filled(b)) different++;
                if(used && Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)>36) colors++;
            }
            long submitted=PerfStats.gpuInstances-before;
            Debug.Log($"GRASS CHECK solid={solid} differences={different} colors={colors} candidates={submitted}");
            if(submitted!=4 || solid<1000 || different>solid/30 || colors>solid/12)
                throw new System.Exception("Несовпадение примятой травы на CPU и GPU");
        }
        finally
        {
            RenderTexture.active=old;
            Object.Destroy(image);
            foreach(var vr in renderers) vr?.Dispose();
        }
    }

    // Скользящий свет на пересечении четырёх чанков. Без карты теней и
    // внешнего освещения любой провал в центре луча означает неверную нормаль.
    public static void CheckFlatLight(MaterialLibrary library,MaterialRegistry reg,Camera cam)
    {
        const int start=4000;
        var w=new VoxelWorld(32,16,32);
        w.SetWindow(start/16,start/16);
        var ops=new CellOperations(w);
        ops.SetKinds(reg.kind);
        byte wood=(byte)library.materials.FindIndex(m=>m.name=="Wood");
        for(int z=8;z<24;z++)for(int x=8;x<24;x++)ops.Create(w.Idx(start+x,7,start+z),wood);
        var vr=new VoxelRenderer(w,reg){shadows=false};
        var old=RenderTexture.active;
        var target=cam.targetTexture;
        var image=new Texture2D(192,128,TextureFormat.RGB24,false);
        string[] names={"_ChestSource","_ChestAxis","_BeamSpread","_ChestShadowIndex","_CellNightFill"};
        var saved=System.Array.ConvertAll(names,name=>Shader.GetGlobalVector(name));
        try
        {
            var center=new Vector3(start+16,8,start+16)*vr.voxelSize;
            var origin=center+new Vector3(2,1.25f,-4);
            cam.orthographic=true;
            cam.orthographicSize=2;
            cam.backgroundColor=Color.black;
            cam.transform.rotation=Quaternion.Euler(76,11,0);
            cam.transform.position=center-cam.transform.forward*10;
            vr.Refresh(library);
            vr.Configure(new RenderOptions{gpuInstances=false,rounded=false,cellLight=false,frustumCulling=false},null);
            vr.BeginLights(cam,0);
            vr.Render();
            vr.EndLights();
            Shader.SetGlobalVector("_ChestSource",new Vector4(origin.x,origin.y,origin.z,1f/14));
            Shader.SetGlobalVector("_ChestAxis",(center-origin).normalized);
            Shader.SetGlobalVector("_BeamSpread",new Vector4(.675f,.425f,vr.voxelSize,0));
            Shader.SetGlobalVector("_ChestShadowIndex",new Vector4(-1,.55f,0,0));
            Shader.SetGlobalVector("_CellNightFill",new Vector4(0,0,0,1));
            cam.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect((target.width-image.width)/2,(target.height-image.height)/2,image.width,image.height),0,0);
            int holes=0;
            foreach(var p in image.GetPixels32())if(p.r<24)holes++;
            if(holes>4)throw new System.Exception($"Тёмные швы внутри луча на ровном полу: {holes} пикселей");
            Debug.Log($"PASS Ровный пол под фонарём, тёмных пикселей: {holes}");
        }
        finally
        {
            for(int i=0;i<names.Length;i++)Shader.SetGlobalVector(names[i],saved[i]);
            RenderTexture.active=old;
            Object.Destroy(image);
            vr.Dispose();
        }
    }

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
            int open=w.Idx(513,31,513);
            ops.Create(open,stone);
            View(64,27);
            // Принудительно начинаем с единственного, полного варианта.
            w.MarkAllDirty();
            View(64,27);
            long start=PerfStats.chunksRebuilt;
            void Slice(int cubes)
            {
                vr.SetViewLimit(32);
                vr.Render();
                if(vr.drawn!=cubes) throw new System.Exception("Потеря верхней грани среза");
            }
            Slice(19);
            if(PerfStats.chunksRebuilt!=start+1)
                throw new System.Exception("Срез должен обновить только затронутую поверхность");
            View(64,27);
            Slice(19);
            if(PerfStats.chunksRebuilt!=start+1)
                throw new System.Exception("Повторная сборка при переключении среза");
            ops.Clear(w.Idx(500,31,500));
            Slice(18);
            View(64,26);
            Slice(18);
            View(64,26);
            vr.CheckDeferredSurface(w.ChunkOf(open));
            // A disabled camera can still submit a manual offscreen render.
            var cameraObject=new GameObject("Manual culling test");
            try
            {
                var camera=cameraObject.AddComponent<Camera>();
                camera.enabled=false;
                camera.orthographic=true;
                camera.orthographicSize=50*vr.voxelSize;
                camera.transform.position=new Vector3(512,80,512)*vr.voxelSize;
                camera.transform.rotation=Quaternion.LookRotation(Vector3.down,Vector3.forward);
                vr.cullChunks=true;
                vr.BeginLights(camera,0);
                vr.Render();
                if(!vr.HasViewPlanes || vr.drawn!=26)throw new System.Exception("Потерян кадр ручной камеры");
                camera.transform.position+=Vector3.right*(256*vr.voxelSize);
                vr.Render();
                if(vr.drawn!=0)throw new System.Exception("Сетка за пределами кадра ручной камеры");
                camera.transform.position-=Vector3.right*(256*vr.voxelSize);
                vr.Render();
                if(vr.drawn!=26)throw new System.Exception("Возврат видимых чанков в кадр");
            }
            finally{UnityEngine.Object.DestroyImmediate(cameraObject);}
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

// Управляем видимостью одного чанка без зависимости от положения солнца
// в тестовой сцене. В нём один каменный куб без соседей.
public partial class VoxelRenderer
{
    sealed partial class GpuBatch
    {
        public void CheckWave(int stone)
        {
            var page=new GpuPage{offset=9,count=22};
            int other=stone==1?2:1;
            page.groups.Add((other,4));
            page.groups.Add((stone,5));
            page.groups.Add((other,6));
            page.groups.Add((stone,7));
            Begin();
            Submit(page,default,0,0,0);
            if(submitted!=10 || totals[other*2]!=10 || totals[stone*2]!=0 || work.Count!=2 ||
                work[0].first!=9 || work[0].count!=4 || work[1].first!=18 || work[1].count!=6)
                throw new System.Exception("Неверные диапазоны сетки при попадании");
            owner.waveFrame.Evaluate(strengthPercent:0);
            Begin();
            Submit(page,default,0,0,0);
            if(submitted!=22 || work.Count!=1 || work[0].first!=9 || work[0].count!=22)
                throw new System.Exception("Восстановление сетки после волны");
        }

        public void CheckGrowth()
        {
            Begin();
            var a=new GpuPage();
            int first=Reserve(a,3);
            for(int i=0;i<3;i++) source[first+i].position=new Vector4(1,2,3,4+i);
            UploadCells();
            long before=PerfStats.gpuUploadBytes;
            Begin();
            var b=new GpuPage();
            int second=Reserve(b,7);
            for(int i=0;i<7;i++) source[second+i].position=new Vector4(5,6,7,8+i);
            UploadCells();
            var data=new GpuCell[cells.count];
            cells.GetData(data);
            bool ok=PerfStats.gpuUploadBytes-before==7*48L;
            for(int i=0;i<3;i++) ok &= data[a.offset+i].position==new Vector4(1,2,3,4+i);
            for(int i=0;i<7;i++) ok &= data[b.offset+i].position==new Vector4(5,6,7,8+i);
            if(!ok) throw new System.Exception("Потеря данных при росте буфера геометрии");
            Debug.Log("PASS Расширение буфера на GPU с сохранением прежних страниц");
        }
    }

    internal void CheckWaveRanges(byte stone)
    {
        var batch=new GpuBatch(this,false,Resources.Load<ComputeShader>("VoxelCull"));
        var cell=new Vector3Int(8,8,8);
        int index=w.Idx(8,8,8);
        byte saved=w.g[index];
        try
        {
            w.g[index]=stone;
            waveFrame=new ImpactWaves(w,reg);
            using(waveFrame.Begin(cell,Vector3Int.back)){}
            waveFrame.Step(.065f);
            waveFrame.Evaluate();
            batch.CheckWave(stone);
            Debug.Log("PASS Ударная волна, разделение и восстановление диапазонов GPU");
        }
        finally{waveFrame=null;w.g[index]=saved;batch.Dispose();}
    }

    internal void CheckBufferGrowth()
    {
        var batch=new GpuBatch(this,true,Resources.Load<ComputeShader>("VoxelCull"));
        try { batch.CheckGrowth(); }
        finally { batch.Dispose(); }
    }

    internal void CheckDeferredSurface(int c)
    {
        mergeShadows=true;
        shadowOnly[c]=distantShadow[c]=true;
        w.chunkDirty[c]=true;
        Rebuild(c);
        w.chunkDirty[c]=false;
        var cache=cc[c];
        if(!cache.surfaceDeferred || cache.hasCubes || cache.shadow?.Quads!=6 || NeedsSurface(c))
            throw new System.Exception("Тень без поверхности куба");
        shadowOnly[c]=false;
        if(!NeedsSurface(c)) throw new System.Exception("Куб не вернулся в кадр");
        Rebuild(c);
        if(NeedsSurface(c) || !cache.hasCubes || cache.keys.Count!=1 || cache.c[cache.keys[0]]!=1 ||
            cache.shadow.Quads!=6)
            throw new System.Exception("Неверная геометрия после возврата в кадр");
    }
}
#endif
