using System;
using System.Text;
using System.Threading;
using UnityEngine;

internal static class WorldMapTests
{
    internal static void Run(StringBuilder log,TestFixture fix,MaterialLibrary library)
    {
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var view=new MapViewport(8192,8192) { panel=new Rect(12,40,1200,600) };
        Check(view.Visible()==new RectInt(0,0,8192,8192),"Границы обзорной карты");
        var point=new Vector2(3650,3800);
        view.Focus(point,8);
        var cursor=new Vector2(714,396);
        var before=view.WorldPoint(cursor);
        view.ZoomAt(cursor,1.5f);
        Check((view.WorldPoint(cursor)-before).magnitude<.01f,"Масштаб под курсором");
        Check(view.ScreenPoint(point+Vector2.up).y<view.ScreenPoint(point).y,"Ось Z");
        foreach (var corner in new[]{Vector2.zero,Vector2.one*8191,new Vector2(8191,0),new Vector2(0,8191)})
        {
            view.Focus(corner,64);
            Check(view.Visible().Contains(Vector2Int.RoundToInt(corner)),"Угол карты");
        }

        var terrain=new ColumnGenerator(777,256,new GenSettings
        {
            genHeight=128,baseHeight=30,amplitude=20,detail=2,scale=.001f,waterLevel=2
        },library);
        var landscape=new WorldMapSource(777,.25f,library,terrain);
        var sample=landscape.Raster(new RectInt(4096,4096,2048,2048),8,CancellationToken.None);
        Check(Array.Exists(sample,c=>!c.Equals(sample[0])),"Пропала высотная окраска рельефа");

        // Верхняя клетка выгруженного фиксированного чанка остаётся видимой.
        var e=fix.Make(48,32,32);
        var store=new ColumnStore(e.w);
        e.ops.Create(e.w.Idx(7,12,17),fix.idStone);
        e.ops.Create(e.w.Idx(7,19,17),fix.idWater);
        store.Unload(0,1);
        var fixedMap=new WorldMapSource(1,.25f,library,null,e.w,store);
        var pixels=fixedMap.Raster(fixedMap.loaded,1,CancellationToken.None);
        Check(pixels[17*48+7].Equals(MapColors.Tint(MapColors.Water,7)) && store.StoredCount==1,"Снимок выгруженной колонки");

        // Не перепутать слот 0 с началом окна. Перемещение карты не меняет сетку.
        using var catalog=new HouseCatalog(library,null);
        var village=new VillagePlan(catalog,library,fix.seed,true,55);
        var generator=new ColumnGenerator(fix.seed,256,new GenSettings(),library,village);
        e=fix.Make(64,256,64);
        e.w.SetWindow(253,253);
        var w=e.w;
        e.ops.Create(w.Idx(4096,12,4096),fix.idStone);
        var source=new WorldMapSource(fix.seed,.25f,library,generator,w);
        e.ops.Create(w.Idx(4096,25,4096),fix.idWater);
        var local=source.Raster(new RectInt(4096,4096,16,16),1,CancellationToken.None);
        Check(local[0].Equals(MapColors.Rock),"Снимок привязан к слоту вместо координат");
        var gate=village.impact+Vector3Int.right*(village.outerRadius-2);
        var remote=new RectInt(gate.x&~15,gate.z&~15,16,16);
        var detail=source.Raster(remote,1,CancellationToken.None);
        Check(detail[(gate.z&15)*16+(gate.x&15)].Equals(MapColors.Tint(MapColors.Wall,24)),"Удалённая стена");
        Check(village.Overview(gate.x,gate.z).Equals(MapColors.Wall),"Стена на плане");
        Check(w.MinX==253*16 && w.MinZ==253*16 && w.g[w.Idx(4096,25,4096)]==fix.idWater,"Просмотр изменил мир");
        log.AppendLine("PASS Карта мира, масштаб, края, снимок окна, выгруженные колонки и удалённые стены");
    }
}
