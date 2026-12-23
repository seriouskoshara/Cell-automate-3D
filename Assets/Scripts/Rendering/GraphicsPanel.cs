using UnityEngine;

// Runtime controls are session-local and share the Inspector values.
internal sealed class GraphicsPanel
{
    internal bool open;
    Vector2 scroll;

    static float Slider(string title,float value,float min,float max)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(title,GUILayout.Width(194));
        float result = GUILayout.HorizontalSlider(value,min,max,GUILayout.Width(130));
        GUILayout.Label(result.ToString("0.##"),GUILayout.Width(52));
        GUILayout.EndHorizontal();
        return result;
    }

    static void Preset(WorldController w,int tier)
    {
        var o=w.graphics;
        o.cellLight = tier>0;
        o.lightSteps = tier==2 ? 10 : 6;
        o.updatesPerSecond = tier==2 ? 15 : 8;
        o.rounded = tier==2;
        o.roundDistance = tier==2 ? 24 : 18;
        o.frustumCulling = true;
        o.surfaceDetail = o.refraction = w.visualFilters = tier>0;
        w.smoothEdges = tier==2;
        o.renderScale = tier==0 ? .75f : 1;
        w.shadows = tier>0;
        o.softShadows = tier==2;
        o.shadowDistance = tier==2 ? 54 : 26;
        w.materialLights = tier==0 ? 4 : tier==1 ? 12 : 24;
        o.volumeSamples = 3 + 2*tier;
        o.dustLimit = tier==0 ? 32 : tier==1 ? 128 : 320;
        w.detailBudget = tier==0 ? 512 : tier==1 ? 2048 : 4096;
        w.animateFragments = true;
    }

    public void Draw(WorldController w)
    {
        var e=Event.current;
        if (e.type==EventType.KeyDown && e.keyCode==KeyCode.F4)
        {
            open=!open;
            e.Use();
        }
        if (!open) return;
        var o=w.graphics;
        int previous=GUI.depth;
        GUI.depth=-100;
        float width=Mathf.Min(Screen.width-16,448);
        Rect panel=new Rect((Screen.width-width)*.5f,12,width,Screen.height-24);
        GUI.DrawTexture(panel,Texture2D.blackTexture);
        GUILayout.BeginArea(panel,GUI.skin.box);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Графика и мир    F4");
        if (GUILayout.Button("Закрыть",GUILayout.Width(90))) open=false;
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Экономия")) Preset(w,0);
        if (GUILayout.Button("Баланс")) Preset(w,1);
        if (GUILayout.Button("Высокое")) Preset(w,2);
        GUILayout.EndHorizontal();
        scroll=GUILayout.BeginScrollView(scroll);
        o.counters=GUILayout.Toggle(o.counters,"Показатели кадра    ·    F10 — замер");
        GUILayout.Label("Камера · дистанция 0 включает зум колесом");
        w.lockCameraDist=Slider("Дистанция, клеток",w.lockCameraDist,0,Mathf.Max(w.lockCameraDist,Mathf.Max(w.maxCameraDist,1)));
        w.cameraPitch=Slider("Наклон, °",w.cameraPitch,15,90);
        if (w.WindowSize>0)
        {
            GUILayout.Label($"Открытый мир · сторона {w.WindowSize*VoxelWorld.ChunkSize*w.voxelSize:0.#} м");
            GUILayout.Label($"Радиус в колонках — окно {w.WindowSize/2}, обзор {w.ViewColumns}. В запасе {w.PreparedColumns} шт.");
            if (w.ViewColumns+w.viewReserve+1>w.WindowSize/2)
                GUILayout.Label("Увеличьте радиус окна в Inspector перед запуском.");
            w.viewReserve=Mathf.RoundToInt(Slider("Запас за кадром, кол.",w.viewReserve,0,4));
            w.windowMargin=Mathf.RoundToInt(Slider($"Задержка, кол. (сейчас {w.EffectiveMargin})",w.windowMargin,0,3));
            w.prefetchColumns=Mathf.RoundToInt(Slider("Предзагрузка, кол.",w.prefetchColumns,0,WorldWindow.MaxPrefetch));
            w.tileSide=Mathf.RoundToInt(Slider("Сторона квадрата, кол.",w.tileSide,1,WorldWindow.MaxSide));
            w.tilesPerBatch=Mathf.RoundToInt(Slider("Квадратов за задачу",w.tilesPerBatch,1,WorldWindow.MaxBatch));
            w.borderRing=Mathf.RoundToInt(Slider("Защитное кольцо, кол.",w.borderRing,1,w.WindowSize/2-1));
            o.prebuildChunks=Mathf.RoundToInt(Slider("Подготовка, чанков/кадр",o.prebuildChunks,0,32));
        }
        GUILayout.Label("Жидкости");
        w.skipDryLayers=GUILayout.Toggle(w.skipDryLayers,"Пропускать сухие слои и заполненные клетки");
        w.fastDiffusion=GUILayout.Toggle(w.fastDiffusion,"Ускорять смешивание двух жидкостей");
        w.adaptiveLiquid=GUILayout.Toggle(w.adaptiveLiquid,"Подбирать частоту по времени расчёта");
        if (w.adaptiveLiquid)
        {
            w.liquidShare=Slider("Доля времени на воду",w.liquidShare,.05f,1f);
            w.liquidRateMax=Slider("Максимум шагов/с",w.liquidRateMax,1,Mathf.Max(120,w.liquidRateMax));
            w.liquidRateMin=Slider("Минимум шагов/с",w.liquidRateMin,1,Mathf.Max(1,w.liquidRateMax));
            w.liquidSpeedComp=GUILayout.Toggle(w.liquidSpeedComp,"Компенсировать изменение частоты");
        }
        GUILayout.Label("Графика");
        o.renderScale=Slider("Масштаб рендера",o.renderScale,.5f,1.25f);
        o.frustumCulling=GUILayout.Toggle(o.frustumCulling,"Отсекать чанки вне камеры");
        o.rounded=GUILayout.Toggle(o.rounded,"Геометрическое скругление");
        if (o.rounded)
        {
            o.radius=Slider("Радиус в долях клетки",o.radius,.01f,.25f);
            o.roundDistance=Slider("Дальность скругления",o.roundDistance,2,80);
        }
        o.surfaceDetail=GUILayout.Toggle(o.surfaceDetail,"Рисунок поверхности");
        o.refraction=GUILayout.Toggle(o.refraction,"Преломление");
        o.volumeSamples=Mathf.RoundToInt(Slider("Шаги дыма и пара",o.volumeSamples,2,8));
        w.shadows=GUILayout.Toggle(w.shadows,"Тени");
        if (w.shadows)
        {
            o.softShadows=GUILayout.Toggle(o.softShadows,"Мягкие тени");
            o.chunkShadows=GUILayout.Toggle(o.chunkShadows,"Объединять тени блоков по чанкам");
            if (o.rounded) o.simpleRoundedShadows=GUILayout.Toggle(o.simpleRoundedShadows,"Упрощённые тени скруглённых кубов");
            o.shadowDistance=Slider("Дальность теней",o.shadowDistance,3,120);
        }
        w.materialLights=Mathf.RoundToInt(Slider("Локальные источники",w.materialLights,0,32));
        o.cellLight=GUILayout.Toggle(o.cellLight,"Свет по клеткам и затемнение пещер");
        if (o.cellLight)
        {
            o.lightSteps=Mathf.RoundToInt(Slider("Дальность в клетках",o.lightSteps,1,16));
            o.updatesPerSecond=Mathf.RoundToInt(Slider("Обновлений в секунду",o.updatesPerSecond,1,30));
            o.caveBrightness=Slider("Свет в пещерах",o.caveBrightness,0,1);
            o.bounce=Slider("Свет от материалов",o.bounce,0,3);
        }
        o.cycle=GUILayout.Toggle(o.cycle,"Смена суток");
        if (o.cycle)
        {
            o.freezeTime=GUILayout.Toggle(o.freezeTime,"Остановить часы");
            o.hour=Slider("Час",o.hour,0,24);
            o.daySeconds=Slider("Сутки в секундах",o.daySeconds,1,3600);
            o.azimuth=Slider("Азимут",o.azimuth,0,360);
            o.daylight=Slider("Сила солнца",o.daylight,0,3);
            o.moonlight=Slider("Сила луны",o.moonlight,0,1);
        }
        GUILayout.Label("Разрушения");
        o.cracks=Slider("Трещины",o.cracks,0,1);
        o.scorch=Slider("Обугливание",o.scorch,0,1);
        o.dustLimit=Mathf.RoundToInt(Slider("Лимит облаков пыли",o.dustLimit,0,500));
        o.dustDensity=Slider("Плотность пыли",o.dustDensity,0,1);
        o.dustSize=Slider("Размер облаков",o.dustSize,.3f,4);
        o.dustSeconds=Slider("Время жизни пыли",o.dustSeconds,.1f,4);
        w.animateFragments=GUILayout.Toggle(w.animateFragments,"Декоративные осколки");
        w.returnDebrisToWorld=GUILayout.Toggle(w.returnDebrisToWorld,"Возвращать обломки в мир");
        w.detailBudget=Mathf.RoundToInt(Slider("Лимит осколков",w.detailBudget,0,4096));
        w.visualFilters=GUILayout.Toggle(w.visualFilters,"Фильтры игры");
        if (w.visualFilters)
        {
            w.smoothEdges=GUILayout.Toggle(w.smoothEdges,"Сглаживание SMAA");
            w.hazeDensity=Slider("Туман",w.hazeDensity,0,.1f);
            w.bloomIntensity=Slider("Свечение",w.bloomIntensity,0,1);
            w.contrast=Slider("Контраст",w.contrast,-30,30);
            w.saturation=Slider("Насыщенность",w.saturation,-30,30);
            w.edgeShade=Slider("Затемнение краёв",w.edgeShade,0,.5f);
        }
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        GUI.depth=previous;
    }
}
