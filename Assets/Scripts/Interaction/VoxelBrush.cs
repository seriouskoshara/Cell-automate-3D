using UnityEngine;

public class VoxelBrush
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;

    public VoxelBrush(VoxelWorld world, CellOperations operations, MaterialRegistry registry)
    {
        w = world; ops = operations; reg = registry;
    }

    bool Heavy(byte id)
    {
        var k = reg.kind[id];
        return k == MatKind.Liquid || reg.Walkable(id);
    }

    // mat == 0: стереть; иначе поставить материал в свободную клетку у поверхности
    public void Paint(Camera cam, Vector2 mpos, byte mat, int radius, float voxelSize,int viewLimit=int.MaxValue)
    {
        if (mat < reg.n && reg.kind[mat] == MatKind.Cloth) return;
        Ray r = cam.ScreenPointToRay(mpos);
        int px = -1, py = -1, pz = -1;
        float stepLen = voxelSize * 0.5f;
        float maxT = 500f * voxelSize;
        for (float t = 0; t < maxT; t += stepLen)
        {
            Vector3 p = (r.origin + r.direction * t) / voxelSize;
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            if (y>=viewLimit || !w.In(x, y, z)) { px = -1; continue; }
            byte id = w.g[w.Idx(x, y, z)];
            if (w.PaneAt(w.Idx(x,y,z)) || id != 0 && id < reg.n && (Heavy(id) || (mat == 0 && reg.kind[id] == MatKind.Plant)))
            {
                int cx = x, cy = y, cz = z;
                if (mat != 0) { if (px < 0) return; cx = px; cy = py; cz = pz; }
                Apply(cx, cy, cz, mat, radius,viewLimit);
                return;
            }
            px = x; py = y; pz = z;
        }
    }

    void Apply(int cx, int cy, int cz, byte mat, int r,int viewLimit)
    {
        for (int y = -r; y <= r; y++)
            for (int z = -r; z <= r; z++)
                for (int x = -r; x <= r; x++)
                {
                    if (x * x + y * y + z * z > r * r) continue;
                    int nx = cx + x, ny = cy + y, nz = cz + z;
                    if (ny>=viewLimit || !w.In(nx, ny, nz)) continue;
                    int i = w.Idx(nx, ny, nz);
                    if (w.panes?.At(i) is WindowPanes.Pane pane)
                    {
                        if(mat==0) w.panes.Break(pane,null,default);
                        continue;
                    }
                    if (mat == 0)
                    {
                        if (ny > 0) ops.Clear(i);
                    }
                    else if (w.g[i] == 0 || (reg.kind[w.g[i]] == MatKind.Plant && mat != w.g[i]))
                    {
                        ops.Create(i, mat, reg.brushVolume[mat]);
                    }
                }

        // Стёрли часть мира: проверить опоры вокруг
        if (mat == 0) BodyManager.CheckSupport(cx, cy, cz, r, 0f, Vector3.zero);
    }
}
