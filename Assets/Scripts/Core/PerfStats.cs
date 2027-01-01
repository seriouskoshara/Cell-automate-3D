using System.Diagnostics;

public static class PerfStats
{
    // A snapshot of one population tick. Injury and model counters are
    // nested inside the phases above them and must not be added to the total.
    internal struct CrowdSample
    {
        internal long total,skin,death,sleep,fallen,world,route,contact,decision,growth,behavior,pose;
        internal long cut,resolve,flood,wound,model,shoot,cost;
        internal int id,searches,damage,swaps,remounts,deaths;
        internal string part;
        internal void Slowest(long ticks,int actor,string phase)
        {
            if(ticks<=cost)return;
            cost=ticks;id=actor;part=phase;
        }
        internal string Report()
        {
            string Ms(long v)=>ToMs(v).ToString("F2");
            return $"итого {Ms(total)}, раны {Ms(skin)}, смерти {Ms(death)} ({deaths}), сон {Ms(sleep)}, падение {Ms(fallen)}, "+
                $"мир {Ms(world)}, маршруты {Ms(route)}, контакт {Ms(contact)}, решения {Ms(decision)}, "+
                $"физиология {Ms(growth)}, поведение {Ms(behavior)}, позы {Ms(pose)} мс. "+
                $"Из них стрельба {Ms(shoot)}, урон {Ms(cut)} ({damage}), связи {Ms(resolve)}, "+
                $"полные обходы {Ms(flood)} ({searches}), последствия {Ms(wound)}, смена модели или предмета {Ms(model)} мс ({swaps}, из них только предмет {remounts}). "+
                $"Самая долгая из замеренных операций персонажа #{id} {part} {Ms(cost)} мс.";
        }
    }
    internal static CrowdSample crowd,slowestCrowd;
#if UNITY_EDITOR
    internal static CrowdSample lastCrowd;
#endif
    public static long simTicks;
    public static long actorTicks,contactTicks,bodyLossTicks,supportTicks,activeSum,actorFrames;
    public static int activePeak,burnedBodies,awakened;
    public static long wakeTicks,decisionTicks,behaviorTicks,poseTicks,growthTicks,advanceTicks,visibilityTicks,windowTicks;
    public static int poses,preparedActors,preparedParts;
    public static long prepareTicks;
    public static long simMaxTicks;
    public static int simSteps, physicsSteps;
    internal static long clothTicks,batchedContacts,batchedPoses,batchedCells,clothBatches;
    public static long joinTicks, lightBytes, lightPatches, lightFull, gpuInstances, gpuUploadBytes;
    public static double droppedSeconds;
    public static int curtainSteps, curtainWakes;
    public static long renderTicks;
    internal static long setupTicks,gridTicks,gridDrawTicks,propTicks,ragdollTicks,lightTicks,particleTicks;
    public static long flushTicks;
    public static long rebuildTicks;
    public static long guiTicks;
    public static long inputTicks;
    public static long cubes;
    public static long chunksRebuilt,plumeRebuilds;
    public static long chunksTotal;

    // Фазы тика симуляции (SimulationManager.Step)
    public static long phSched;
    public static long phNorm;
    public static long phMain;
    public static long phFlow;
    public static long phSleep;

    // Фазы LiquidSystem.Flow
    public static long phFlowCopy;
    public static long phFlowMain;
    public static long phFlowRem;
    public static long phClaims, phResidue, phBalance;
    public static long phFlowCommit;

    public static void Reset()
    {
        actorTicks=contactTicks=bodyLossTicks=supportTicks=activeSum=actorFrames=0;
        activePeak=burnedBodies=awakened=0;
        crowd=slowestCrowd=default;
#if UNITY_EDITOR
        lastCrowd=default;
#endif
        wakeTicks=decisionTicks=behaviorTicks=poseTicks=growthTicks=advanceTicks=visibilityTicks=windowTicks=0;
        poses=preparedActors=preparedParts=0;prepareTicks=0;
        droppedSeconds=0;
        physicsSteps=curtainSteps=curtainWakes=0;
        clothTicks=batchedContacts=batchedPoses=batchedCells=clothBatches=0;
        joinTicks=lightBytes=lightPatches=lightFull=gpuInstances=gpuUploadBytes=0;
        simTicks = 0; simMaxTicks = 0; simSteps = 0;
        setupTicks=gridTicks=gridDrawTicks=propTicks=ragdollTicks=lightTicks=particleTicks=0;
        renderTicks = 0; flushTicks = 0; rebuildTicks = 0;
        guiTicks = 0; inputTicks = 0;
        cubes = 0; chunksRebuilt = plumeRebuilds = 0; chunksTotal = 0;
        phSched = 0; phNorm = 0; phMain = 0; phFlow = 0; phSleep = 0;
        phFlowCopy = 0; phFlowMain = 0; phFlowRem = 0; phFlowCommit = 0;
        phClaims = phResidue = phBalance = 0;
    }

    public static string LoadReport(int frames)
    {
        double n=System.Math.Max(1,frames);
        return $"Существ активно {activeSum/(double)System.Math.Max(1,actorFrames):F1}, пик {activePeak}, создано тел {awakened}. "+
            $"Население {ToMs(actorTicks)/n:F2} мс/кадр, в том числе контакт и восприятие {ToMs(contactTicks)/n:F2}. "+
            $"Создание тел {ToMs(wakeTicks)/n:F2}, решения {ToMs(decisionTicks)/n:F2}, поведение {ToMs(behaviorTicks)/n:F2}, физиология {ToMs(growthTicks)/n:F2}, подготовка поз {ToMs(poseTicks)/n:F2}, анимация {ToMs(advanceTicks)/n:F2} ({poses/n:F1} поз), видимость {ToMs(visibilityTicks)/n:F2}, окно {ToMs(windowTicks)/n:F2} мс/кадр. "+
            $"Подготовка у окна {ToMs(prepareTicks)/n:F2} мс/кадр, использовано {preparedActors} моделей и {preparedParts} частей. "+
            $"Опоры {ToMs(supportTicks)/n:F2}, выгорание тел {ToMs(bodyLossTicks)/n:F2} мс/кадр ({burnedBodies} пересборок). "+
            $"Физика ткани {ToMs(clothTicks)/n:F2} мс/кадр. В среднем на кадр в пакетах "+
            $"{batchedContacts/n:F1} контактов, {batchedPoses/n:F1} поз, {clothBatches/n:F2} шагов полотна через Burst, {batchedCells/n:F0} вокселей для GPU. "+
            $"Подготовка вида {ToMs(setupTicks)/n:F2}, сетка {ToMs(gridTicks)/n:F2} (вывод {ToMs(gridDrawTicks)/n:F2}, детали {ToMs(propTicks)/n:F2}), "+
            $"физические тела {ToMs(ragdollTicks)/n:F2}, проекция и свет {ToMs(lightTicks)/n:F2}, частицы {ToMs(particleTicks)/n:F2} мс/кадр. "+
            $"Только огонь и газ {plumeRebuilds} из {chunksRebuilt} обновлений чанков."+
            (slowestCrowd.total>0?"\nСамый долгий шаг населения, "+slowestCrowd.Report():"");
    }

    public static double ToMs(long ticks)
    {
        return ticks * 1000.0 / Stopwatch.Frequency;
    }

    public static long Now()
    {
        return Stopwatch.GetTimestamp();
    }
}
