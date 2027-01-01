using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Вокруг плотной сетки готовим квадраты по мировым координатам. Фоновая задача
// владеет только своим пакетом. Замена слотов физики всегда атомарна между тиками.
internal sealed class WorldWindow : IDisposable
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly FreeParticles particles;
    readonly ColumnArchive archive;
    readonly List<WorldColumn> incoming = new List<WorldColumn>();
    readonly List<WorldColumn> outgoing = new List<WorldColumn>();
    readonly Stack<WorldColumn> pool = new Stack<WorldColumn>();
    readonly Dictionary<(int x,int z), WorldColumn> ready = new();
    readonly List<(int x,int z)> readColumns = new();
    readonly List<WorldColumn> reading = new();
    readonly List<(int x,int z)> expired = new();
    readonly List<(int priority,int x,int z)> tiles = new();
    Task io;
    int targetX, targetZ, sourceVersion;
    bool keepOutgoing;
    int reserveColumns;
    readonly Action<int> capture, install;
    readonly ParallelOptions copies = new ParallelOptions();
    internal const int MaxSide=4, MaxPrefetch=4, MaxBatch=16;
    int settledDepth = -1, settledSide;
    int x0,z0,x1,z1,side;
    internal int Prefetch, TileSide = 2, TilesPerBatch = 4;
    internal int Prepared => ready.Count;
    internal bool PreparedAt(int x,int z) => ready.ContainsKey((x,z));
    internal MaterialRegistry Lifetimes;
    internal DistantCover Cover;
    internal int Allocated { get; private set; }
    internal int Shifts { get; private set; }
    internal int Discarded { get; private set; }
    internal int LastInstalled { get; private set; }
    internal Exception Error { get; private set; }
    internal bool Busy => io != null;
    internal int X => w.MinX >> VoxelWorld.ChunkBits;
    internal int Z => w.MinZ >> VoxelWorld.ChunkBits;

    internal WorldWindow(VoxelWorld w, CellOperations ops, FreeParticles particles, ColumnArchive archive)
    {
        this.w=w;
        this.ops=ops;
        this.particles=particles;
        this.archive=archive;
        capture=CaptureSlot;
        install=InstallSlot;
    }

    WorldColumn Take()
    {
        if (pool.Count>0) return pool.Pop();
        Allocated++;
        return new WorldColumn(w.ncy);
    }

    void Release(List<WorldColumn> columns)
    {
        foreach (var column in columns)
        {
            column.Reset(0,0);
            pool.Push(column);
        }
        columns.Clear();
    }

    internal void Start(int x,int z)
    {
        w.SetWindow(x,z);
        sourceVersion=w.WindowVersion;
        var column=Take();
        for (int cz=z; cz<z+w.ncz; cz++)
        for (int cx=x; cx<x+w.ncx; cx++)
        {
            column.Reset(cx,cz);
            archive.Load(column);
            column.Install(w,ops,particles);
        }
        pool.Push(column);
    }

    void ReadTiles()
    {
        // Пока идёт чтение, Follow и Flush не используют пул до FinishIO.
        // Первое заполнение резерва выделяет около 12 МБ в SampleScene за один пакет.
        // При повторе после ошибки сохраняем уже выделенные снимки.
        for (int i=0;i<readColumns.Count;i++)
        {
            if (i==reading.Count) reading.Add(Take());
            var column=reading[i];
            var (x,z)=readColumns[i];
            column.Reset(x,z);
            archive.Load(column);
        }
        // Буферы выходящей полосы нужны при публикации. Выделяем их
        // во время фонового чтения, пока пул принадлежит только этой задаче.
        while (pool.Count<reserveColumns)
        {
            pool.Push(new WorldColumn(w.ncy));
            Allocated++;
        }
    }

    void SaveChanges()
    {
        foreach (var column in outgoing)
        {
            archive.Save(column);
            // Возвращаем снимок в запас для разворота без чтения с диска.
            if (keepOutgoing) column.IndexMaterials();
        }
    }

    // При сбое сохраняем снимки для повтора. Пока запись не завершена,
    // нельзя прочитать старое состояние той же колонки при развороте.
    bool FinishIO(bool wait)
    {
        if (io==null) return Error==null;
        if (!wait && !io.IsCompleted) return false;
        try
        {
            io.GetAwaiter().GetResult();
            if (sourceVersion==w.WindowVersion)
            {
                foreach (var c in reading) ready.Add((c.x,c.z),c);
                reading.Clear();
                if (keepOutgoing)
                {
                    foreach (var c in outgoing) ready.Add((c.x,c.z),c);
                    outgoing.Clear();
                }
            }
            Release(reading);
            Release(outgoing);
        }
        catch (Exception ex) { Error=ex; }
        io=null;
        return Error==null;
    }

    internal void Retry()
    {
        if (Error==null) return;
        Error=null;
        io = outgoing.Count>0 ? Task.Run(SaveChanges) : Task.Run(ReadTiles);
    }

    static bool Inside(int x,int z,int left,int front,int width,int depth) =>
        (uint)(x-left)<width && (uint)(z-front)<depth;

    void Trim()
    {
        expired.Clear();
        foreach (var key in ready.Keys)
            if (!Inside(key.x,key.z,x0,z0,x1-x0,z1-z0) &&
                !Inside(key.x,key.z,targetX,targetZ,w.ncx,w.ncz))
                expired.Add(key);
        if (expired.Count>0) Discarded++;
        foreach (var key in expired)
        {
            var c=ready[key];
            ready.Remove(key);
            c.Reset(0,0);
            pool.Push(c);
        }
    }

    // Плитки привязаны к карте. На краях карты и на пересечениях читаем
    // только недостающие колонки. Сначала закрываем следующий шаг, затем запас.
    void Prepare(int fx,int fz,int depth)
    {
        bool Missing(int x,int z) => !Inside(x,z,X,Z,w.ncx,w.ncz) &&
            (depth>0 || Inside(x,z,targetX,targetZ,w.ncx,w.ncz)) && !PreparedAt(x,z);

        tiles.Clear();
        for (int tz=z0/side*side;tz<z1;tz+=side)
        for (int tx=x0/side*side;tx<x1;tx+=side)
        {
            if (tx>=X && tz>=Z && tx+side<=X+w.ncx && tz+side<=Z+w.ncz) continue;
            bool needed=false, urgent=false;
            for (int z=Math.Max(tz,z0);z<Math.Min(tz+side,z1);z++)
            for (int x=Math.Max(tx,x0);x<Math.Min(tx+side,x1);x++)
            {
                if (!Missing(x,z)) continue;
                needed=true;
                urgent |= Inside(x,z,targetX,targetZ,w.ncx,w.ncz);
            }
            if (!needed) continue;
            int dx=2*tx+side-2*fx, dz=2*tz+side-2*fz;
            int distance=dx*dx+dz*dz;
            tiles.Add((urgent ? distance-int.MaxValue : distance,tx,tz));
        }
        if (tiles.Count==0) { settledDepth=depth; return; }
        tiles.Sort();
        int count=Math.Min(tiles.Count,Math.Clamp(TilesPerBatch,1,MaxBatch));
        readColumns.Clear();
        for (int i=0;i<count;i++)
        {
            var (_,tx,tz)=tiles[i];
            for (int z=Math.Max(tz,z0);z<Math.Min(tz+side,z1);z++)
            for (int x=Math.Max(tx,x0);x<Math.Min(tx+side,x1);x++)
            {
                if (Missing(x,z)) readColumns.Add((x,z));
            }
        }
        sourceVersion=w.WindowVersion;
        reserveColumns=depth>0 ? Math.Max(w.ncx,w.ncz) : 0;
        io=Task.Run(ReadTiles);
    }

    internal bool Follow(int fx,int fz,int ring,bool canCommit=true,int margin=0)
    {
        LastInstalled=0;
        if (!FinishIO(false)) return false;
        if (sourceVersion!=w.WindowVersion)
        {
            ClearPrepared();
            sourceVersion=w.WindowVersion;
        }
        int cx=fx>>VoxelWorld.ChunkBits, cz=fz>>VoxelWorld.ChunkBits;
        int goalX=Math.Clamp(cx-w.ncx/2,0,VoxelWorld.MapColumns-w.ncx);
        int goalZ=Math.Clamp(cz-w.ncz/2,0,VoxelWorld.MapColumns-w.ncz);
        margin=Math.Clamp(margin,0,Math.Max(0,Math.Min(w.ncx,w.ncz)/2-ring-2));
        if (Math.Abs(goalX-X)<=margin && goalX!=0 && goalX!=VoxelWorld.MapColumns-w.ncx) goalX=X;
        if (Math.Abs(goalZ-Z)<=margin && goalZ!=0 && goalZ!=VoxelWorld.MapColumns-w.ncz) goalZ=Z;
        targetX=X+Math.Sign(goalX-X);
        targetZ=Z+Math.Sign(goalZ-Z);
        int depth=Math.Clamp(Prefetch,0,MaxPrefetch);
        bool moving=targetX!=X || targetZ!=Z;
        side=Math.Clamp(TileSide,1,MaxSide);
        if (!moving && settledDepth==depth && settledSide==side) return false;
        settledDepth=-1;
        settledSide=side;
        // Выход за границу плитки добавляет целый квадрат, а не ещё один узкий ряд.
        int Lower(int start) => depth==0 ? start : Math.Max(0,start-depth)/side*side;
        int Upper(int end) => depth==0 ? end : Math.Min(VoxelWorld.MapColumns,(end+depth+side-1)/side*side);
        x0=Lower(X); z0=Lower(Z);
        x1=Upper(X+w.ncx); z1=Upper(Z+w.ncz);
        Trim();
        x0=Math.Min(x0,targetX); z0=Math.Min(z0,targetZ);
        x1=Math.Max(x1,targetX+w.ncx); z1=Math.Max(z1,targetZ+w.ncz);
        if (moving && canCommit)
        {
            incoming.Clear();
            bool complete=true;
            for (int z=targetZ;z<targetZ+w.ncz;z++)
            for (int x=targetX;x<targetX+w.ncx;x++)
            {
                if (Inside(x,z,X,Z,w.ncx,w.ncz)) continue;
                if (ready.TryGetValue((x,z),out var column)) incoming.Add(column);
                else complete=false;
            }
            if (complete)
            {
                foreach (var c in incoming) ready.Remove((c.x,c.z));
                Commit(ring);
                return true;
            }
            incoming.Clear();
        }
        Prepare(cx,cz,depth);
        return false;
    }

    // Снимки и слоты однозначно соответствуют друг другу даже на диагонали.
    void CaptureSlot(int i)
    {
        var column=incoming[i];
        int x=column.x, z=column.z;
        if (x<X) x+=w.ncx;
        if (x>=X+w.ncx) x-=w.ncx;
        if (z<Z) z+=w.ncz;
        if (z>=Z+w.ncz) z-=w.ncz;
        outgoing[i].Capture(w,particles,x,z);
        Cover?.Capture(i,outgoing[i]);
    }

    void InstallSlot(int i) => incoming[i].Install(w,ops,particles);

    void Commit(int ring)
    {
        // Перенос между тиками. Таблицу соседей меняем только после
        // завершения всех снимков. Пул и списки меняет главный поток.
        int count=incoming.Count;
        for (int i=0;i<count;i++) outgoing.Add(Take());
        Cover?.Begin(count,w.ncy);
        copies.MaxDegreeOfParallelism=Math.Min(4,SimulationManager.ThreadCount());
        bool parallel=SimulationManager.ParallelEnabled && copies.MaxDegreeOfParallelism>1 && count>=6;
        if (parallel) Parallel.For(0,count,copies,capture);
        else for (int i=0;i<count;i++) CaptureSlot(i);
        Cover?.Publish(outgoing,incoming);

        int dx=targetX-X, dz=targetZ-Z;
        w.SetWindow(targetX,targetZ);
        // Эрозия и следы оружия при выгрузке удаляют записи из общих словарей.
        if (parallel && !w.current.HasDamage && ops.weaponResidue==null) Parallel.For(0,count,copies,install);
        else for (int i=0;i<count;i++) InstallSlot(i);
        if (Lifetimes!=null)
        {
            w.materials.Prepare(Lifetimes);
            foreach (var column in incoming) ResumeLifetimes(column);
        }
        // Новая и противоположная границы получили новых соседей, включая диагонали.
        for (int z=0;z<w.ncz;z++)
        for (int x=0;x<w.ncx;x++)
        {
            // Install уже разбудил новые колонки. В пересечении меняются
            // только прежняя ближняя и новая дальняя грани и оттаявшее кольцо.
            bool seam = (dx>0 && (x==0 || x==w.ncx-2)) || (dx<0 && (x==1 || x==w.ncx-1)) ||
                        (dz>0 && (z==0 || z==w.ncz-2)) || (dz<0 && (z==1 || z==w.ncz-1));
            bool thaw = (dx>0 && x==w.ncx-1-ring) || (dx<0 && x==ring) ||
                        (dz>0 && z==w.ncz-1-ring) || (dz<0 && z==ring);
            if (!seam && !thaw) continue;
            for (int y=0;y<w.ncy;y++)
            {
                int ch=w.Slot(X+x,y,Z+z);
                // Оттаивание само по себе не меняет ни клетки, ни видимые грани.
                if (w.materials.Flags(ch)!=0) w.WakeSeam(ch,redraw:seam);
            }
        }
        LastInstalled=incoming.Count;
        Release(incoming);
        Shifts++;
        sourceVersion=w.WindowVersion;
        keepOutgoing=Prefetch>0;
        io=Task.Run(SaveChanges);
    }

    // Геометрическое распределение времени до распада вместо обхода каждого пропущенного тика.
    // Учитываем догорание уже зажжённых блоков. Контакты и выбросы пламени
    // требуют загруженных соседей, задним числом их не воспроизводим.
    void ResumeLifetimes(WorldColumn column)
    {
        if (column.savedTick<0 || column.savedTick>=w.SimulationTicks) return;
        var reg=Lifetimes;
        for (int y=0;y<w.ncy;y++)
        {
            int ch=w.Slot(column.x,y,column.z);
            if ((w.materials.Flags(ch) & (ChunkFlags.Gas|ChunkFlags.Effect|ChunkFlags.TickRule))==0) continue;
            int first=w.ChunkBase(ch);
            for (int i=first;i<first+VoxelWorld.ChunkVolume;i++)
            {
                byte m=w.g[i];
                if (m==0 || m>=reg.n || w.IsMixed(i)) continue;
                long left=w.SimulationTicks-column.savedTick;
                var timer=reg.tickRules[m];
                if (timer?.pulse!=null)
                {
                    if (left>=w.state[i]) ops.TransformExact(i,timer.residue,ch,w.mass[i]);
                    else w.state[i]-=(byte)left;
                    w.newState[i]=w.state[i];
                    continue;
                }
                if (reg.lifeCh[m]<=0) continue;
                // Ограничиваем цепочку числом материалов на случай циклических карточек.
                for (int k=0;k<reg.n && left>0 && m!=0 && m<reg.n;k++)
                {
                    if (reg.kind[m]!=MatKind.Gas && reg.kind[m]!=MatKind.Effect) break;
                    float p=reg.lifeCh[m];
                    if (!(p>0) || reg.decay[m]==m) break;
                    uint hash=CellRules.RuleBook.Hash((uint)(column.x+column.z*VoxelWorld.MapColumns),
                        (int)column.savedTick,i-first+y*VoxelWorld.ChunkVolume,k);
                    double u=(hash+.5)/4294967296.0;
                    double delay=p>=1 ? 1 : 1+Math.Floor(Math.Log(u)/Math.Log(1.0-p));
                    if (delay>left) break;
                    left-=(long)delay;
                    m=reg.decay[m];
                    ops.Transform(i,m);
                }
            }
        }
    }

    void ClearPrepared()
    {
        foreach (var c in ready.Values)
        {
            c.Reset(0,0);
            pool.Push(c);
        }
        ready.Clear();
        settledDepth=-1;
    }

    internal void Flush(bool includeLoaded)
    {
        if (!FinishIO(true)) throw new System.IO.IOException("Запись или чтение колонки не завершены", Error);
        ClearPrepared();
        if (!includeLoaded) return;
        var column=Take();
        for (int z=Z;z<Z+w.ncz;z++)
        for (int x=X;x<X+w.ncx;x++)
        {
            column.Capture(w,particles,x,z);
            archive.Save(column);
        }
        pool.Push(column);
    }

    public void Dispose() => Flush(false);
}
