using System;
using System.Collections.Generic;
using UnityEngine;

// A cut is expressed in a part's rest coordinates, with its plane on the 1/16 grid.
// Applying it to a posed model preserves the part IDs, hence the skeleton and pose.
public sealed class ResidentSection
{
    public readonly int[] total=new int[256], retained=new int[256];
    public readonly List<BlockModel.Block> removed=new();
    readonly List<BlockModel.Block> kept=new();

    public void Cut(BlockModel model,int axis,int plane,bool reverse=false,int part=0)
    {
        if(!model || !model.residentGrid || (uint)axis>2)throw new ArgumentException("Сетка среза");
        model.anatomyShell=false;
        Array.Clear(total,0,total.Length);
        Array.Clear(retained,0,retained.Length);
        removed.Clear();
        kept.Clear();
        void Split(BlockModel.Block b,int d)
        {
            int from=Mathf.RoundToInt(b.min[axis]*16);
            if((part==0 || b.partId==part) && from<plane && from+d>plane)
            {
                int h=d/2;
                b.divisions*=2;
                for(int i=0;i<8;i++)
                {
                    var small=b;
                    small.min+=new Vector3(i&1,(i>>1)&1,(i>>2)&1)*(h/16f);
                    Split(small,h);
                }
                return;
            }
            int volume=d*d*d;
            total[b.materialId]+=volume;
            if((part==0 || b.partId==part) && (from>=plane)!=reverse)removed.Add(b);
            else {kept.Add(b);retained[b.materialId]+=volume;}
        }
        foreach(var b in model.blocks)
        {
            if(b.IsWedge || b.divisions is not (1 or 2 or 4 or 8 or 16) || (uint)b.materialId>=256)
                throw new ArgumentException("Срез поддерживает кубы жителя на сетке 1/16");
            Split(b,16/b.divisions);
        }
        model.blocks.Clear();
        model.blocks.AddRange(kept);
    }
}
