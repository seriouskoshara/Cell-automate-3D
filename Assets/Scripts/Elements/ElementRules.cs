using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CellGame.Elements
{
    // Правила ElementSet: время жизни, поддержка, контакты, урон, разрушение, задержки.
    public class ElementRules
    {
        const int L_SUB = ElementWorld.L_SUB, L_SURF = ElementWorld.L_SURF, L_LIQ = ElementWorld.L_LIQ;
        const int L_GAS = ElementWorld.L_GAS, L_EFF = ElementWorld.L_EFF, LAYERS = ElementWorld.LAYERS;
        const int FP = ElementWorld.FP;
        const int MaxDepth = 4;

        struct Delayed
        {
            public int due, ruleIdx, ci, la, cj, lb;
            public ushort idA, idB;
            public long key;
        }

        readonly ElementSim sim;
        ElementWorld W { get { return sim.W; } }

        List<ElementRule>[] periodicBy, contactBy, onSubBy, destroyedBy, damageBy;
        readonly Dictionary<ElementRule, int> ruleIndex = new Dictionary<ElementRule, int>();
        List<ElementRule> ruleList = new List<ElementRule>();

        readonly List<Delayed> delayed = new List<Delayed>();
        readonly HashSet<long> pending = new HashSet<long>();
        readonly List<int> deferredDestroy = new List<int>();
        int depth;

        public int DelayedCount { get { return delayed.Count; } }

        public ElementRules(ElementSim sim) { this.sim = sim; }

        public void Bake()
        {
            int N = W.N;
            periodicBy = new List<ElementRule>[N];
            contactBy = new List<ElementRule>[N];
            onSubBy = new List<ElementRule>[N];
            destroyedBy = new List<ElementRule>[N];
            damageBy = new List<ElementRule>[N];
            ruleIndex.Clear();
            ruleList = sim.set.rules.ToList();
            for (int k = 0; k < ruleList.Count; k++) ruleIndex[ruleList[k]] = k;

            foreach (var r in ruleList.OrderByDescending(x => x.priority))
            {
                if (r.aId <= 0 || r.aId >= N) continue;
                List<ElementRule>[] target = null;
                switch (r.evt)
                {
                    case RuleEvent.Periodic: target = periodicBy; break;
                    case RuleEvent.Contact: target = contactBy; break;
                    case RuleEvent.OnSubstrate: target = onSubBy; break;
                    case RuleEvent.Destroyed: target = destroyedBy; break;
                    case RuleEvent.Damage: target = damageBy; break;
                }
                if (target == null) continue;
                if (target[r.aId] == null) target[r.aId] = new List<ElementRule>();
                target[r.aId].Add(r);
            }
            Clear();
        }

        public void Clear()
        {
            delayed.Clear();
            pending.Clear();
            deferredDestroy.Clear();
            depth = 0;
        }

        // Обход чередует направление по чётности тика, чтобы не было перекоса в одну сторону.
        // Обход идёт только по активной области мира (по умолчанию это вся карта).
        int Order(int k, int cnt) { return W.ActiveCell((W.tick & 1) == 0 ? k : cnt - 1 - k); }

        public void StepCells()
        {
            int cnt = W.ActiveCount;
            for (int k = 0; k < cnt; k++) StepCell(Order(k, cnt));
        }

        void StepCell(int i)
        {
            for (int l = L_SURF; l <= L_EFF; l++)
            {
                ushort id = W.M[l][i];
                if (id == 0) continue;
                var d = W.Def(id);
                if (d == null) { W.Clear(i, l); continue; }

                if (d.lifetimeTicks > 0)
                {
                    int born = W.Birth[l][i];
                    float h = ElementWorld.Hash01(i, born, id + 97);
                    float life = d.lifetimeTicks * (1f + d.lifetimeJitter * (h * 2f - 1f));
                    if (W.tick - born >= life)
                    {
                        int lres = d.lifetimeResultId;
                        W.Clear(i, l);
                        if (lres > 0) W.Place(i, lres);
                        continue;
                    }
                }

                float rate; int res;
                var b = W.SupInfo(i, l, id, out rate, out res);
                if (b == SupportBehavior.Forbidden || b == SupportBehavior.Vanishes) { W.Clear(i, l); continue; }
                if (b == SupportBehavior.Absorbs || b == SupportBehavior.Sinks)
                {
                    if (W.R(i, 1 + l) < rate)
                    {
                        if (l == L_LIQ || l == L_GAS)
                        {
                            int dec = FP + W.A[l][i] / 8;
                            int left = W.A[l][i] - dec;
                            W.A[l][i] = (ushort)Mathf.Max(0, left);
                            if (W.A[l][i] == 0) W.Clear(i, l);
                        }
                        else W.Clear(i, l);
                    }
                    continue;
                }
                if (b == SupportBehavior.Converts && W.R(i, 10 + l) < rate)
                {
                    W.Clear(i, l);
                    if (res > 0) W.Place(i, res);
                }
            }
        }

        public void StepRules()
        {
            int cnt = W.ActiveCount;
            for (int k = 0; k < cnt; k++) StepRulesAt(Order(k, cnt));
        }

        void StepRulesAt(int i)
        {
            for (int layer = L_SURF; layer <= L_EFF; layer++)
            {
                ushort id = W.M[layer][i];
                if (id == 0 || id >= W.N) continue;
                // Материя, появившаяся в этом тике, начинает действовать со следующего.
                if (W.Birth[layer][i] == W.tick && layer != L_LIQ && layer != L_GAS) continue;

                var pl = periodicBy[id];
                if (pl != null)
                {
                    for (int k = 0; k < pl.Count; k++)
                    {
                        if (W.M[layer][i] != id) break;
                        var r = pl[k];
                        if (r.chance < 1f && W.R(i, 20 + k * 2 + layer) >= r.chance) continue;
                        if (Fire(r, i, layer, -1, 0) && r.stopAfter) break;
                    }
                }

                var sl = onSubBy[id];
                if (sl != null)
                {
                    for (int k = 0; k < sl.Count; k++)
                    {
                        if (W.M[layer][i] != id) break;
                        var r = sl[k];
                        int lb = -1;
                        for (int l = layer - 1; l >= L_SUB; l--)
                        {
                            ushort v = W.M[l][i];
                            if (v == 0) continue;
                            if (r.bId < 0 || v == r.bId) { lb = l; break; }
                        }
                        if (lb < 0) continue;
                        if (r.chance < 1f && W.R(i, 400 + k * 2 + layer) >= r.chance) continue;
                        if (Fire(r, i, layer, i, lb) && r.stopAfter) break;
                    }
                }

                var cl = contactBy[id];
                if (cl != null)
                {
                    for (int k = 0; k < cl.Count; k++)
                    {
                        if (W.M[layer][i] != id) break;
                        var r = cl[k];
                        int mode = RuleMode(r);
                        int j, lb;
                        if (!FindPartner(i, layer, r.bId, mode, out j, out lb)) continue;
                        if (r.chance < 1f && W.R(i, 200 + k * 2 + layer) >= r.chance) continue;
                        if (Fire(r, i, layer, j, lb) && r.stopAfter) break;
                    }
                }
            }
        }

        // Срабатывание правила: сразу или через задержку.
        bool Fire(ElementRule r, int ci, int la, int cj, int lb)
        {
            if (r.delayTicks <= 0) { Apply(r, ci, la, cj, lb); return true; }
            int idx;
            if (!ruleIndex.TryGetValue(r, out idx)) return false;
            long key = ((long)idx << 36) | ((long)ci * LAYERS + la);
            if (!pending.Add(key)) return true;
            delayed.Add(new Delayed
            {
                due = W.tick + r.delayTicks,
                ruleIdx = idx,
                ci = ci, la = la, cj = cj, lb = lb,
                idA = W.M[la][ci],
                idB = cj >= 0 ? W.M[lb][cj] : (ushort)0,
                key = key
            });
            return true;
        }

        public void StepDelayed()
        {
            if (deferredDestroy.Count > 0)
            {
                var list = deferredDestroy.ToArray();
                deferredDestroy.Clear();
                foreach (int i in list)
                {
                    var d = W.Def(W.M[L_SURF][i]);
                    if (d != null && d.hp > 0 && W.A[L_SURF][i] >= d.hp) Destroy(i);
                }
            }

            int count = delayed.Count;
            int write = 0;
            var due = new List<Delayed>();
            for (int k = 0; k < count; k++)
            {
                var e = delayed[k];
                if (e.due <= W.tick) due.Add(e);
                else delayed[write++] = e;
            }
            for (int k = count; k < delayed.Count; k++) delayed[write++] = delayed[k];
            delayed.RemoveRange(write, delayed.Count - write);

            foreach (var e in due)
            {
                pending.Remove(e.key);
                var r = ruleList[e.ruleIdx];
                if (r.evt != RuleEvent.Destroyed)
                {
                    // Участник удалён или заменён: правило не применяется.
                    if (W.M[e.la][e.ci] != e.idA) continue;
                    if (e.cj >= 0 && W.M[e.lb][e.cj] != e.idB) continue;
                }
                Apply(r, e.ci, e.la, e.cj, e.lb);
            }
        }

        public void Apply(ElementRule rule, int ci, int la, int cj, int lb)
        {
            ushort idA = W.M[la][ci];
            foreach (var a in rule.actions)
            {
                switch (a.type)
                {
                    case ActionType.RemoveSelf: W.Clear(ci, la); break;
                    case ActionType.RemoveOther: if (cj >= 0) W.Clear(cj, lb); break;
                    case ActionType.ReplaceSelf: W.ReplaceCell(ci, la, a.materialId); break;
                    case ActionType.ReplaceOther: if (cj >= 0) W.ReplaceCell(cj, lb, a.materialId); break;
                    case ActionType.ChangeAmountSelf: ChangeAmt(ci, la, a.amount); break;
                    case ActionType.ChangeAmountOther: if (cj >= 0) ChangeAmt(cj, lb, a.amount); break;
                    case ActionType.SpawnByproduct: W.Spawn(ci, a.materialId); break;
                    case ActionType.Explode:
                        sim.Blast.Queue(ci, Mathf.Max(1, a.amount), a.power, a.materialId);
                        break;
                    case ActionType.IgniteOther:
                        if (cj >= 0 && cj != ci && idA != 0) W.Place(cj, idA);
                        break;
                    case ActionType.BurnOther:
                        if (cj >= 0 && lb >= L_SURF && W.M[lb][cj] != 0)
                        {
                            var bd = W.Def(W.M[lb][cj]);
                            if (bd != null && bd.flammable)
                            {
                                int res = bd.burnResultId;
                                W.Clear(cj, lb);
                                if (res > 0) W.Place(cj, res);
                            }
                        }
                        break;
                }
            }
        }

        // Изменение количества. Для поверхности это накопленный урон (HP),
        // для жидкости и газа это объём в целых единицах.
        public void ChangeAmt(int i, int l, int dlt)
        {
            if (l < L_SURF || l > L_GAS || W.M[l][i] == 0) return;
            var d = W.Def(W.M[l][i]);
            if (d == null) { W.Clear(i, l); return; }
            if (l >= L_LIQ) dlt *= FP;
            int v = Mathf.Clamp(W.A[l][i] + dlt, 0, ElementWorld.MaxAmt);
            W.A[l][i] = (ushort)v;
            if (l >= L_LIQ) { if (v == 0) W.Clear(i, l); }
            else if (d.hp > 0 && v >= d.hp) Destroy(i);
        }

        // Единая точка урона для удара, взрыва и столкновения частиц.
        public void Damage(int i, int amount)
        {
            if (amount <= 0) return;
            ushort id = W.M[L_SURF][i];
            if (id == 0 || id >= W.N) return;
            var d = W.Def(id);
            if (d == null || d.hp <= 0) return;
            var dl = damageBy[id];
            if (dl != null)
                for (int k = 0; k < dl.Count; k++)
                {
                    if (W.M[L_SURF][i] != id) break;
                    var r = dl[k];
                    if (r.chance < 1f && W.R(i, 90 + k) >= r.chance) continue;
                    if (Fire(r, i, L_SURF, -1, 0) && r.stopAfter) break;
                }
            if (W.M[L_SURF][i] == id) ChangeAmt(i, L_SURF, amount);
        }

        public void Destroy(int i)
        {
            ushort id = W.M[L_SURF][i];
            if (id == 0) return;
            if (depth >= MaxDepth)
            {
                // Слишком длинная цепочка: доделаем в следующем тике, вещество не теряем.
                if (!deferredDestroy.Contains(i)) deferredDestroy.Add(i);
                return;
            }
            depth++;
            var lst = id < W.N ? destroyedBy[id] : null;
            if (lst != null)
            {
                for (int k = 0; k < lst.Count; k++)
                {
                    var r = lst[k];
                    if (W.M[L_SURF][i] != id) break;
                    if (r.chance < 1f && W.R(i, 50 + k) >= r.chance) continue;
                    if (Fire(r, i, L_SURF, -1, 0) && r.stopAfter) break;
                }
            }
            if (W.M[L_SURF][i] == id) W.Clear(i, L_SURF);
            depth--;
        }

        int RuleMode(ElementRule r)
        {
            int mode = 0;
            foreach (var a in r.actions)
            {
                if (a.type == ActionType.IgniteOther) return 1;
                if (a.type == ActionType.BurnOther) mode = 2;
            }
            return mode;
        }

        bool FindPartner(int i, int la, int bId, int mode, out int j, out int lb)
        {
            if (mode != 1)
            {
                int from = mode == 0 ? L_SUB : L_SURF;
                for (int l = from; l <= L_EFF; l++)
                {
                    if (l == la) continue;
                    ushort v = W.M[l][i];
                    if (v == 0) continue;
                    if (!(bId < 0 || v == bId)) continue;
                    if (mode != 0 && !W.IsFlam(v)) continue;
                    j = i; lb = l;
                    return true;
                }
            }
            if (mode == 2) { j = -1; lb = 0; return false; }

            int x = i % W.width, y = i / W.width;
            int start = (int)(W.R(i, 5) * 4f);
            for (int k = 0; k < 4; k++)
            {
                int dir = (start + k) & 3;
                int nx = x + ElementWorld.DX[dir], ny = y + ElementWorld.DY[dir];
                if (!W.InBounds(nx, ny)) continue;
                int nb = ny * W.width + nx;
                for (int l = L_SURF; l <= L_EFF; l++)
                {
                    ushort v = W.M[l][nb];
                    if (v == 0) continue;
                    if (!(bId < 0 || v == bId)) continue;
                    if (mode != 0)
                    {
                        if (!W.IsFlam(v)) continue;
                        if (mode == 1 && W.M[L_EFF][nb] != 0) continue;
                    }
                    j = nb; lb = l;
                    return true;
                }
            }
            j = -1; lb = 0;
            return false;
        }
    }
}
