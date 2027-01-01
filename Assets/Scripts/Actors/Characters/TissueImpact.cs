using System;
using UnityEngine;

internal sealed partial class TissueBody
{
    // Координаты пятна — вдоль инструмента и поперёк него, в шагах
    // анатомии. Для повёрнутых суставов и разных масштабов осей общее
    // начало и направление остаются в пространстве самого удара.
    void BreakLayers(ActorHit hit,float energy,Grid first,Vector3Int at)
    {
        var joint=actor.Surfaces[first.id].transform;
        var center=joint.TransformPoint(((Vector3)at+Vector3.one*.5f)/16);
        bool blast=hit.type==DamageType.Blast;
        var direction=hit.WoundAxis;
        bool directed=direction.sqrMagnitude>.0001f;
        if(!directed)direction=(joint.TransformPoint(first.bounds.center)-center).normalized;
        if(direction==default)direction=joint.forward;
        var turn=Quaternion.Inverse(Quaternion.LookRotation(direction,
            Mathf.Abs(direction.y)>.99f?Vector3.forward:Vector3.up));
        float r=Mathf.Min(160,Mathf.Sqrt(energy)*(blast || energy>=120?1.8f:1.4f));
        var radii=hit.contact switch
        {
            ActorHit.Contact.Thrust=>new Vector3(.35f,.48f,2.4f),
            ActorHit.Contact.Chop=>new Vector3(.34f,2.2f,1.4f),
            ActorHit.Contact.Sweep=>new Vector3(2.6f,.28f,.9f),
            ActorHit.Contact.Blunt=>new Vector3(1.25f,.76f,.53f),
            _=>blast ? Vector3.one : new Vector3(1,.83f,1.1f)
        }*r;
        float reach=Mathf.Max(radii.x,Mathf.Max(radii.y,radii.z));
        var inv=new Vector3(1/radii.x,1/radii.y,1/radii.z);
        // До первого удаления отмечаем твёрдые преграды перед взрывом.
        // Одна карта на все суставы, в том числе прикрывающую грудь руку.
        const int size=32;
        Span<float> cover=stackalloc float[size*size];
        bool shield=blast && directed;
        if(shield)cover.Fill(float.PositiveInfinity);
        for(int pass=shield?0:1;pass<2;pass++)
        foreach(var pair in actor.Surfaces)
        {
            if(!parts.TryGetValue(pair.Key,out var g) || !g.Available || !pair.Value)continue;
            var t=pair.Value.transform;
            var c=t.InverseTransformPoint(center)*16-Vector3.one*.5f;
            var m=t.localToWorldMatrix;
            var dx=turn*m.MultiplyVector(Vector3.right)/actor.ModelUnit;
            var dy=turn*m.MultiplyVector(Vector3.up)/actor.ModelUnit;
            var dz=turn*m.MultiplyVector(Vector3.forward)/actor.ModelUnit;
            float scale=Mathf.Min(dx.sqrMagnitude,Mathf.Min(dy.sqrMagnitude,dz.sqrMagnitude));
            if(scale<.000001f)continue;
            float limit=reach*reach/scale;
            if(g.bounds.SqrDistance((c+Vector3.one*.5f)/16)*256>limit)continue;
            for(int i=0;i<g.pages.Length;i++)
            {
                var page=g.pages[i];
                if(page==null)continue;
                var min=g.Origin(i);
                var nearest=Vector3.Max(Vector3.zero,Vector3.Max(min-c,c-min-Vector3.one*7));
                if(nearest.sqrMagnitude>limit)continue;
                for(int j=0;j<512;j++)
                {
                    int material=page[j];
                    if(material==0)continue;
                    float resistance=Cost(material);
                    if(pass==0 && resistance<=1)continue;
                    var p=min+Grid.Position(j);
                    var d=p-c;
                    var q=Vector3.Scale(dx*d.x+dy*d.y+dz*d.z,inv);
                    float depth=q.z;
                    if(directed && depth<0)q.z*=blast?1.7f:3;
                    float distance=q.sqrMagnitude;
                    if(distance>1)continue;
                    float load=1;
                    if(shield)
                    {
                        int u=Mathf.Clamp((int)((q.x+1)*(size/2)),0,size-1);
                        int v=Mathf.Clamp((int)((q.y+1)*(size/2)),0,size-1);
                        ref float front=ref cover[v*size+u];
                        if(pass==0){front=Mathf.Min(front,depth);continue;}
                        if(depth>front+inv.z*1.5f)load=.48f;
                    }
                    // Соседние волокна и сколы отрываются небольшими группами.
                    // При любом порядке обхода страницы результат одинаков.
                    bool cloth=human && ResidentModel.Garment(material);
                    var group=cloth?new Vector3Int(p.x>>2,p.y>>1,p.z>>2):
                        new Vector3Int(p.x>>1,p.y>>1,p.z>>1);
                    float edge=(Fracture(g.id,group)&255)*(1f/255);
                    load*=Mathf.Lerp(cloth?.82f:.68f,1,edge);
                    if(distance*(.68f+.32f*resistance)>load)continue;
                    if(Remove(g,p,true))Pending=true;
                }
            }
        }
    }
}
