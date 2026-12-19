using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using JetBrains.Annotations;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[HarmonyPatch(typeof(Job), nameof(Job.Clear))]
public static class Patch_Job_Clear
{
  public static void Postfix(ref Job __instance) => __instance.globalTarget = GlobalTargetInfo.Invalid;
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.StartJob))]
public static class Patch_Pawn_JobTracker_StartJob
{
  [PatchLevel(Level.Sensitive)]
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var m_MakeDriver = AccessTools.Method(typeof(Job), nameof(Job.MakeDriver));
    var m_MakeOrGetDriver = ((Delegate)MakeOrGetDriver).Method;
    return instructions.MethodReplacer(m_MakeDriver, m_MakeOrGetDriver);
  }

  private static JobDriver MakeOrGetDriver(Job curJob, Pawn driverPawn)
  {
    if (curJob.def.driverClass.SameOrSubclassOf(typeof(JobDriverAcrossMaps)) || curJob.jobGiver?.GetType() ==
        typeof(JobDriver_GotoDestMap.ThinkNode_JobFromGotoDestMap))
    {
      return curJob.GetCachedDriver(driverPawn);
    }

    return curJob.MakeDriver(driverPawn);
  }

  [PatchLevel(Level.Safe)]
  public static void Prefix(Pawn_JobTracker __instance, Pawn ___pawn, int ___jobsGivenThisTick, Job newJob,
    ref VirtualTeleporter? __state)
  {
    JobAcrossMapsUtility.ImplyGlobalTarget(___pawn, newJob);
    if (___pawn.DepartMap is not null && ___pawn.DepartMap != ___pawn.Map)
    {
      __state = new VirtualTeleporter(___pawn, ___pawn.DepartMap, ___pawn.DepartPosition ?? ___pawn.Position);
    }
    
    if (___jobsGivenThisTick > 8 && newJob?.workGiverDef is { } workGiverDef && CrossMapContext(___pawn.Map, newJob))
    {
      var message = "A \"10 jobs in one tick\" error is about to occur. ";
      message += VehicleMapFramework.Settings.crossMapJobProtect
        ? $"Disable cross-map job support for WorkGiver: {workGiverDef.defName} and temporarily enable job logging."
        : $"Likely to be the cause WorkGiver: {workGiverDef.defName}. Temporarily enable job logging.";
      VMF_Log.Warning(message);
      if (!__instance.debugLog)
      {
        __instance.debugLog = true;
        Delay.AfterNTicks(1, () => __instance.debugLog = false);
      }

      if (VehicleMapFramework.Settings.crossMapJobProtect)
        JobAcrossMapsUtility.DisabledCrossMapWorkGiverDefs.AddUnique(workGiverDef);
    }
    return;
      
    static bool CrossMapContext(Map pawnMap, [NotNull] Job job)
    {
      return job.globalTarget.Map is { } targetMap && targetMap != pawnMap ||
             job.targetA.Thing?.MapHeld is { } targetThingMap && targetThingMap != pawnMap ||
             job.targetB.Thing?.MapHeld is { } targetThingMap2 && targetThingMap2 != pawnMap ||
             job.targetC.Thing?.MapHeld is { } targetThingMap3 && targetThingMap3 != pawnMap ||
             job.targetQueueA?.Any(t =>
               t.Thing?.MapHeld is { } targetThingMap4 && targetThingMap4 != pawnMap) is true ||
             job.targetQueueB?.Any(t =>
               t.Thing?.MapHeld is { } targetThingMap5 && targetThingMap5 != pawnMap) is true;
    }
  }
  
  [PatchLevel(Level.Safe)]
  public static void Finalizer(in VirtualTeleporter? __state) => __state?.Dispose();
}

[HarmonyPatch(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob))]
[PatchLevel(Level.Safe)]
public static class Patch_Pawn_JobTracker_TryTakeOrderedJob
{
  public static void Prefix(Pawn ___pawn, Job job)
  {
    JobAcrossMapsUtility.ImplyGlobalTarget(___pawn, job);
  }
}

[HarmonyPatch(typeof(Pawn_JobTracker), "DetermineNextJob")]
[PatchLevel(Level.Mandatory)]
public static class Patch_Pawn_JobTracker_DetermineNextJob
{
  public static void Prefix(Pawn ___pawn, bool ignoreQueue)
  {
    if (!ignoreQueue && ___pawn.jobs.jobQueue.Count != 0) return;
    ___pawn.RemoveTargetInfo();
  }
}

[HarmonyPatch(typeof(JobDriver), "Map", MethodType.Getter)]
[PatchLevel(Level.Safe)]
public static class Patch_JobDriver_Map
{
  public static void Postfix(JobDriver __instance, ref Map __result)
  {
    if (__instance is JobDriver_Wait) return;
    if (__instance.job.globalTarget.Map is { } map)
    {
      __result = map;
    }
  }
}

[HarmonyAfter("SmarterConstruction")]
[HarmonyPatch(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage))]
[PatchLevel(Level.Sensitive)]
public static class Patch_JobGiver_Work_TryIssueJobPackage
{
  private static readonly List<Thing> tmpThings = [];

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
    ILGenerator generator, MethodBase original)
  {
    var codes = PatchHelper.CreateCodeMatcherFast(instructions, generator);
    //scanner変数をローカルに保存しておく
    codes.MatchStartForward(
      new CodeMatch(c => c.opcode == OpCodes.Isinst && c.operand.Equals(typeof(WorkGiver_Scanner))));
    codes.DeclareLocal(typeof(WorkGiver_Scanner), out var scanner);
    codes.InsertAfterAndAdvance(
      new CodeInstruction(OpCodes.Dup),
      new CodeInstruction(OpCodes.Stloc_S, scanner));

    object local = null;
    var matchStloc = new CodeMatch(c =>
      c.opcode == OpCodes.Stloc_S && ((LocalBuilder)c.operand).LocalType == typeof(IEnumerable<Thing>) &&
      // ReSharper disable once AccessToModifiedClosure
      c.operand != local);
    var addedCodes = new[]
    {
      CodeInstruction.LoadArgument(1),
      new CodeInstruction(OpCodes.Ldloc_S, scanner),
      ((Delegate)AddSearchSet).Method.CallInstruction
    };
    codes.MatchStartForward(matchStloc);
    local = codes.Operand;

    //サーチセットに複数マップのthingリストを足す
    codes.MatchStartForward(matchStloc);
    local = codes.Operand;
    codes.InsertAndAdvance(addedCodes);

    codes.MatchStartForward(matchStloc);
    codes.InsertAndAdvance(addedCodes);

    //複数マップのセルをスキャンする
    codes.MatchStartForward(new CodeMatch(c =>
      c.opcode == OpCodes.Stloc_S && ((LocalBuilder)c.operand).LocalType == typeof(IEnumerable<IntVec3>)));
    var locals = original.GetMethodBody()?.LocalVariables;
    var innerTypeIndex =
      locals.FirstIndexOf(l => l.LocalType?.GetCustomAttribute<CompilerGeneratedAttribute>() != null); //たぶん0のはずだけど一応
    var innerStructIndex = locals.FirstIndexOf(l =>
      l.LocalType?.GetCustomAttribute<CompilerGeneratedAttribute>() != null && l.LocalType.IsStruct());
    codes.InsertAfterAndAdvance(
      new CodeInstruction(OpCodes.Ldloc_S, scanner),
      CodeInstruction.LoadLocal(innerTypeIndex, true),
      CodeInstruction.LoadLocal(innerStructIndex, true),
      ((Delegate)ScanCellsAcrossMaps).Method.CallInstruction);

    var g_TargetInfo_Cell = AccessTools.PropertyGetter(typeof(TargetInfo), nameof(TargetInfo.Cell));
    codes.MatchStartForward(CodeMatch.Calls(g_TargetInfo_Cell));
    codes.RemoveInstruction();

    var m_JobOnCell = AccessTools.Method(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.JobOnCell));
    codes.MatchStartForward(CodeMatch.Calls(m_JobOnCell));
    codes.SetInstruction(((Delegate)JobOnCellMap).Method.CallInstruction);

    //GenClosestの各メソッドを自作のものに置き換える
    //PotentialWorkThingsGlobalの各マップの結果を合計
    var m_GenClosest_ClosestThing_Global = ((Delegate)GenClosest.ClosestThing_Global).Method;
    var m_GenClosestCrossMap_ClosestThing_Global = ((Delegate)GenClosestCrossMap.ClosestThing_Global).Method;
    var m_GenClosest_ClosestThing_Global_Reachable = ((Delegate)GenClosest.ClosestThing_Global_Reachable).Method;
    var m_GenClosestCrossMap_ClosestThing_Global_Reachable =
      ((Delegate)GenClosestCrossMap.ClosestThing_Global_Reachable).Method;
    var m_NonScanJob = AccessTools.Method(typeof(WorkGiver), nameof(WorkGiver.NonScanJob));
    var m_NonScanJobAll = ((Delegate)NonScanJobAll).Method;
    var m_Scanner_PotentialWorkThingsGlobal =
      AccessTools.Method(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.PotentialWorkThingsGlobal));
    var m_PotentialWorkThingsGlobalAll = ((Delegate)PotentialWorkThingsGlobalAll).Method;
    var m_Scanner_JobOnThing = AccessTools.Method(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.JobOnThing));
    var m_JobOnThingMap = ((Delegate)JobOnThingMap).Method;
    return codes.InstructionEnumeration()
      .MethodReplacer(
        (m_GenClosest_ClosestThing_Global, m_GenClosestCrossMap_ClosestThing_Global),
        (m_GenClosest_ClosestThing_Global_Reachable, m_GenClosestCrossMap_ClosestThing_Global_Reachable),
        (m_NonScanJob, m_NonScanJobAll),
        (m_Scanner_PotentialWorkThingsGlobal, m_PotentialWorkThingsGlobalAll),
        (m_Scanner_JobOnThing, m_JobOnThingMap));
  }

  internal static IEnumerable<Thing> AddSearchSet(List<Thing> list, Pawn pawn, WorkGiver_Scanner scanner)
  {
    if (list is not null)
    {
      foreach (var t in list) yield return t;
    }

    if (JobAcrossMapsUtility.NoNeedVirtualMapTransfer(pawn.Map, null, scanner.def))
      yield break;

    var req = scanner.PotentialWorkThingRequest;
    foreach (var map in pawn.Map.BaseMapAndVehicleMaps(false))
    {
      foreach (var t in map.listerThings.ThingsMatching(req))
        yield return t;
    }
  }

  internal static Job NonScanJobAll(this WorkGiver workGiver, Pawn pawn)
  {
    var job = workGiver.NonScanJob(pawn);
    if (job is not null || !JobAcrossMapsUtility.WorkGiverClassesNonScanAll.Contains(workGiver.def.giverClass))
      return job;

    var map = pawn.Map;
    var pos = pawn.Position;
    var region = pos.GetRegion(map);
    if (region is null) return null;

    var traverseParms = TraverseParms.For(pawn);
    foreach (var map2 in pawn.Map.BaseMapAndVehicleMaps(false))
    {
      Region region2 = null;
      RegionTraverserAcrossMaps.BreadthFirstTraverse(region, (_, r) => r.Allows(traverseParms, true),
        r =>
        {
          if (r.Map == map2)
          {
            region2 = r;
            return true;
          }

          return false;
        });
      if (region2 is not { valid: true }) continue;

      using (new VirtualTeleporter(pawn, map2, region2.RandomCell))
      {
        job = workGiver.NonScanJob(pawn);
      }

      if (job is not null && pawn.CanReach(job.targetA, PathEndMode.Touch, Danger.Deadly, false, false,
            TraverseMode.ByPawn, map2, out var exitSpot, out var enterSpot, out var spotsQueue))
        return JobAcrossMapsUtility.GotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue, job);
    }

    return null;
  }

  extension(WorkGiver_Scanner scanner)
  {
    internal IEnumerable<Thing> PotentialWorkThingsGlobalAll(Pawn pawn)
    {
      if (JobAcrossMapsUtility.NoNeedVirtualMapTransfer(pawn.Map, null, scanner.def))
      {
        return scanner.PotentialWorkThingsGlobal(pawn);
      }

      var map = pawn.Map;
      pawn.DepartMap = map;
      var pos = pawn.Position;
      try
      {
        tmpThings.Clear();
        var shouldBeNull = true;
        foreach (var map2 in pawn.Map.BaseMapAndVehicleMaps(true))
        {
          pawn.VirtualMapTransfer(map2);
          var things = scanner.PotentialWorkThingsGlobal(pawn)?.NonNull;
          if (things is not null)
          {
            tmpThings.AddRangeUnique(things);
            shouldBeNull = false;
          }
        }

        return shouldBeNull ? null : tmpThings;
      }
      finally
      {
        pawn.VirtualMapTransfer(map, pos);
        pawn.DepartMap = null;
      }
    }

    internal Job JobOnThingMap(Pawn pawn, Thing t, bool forced = false)
    {
      var thingMap = t.MapHeld;
      if (JobAcrossMapsUtility.NoNeedVirtualMapTransfer(pawn.Map, thingMap, scanner.def))
      {
        return scanner.JobOnThing(pawn, t, forced);
      }

      using var _ = new VirtualTeleporter(pawn, thingMap, setDepartMap: true);
      var job = scanner.JobOnThing(pawn, t, forced);
      if (job != null && JobAcrossMapsUtility.NeedWrapGotoDestMapJob(scanner) &&
          pawn.CanReach(t, scanner.PathEndMode, scanner.MaxPathDanger(pawn), false, false,
            TraverseMode.ByPawn, t.MapHeld, out var exitSpot, out var enterSpot, out var spotsQueue))
        job = JobAcrossMapsUtility.GotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue, job);
      return job;
    }

    internal Job JobOnCellMap(Pawn pawn, in TargetInfo target, bool forced = false)
    {
      var map = pawn.Map;
      var targetMap = target.Map;
      if (map == targetMap)
      {
        return scanner.JobOnCell(pawn, target.Cell, forced);
      }

      pawn.TargetInfo = target;
      try
      {
        using var _ = new VirtualTeleporter(pawn, targetMap, target.Cell, true);
        var job = scanner.JobOnCell(pawn, target.Cell, forced);
        var cell = job.targetA.HasThing
          ? job.targetB.HasThing ? job.targetC.HasThing ? IntVec3.Invalid : job.targetC.Cell : job.targetB.Cell
          : job.targetA.Cell;
        if (!cell.IsValid)
        {
          cell = CellTargetFromQueue(job.targetQueueA);
          if (!cell.IsValid) cell = CellTargetFromQueue(job.targetQueueB);
        }
        if (cell.IsValid)
        {
          job.globalTarget = new GlobalTargetInfo(cell, targetMap);
          return job;
        }
        var target2 = target.Cell.GetEdifice(targetMap) ?? (LocalTargetInfo)target.Cell;
        if (pawn.CanReach(target2, scanner.PathEndMode, scanner.MaxPathDanger(pawn), false, false,
              TraverseMode.ByPawn, targetMap, out var exitSpot, out var enterSpot, out var spotsQueue))
        {
          job = JobAcrossMapsUtility.GotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue, job);
          return job;
        }
        return null;
      }
      finally
      {
        pawn.RemoveTargetInfo();
      }
      
      static IntVec3 CellTargetFromQueue(List<LocalTargetInfo> queue)
      {
        if (queue is null) return IntVec3.Invalid;
        foreach (var queued in queue)
        {
          if (!queued.HasThing)
          {
            return queued.Cell;
          }
        }
        return IntVec3.Invalid;
      }
    }

    internal void ScanCellsAcrossMaps(ref InnerClass innerClass, ref InnerStruct innerStruct)
    {
      var pawn = innerClass.pawn;
      var basePos = pawn.PositionOnBaseMap;
      var map = pawn.DepartMap = pawn.Map;
      try
      {
        foreach (var map2 in pawn.Map.BaseMapAndVehicleMaps(false))
        {
          pawn.VirtualMapTransfer(map2);
          var positionOnMap = map2.IsVehicleMapOf(out var vehicle) ? basePos.ToVehicleMapCoord(vehicle) : basePos;
          var enumerable2 = scanner.PotentialWorkCellsGlobal(pawn);
          foreach (var c in enumerable2)
          {
            var flag2 = false;
            float num4 = (c - positionOnMap).LengthHorizontalSquared;
            var num5 = 0f;
            if (innerStruct.prioritized)
            {
              if (!c.IsForbidden(pawn) && scanner.HasJobOnCell(pawn, c))
              {
                num5 = scanner.GetPriority(pawn, c);
                if (num5 > innerStruct.bestPriority || (Mathf.Approximately(num5, innerStruct.bestPriority) &&
                                                        num4 < innerStruct.closestDistSquared))
                {
                  flag2 = true;
                }
              }
            }
            else if (num4 < innerStruct.closestDistSquared && !c.IsForbidden(pawn) && scanner.HasJobOnCell(pawn, c))
            {
              flag2 = true;
            }

            if (!flag2) continue;
            innerClass.bestTargetOfLastPriority = new TargetInfo(c, map2);
            innerClass.scannerWhoProvidedTarget = scanner;
            innerStruct.closestDistSquared = num4;
            innerStruct.bestPriority = num5;
          }
        }
      }
      finally
      {
        pawn.VirtualMapTransfer(map);
        pawn.DepartMap = null;
      }
    }
  }

  public struct InnerStruct
  {
    public IntVec3 pawnPosition;

    public bool prioritized;

    public bool allowUnreachable;

    public Danger maxPathDanger;

    public float bestPriority;

    public float closestDistSquared;
  }

  public class InnerClass
  {
    public Pawn pawn;

    public TargetInfo bestTargetOfLastPriority;

    public WorkGiver_Scanner scannerWhoProvidedTarget;
  }
}

//ShouldSkipはvehicleMapを含めた全てのマップでスキップするかチェックする
[HarmonyPatch(typeof(JobGiver_Work), "PawnCanUseWorkGiver")]
[PatchLevel(Level.Sensitive)]
public static class Patch_JobGiver_Work_PawnCanUseWorkGiver
{
  public static readonly HashSet<Type> NoNeedVirtualMapTransferList = [];

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var m_WorkGiver_ShouldSkip = AccessTools.Method(typeof(WorkGiver), nameof(WorkGiver.ShouldSkip));
    var m_ShouldSkipAll = ((Delegate)ShouldSkipAll).Method;
    return instructions.MethodReplacer(m_WorkGiver_ShouldSkip, m_ShouldSkipAll);
  }

  public static bool ShouldSkipAll(this WorkGiver workGiver, Pawn pawn, bool forced = false)
  {
    if (NoNeedVirtualMapTransferList.Contains(workGiver.GetType()))
    {
      return workGiver.ShouldSkip(pawn, forced);
    }

    foreach (var map in pawn.Map.BaseMapAndVehicleMaps(true))
    {
      using var _ = new VirtualTeleporter(pawn, map, setDepartMap: true);
      if (!workGiver.ShouldSkip(pawn, forced))
        return false;
    }

    return true;
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_JobGiver_Work_Validator
{
  private static MethodInfo TargetMethod()
  {
    return AccessTools.InnerTypes(typeof(JobGiver_Work)).SelectMany(t => t.GetDeclaredMethods())
      .First(m => m.Name.Contains("Validator"));
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var m_Scanner_HasJobOnThing =
      AccessTools.Method(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.HasJobOnThing));
    var m_HasJobOnThingMap = ((Delegate)HasJobOnThingMap).Method;
    return instructions.MethodReplacer(m_Scanner_HasJobOnThing, m_HasJobOnThingMap);
  }

  //目的のtに届く位置とマップに転移してからHasJobOnThingを走らせる
  public static bool HasJobOnThingMap(this WorkGiver_Scanner scanner, Pawn pawn, Thing t, bool forced = false)
  {
    var thingMap = t.MapHeld;
    if (JobAcrossMapsUtility.NoNeedVirtualMapTransfer(pawn.Map, thingMap, scanner.def))
    {
      return scanner.HasJobOnThing(pawn, t, forced);
    }

    using var _ = new VirtualTeleporter(pawn, thingMap, setDepartMap: true);
    return scanner.HasJobOnThing(pawn, t, forced);
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_JobGiver_Work_GiverTryGiveJobPrioritized
{
  private static MethodInfo TargetMethod()
  {
    return AccessTools.FindIncludingInnerTypes(typeof(JobGiver_Work),
      t => t.GetDeclaredMethods().FirstOrDefault(m => m.Name.Contains("<GiverTryGiveJobPrioritized>")));
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
    Patch_JobGiver_Work_Validator.Transpiler(instructions);
}

[HarmonyBefore(AsAboveSoBelow.HarmonyId)]
[HarmonyPatch(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath))]
[PatchLevel(Level.Safe)]
public static class Patch_Pawn_PathFollower_StartPath
{
  public static bool Prefix(LocalTargetInfo dest, PathEndMode peMode, Pawn ___pawn)
  {
    if (___pawn.jobs is null or { curDriver: JobDriverAcrossMaps } or { curJob: null }) return true;

    var flag = false;
    var destMap = dest.Thing?.MapHeld;
    if (destMap is null)
    {
      flag = true;
      destMap =
        (___pawn.TryGetTargetInfo(out var target) || (target = (TargetInfo)___pawn.CurJob.globalTarget).IsValid) &&
        (LocalTargetInfo)target == dest
          ? target.Map
          : null;
    }

    if (destMap is null)
    {
      return true;
    }

    if (___pawn.Map != destMap && ___pawn.CanReach(dest, peMode, Danger.Deadly, false, false, TraverseMode.ByPawn,
          destMap, out var exitSpot, out var enterSpot, out var spotsQueue))
    {
      if (flag)
      {
        ___pawn.RemoveTargetInfo();
        ___pawn.CurJob.globalTarget = GlobalTargetInfo.Invalid;
      }

      JobAcrossMapsUtility.StartGotoDestMapJob(___pawn, exitSpot, enterSpot, spotsQueue);
      return false;
    }

    return true;
  }
}

[HarmonyPatch(typeof(Toils_Misc), nameof(Toils_Misc.FindRandomAdjacentReachableCell))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Misc_FindRandomAdjacentReachableCell_Toil
{
  public static void Postfix(TargetIndex adjacentToInd, TargetIndex cellInd, Toil __result)
  {
    var initAction = __result.initAction;
    __result.initAction = () =>
    {
      var pawn = __result.actor;
      var job = pawn.CurJob;
      var thing = job.GetTarget(adjacentToInd).Thing;
      var targetMap = thing is { Spawned: true } ? thing.Map : null;
      if (targetMap is null || targetMap == pawn.Map || targetMap.GroundMap != pawn.GroundMap)
      {
        initAction();
        return;
      }

      using (new VirtualTeleporter(pawn, targetMap, pawn.PositionOnAnotherMap(targetMap), true))
      {
        initAction();
      }

      if (pawn.CurJob == job && job.GetTarget(cellInd) is { IsValid: true, HasThing: false } target)
        job.globalTarget = new GlobalTargetInfo(target.Cell, targetMap);
    };
  }
}

[HarmonyPatch(typeof(Toils_Goto), nameof(Toils_Goto.GotoCell), typeof(TargetIndex), typeof(PathEndMode))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Goto_GotoCell_TargetIndex
{
  public static void Postfix(TargetIndex ind, PathEndMode peMode, Toil __result)
  {
    __result.AddPreInitAction(() =>
    {
      var pawn = __result.actor;
      var dest = pawn.CurJob.GetTarget(ind);
      var target = pawn.CurJob.globalTarget;
      if (!dest.HasThing && pawn.Position == dest.Cell && target is { IsValid: true, HasThing: false } &&
          target.Cell == dest.Cell && target.Map is { } map && map != pawn.Map)
      {
        Patch_Toils_Goto_GotoCell.TryStartGotoDestMapJob(pawn, dest, peMode, map, true);
      }
    });
  }
}

//targetにThingが入ってるのにGotoCellを使ってるようなケースでは先にマップが違うかどうかチェックする
[HarmonyPatch(typeof(Toils_Goto), nameof(Toils_Goto.GotoCell), typeof(IntVec3), typeof(PathEndMode))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Goto_GotoCell
{
  public static void Postfix(IntVec3 cell, PathEndMode peMode, Toil __result)
  {
    __result.AddPreInitAction(() =>
    {
      var actor = __result.actor;
      var curJob = actor.CurJob;
      var target = FindTarget(curJob, cell);
      if (target.IsValid)
        TryStartGotoDestMapJob(actor, target, peMode, target.Thing.MapHeld);
    });
  }

  internal static void TryStartGotoDestMapJob(Pawn pawn, LocalTargetInfo target, PathEndMode peMode, Map targetMap,
    bool consumeGlobalTarget = false)
  {
    if (pawn.jobs.curDriver is JobDriverAcrossMaps ||
        pawn.Map == targetMap ||
        !pawn.CanReach(target, peMode, Danger.Deadly, false, false, TraverseMode.ByPawn,
          targetMap, out var exitSpot, out var enterSpot, out var spotsQueue))
      return;

    if (consumeGlobalTarget)
    {
      pawn.RemoveTargetInfo();
      pawn.CurJob.globalTarget = GlobalTargetInfo.Invalid;
    }

    JobAcrossMapsUtility.StartGotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue);
  }

  private static LocalTargetInfo FindTarget(Job job, IntVec3 cell)
  {
    if (Matches(job.targetA, cell)) return job.targetA;
    if (Matches(job.targetB, cell)) return job.targetB;
    if (Matches(job.targetC, cell)) return job.targetC;
    var target = FindInQueue(job.targetQueueA, cell);
    return target.IsValid ? target : FindInQueue(job.targetQueueB, cell);
  }

  private static LocalTargetInfo FindInQueue(List<LocalTargetInfo> queue, IntVec3 cell)
  {
    if (queue is not null)
    {
      for (var i = 0; i < queue.Count; i++)
      {
        var target = queue[i];
        if (Matches(target, cell)) return target;
      }
    }

    return LocalTargetInfo.Invalid;
  }

  private static bool Matches(LocalTargetInfo target, IntVec3 cell) =>
    target.HasThing && (target.Cell == cell || (target.Thing.Spawned && target.Thing.InteractionCell == cell));
}

[HarmonyPatch(typeof(Toils_Goto), nameof(Toils_Goto.GotoBuild))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Goto_GotoBuild
{
  public static void Postfix(TargetIndex ind, Toil __result)
  {
    __result.AddPreInitAction(() =>
    {
      var actor = __result.actor;
      var curJob = actor.CurJob;
      var target = curJob.GetTarget(ind);
      var thingMap = target.Thing?.MapHeld;
      if (thingMap != null && actor.Map != thingMap && actor.CanReach(target, PathEndMode.Touch, Danger.Deadly,
            false, false, TraverseMode.ByPawn, thingMap, out var exitSpot, out var enterSpot,
            out var spotsQueue))
      {
        JobAcrossMapsUtility.StartGotoDestMapJob(actor, exitSpot, enterSpot, spotsQueue);
      }
    });
  }
}

//GotoCellと同じやり方でSittableOrSpotのチェック
[HarmonyPatchCategory(EarlyPatchCore.Category)]
[HarmonyPatch(typeof(ReservationUtility), nameof(ReservationUtility.ReserveSittableOrSpot))]
[PatchLevel(Level.Mandatory)]
[HarmonyBefore(ProgressionEducation.HarmonyId)]
public static class Patch_ReservationUtility_ReserveSittableOrSpot
{
  public static bool Prefix(Pawn pawn, IntVec3 exactSittingPos, Job job, ref VirtualTeleporter? __state)
  {
    if (pawn is null)
      return true;
    
    Map map;
    if (job is { targetA.Thing: { Map: { } thingMap, def.hasInteractionCell: true } thing } &&
        thing.InteractionCell == exactSittingPos)
      map = thingMap;
    else
      map = job?.globalTarget.Map ?? pawn.TargetMap ?? pawn.Map;

    if (map is null)
      return true;

    if (pawn.Map != map && pawn.BaseMapOrCaravan == map.BaseMapOrCaravan)
    {
      __state = new VirtualTeleporter(pawn, map);
    }

    return exactSittingPos.InBounds(map);
  }

  public static void Finalizer(Pawn pawn, IntVec3 exactSittingPos, Job job, VirtualTeleporter? __state, bool __result)
  {
    var destMap = pawn.Map;
    __state?.Dispose();
    if (__result)
    {
      job.globalTarget = new GlobalTargetInfo(exactSittingPos, destMap);
    }
  }
}

//GotoCellと同じやり方でSittableOrSpotのチェック
[HarmonyPatch(typeof(ReservationUtility), nameof(ReservationUtility.CanReserveSittableOrSpot), typeof(Pawn),
  typeof(IntVec3), typeof(Thing), typeof(bool))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationUtility_CanReserveSittableOrSpot
{
  public static bool Prefix(Pawn pawn, IntVec3 exactSittingPos, Thing ignoreThing, ref VirtualTeleporter? __state)
  {
    if (pawn?.Map is null)
      return false;

    var map = ignoreThing?.Map ?? pawn.TargetMap ?? pawn.CurJob?.globalTarget.Map;
    if (map is null)
      return true;
    if (pawn.Map != map && pawn.GroundMap == map.GroundMap)
    {
      __state = new VirtualTeleporter(pawn, map);
    }

    return exactSittingPos.InBounds(map);
  }

  public static void Finalizer(VirtualTeleporter? __state) => __state?.Dispose();
}

[HarmonyPatch(typeof(Toils_Ingest), nameof(Toils_Ingest.TryFindFreeSittingSpotOnThing))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Ingest_TryFindFreeSittingSpotOnThing
{
  public static void Prefix(Thing t, Pawn pawn, out TargetInfo __state)
  {
	  __state = pawn.TargetInfo;
    pawn.TargetInfo = t;
  }

  public static void Finalizer(Thing t, Pawn pawn, in IntVec3 cell, in TargetInfo __state, bool __result)
  {
	  pawn.TargetInfo = __result ? new TargetInfo(cell, t.Map) : __state;
  }
}

[HarmonyPatch(typeof(Toils_Bed), nameof(Toils_Bed.GotoBed))]
[PatchLevel(Level.Safe)]
public static class Patch_Toils_Bed_GotoBed
{
  public static void Postfix(TargetIndex bedIndex, Toil __result)
  {
    //Bunk BedsのFailOn処理であらかじめベッドの位置にポジションを変更しておりマップが違う場合にエラーとなるため、endConditionsの先頭でチェックする
    __result.endConditions.Insert(0, () =>
    {
      var pawn = __result.actor;
      var bed = pawn.CurJob.GetTarget(bedIndex).Thing;
      if (pawn.Map != bed.Map && pawn.CanReach(bed, PathEndMode.OnCell, Danger.Deadly, false, false,
            TraverseMode.ByPawn, bed.Map, out var exitSpot, out var enterSpot, out var spotsQueue))
      {
        JobAcrossMapsUtility.StartGotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue);
        return JobCondition.InterruptForced;
      }

      return JobCondition.Ongoing;
    });
  }
}

//利用可能なthingに車上マップ上のthingを含める
[HarmonyPatch(typeof(ItemAvailability), nameof(ItemAvailability.ThingsAvailableAnywhere))]
[PatchLevel(Level.Sensitive)]
public static class Patch_ItemAvailability_ThingsAvailableAnywhere
{
  private static readonly List<Thing> tmpList = [];

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var code = instructions.ToList();
    var pos = code.FindIndex(c => c.opcode == OpCodes.Stloc_2);
    code.InsertRange(pos,
    [
      CodeInstruction.LoadArgument(0),
      CodeInstruction.LoadField(typeof(ItemAvailability), "map"),
      CodeInstruction.LoadArgument(1),
      ((Delegate)AddThingList).Method.CallInstruction
    ]);
    return code;
  }

  public static List<Thing> AddThingList(List<Thing> list, Map map, ThingDef need)
  {
    if (!map.CrossMapContext) return list;
    tmpList.Clear();
    for (var i = 0; i < list.Count; i++)
    {
      tmpList.Add(list[i]);
    }

    foreach (var map2 in map.BaseMapAndVehicleMaps(false))
    {
      var list2 = map2.listerThings.ThingsOfDef(need);
      for (var i = 0; i < list2.Count; i++)
      {
        tmpList.Add(list2[i]);
      }
    }

    return tmpList;
  }
}

[HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable))]
public static class Patch_GenClosest_ClosestThingReachable
{
  public static bool ForceCrossMap { private get; set; }

  [HarmonyReversePatch(HarmonyReversePatchType.Snapshot)]
  [PatchLevel(Level.Mandatory)]
  [MethodImpl(MethodImplOptions.NoInlining)] //リバースパッチはインライン化させないほうがいい。これ豆な
  public static Thing ClosestThingReachableOriginal(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode,
    TraverseParms traverseParams, float maxDistance, Predicate<Thing> validator,
    IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin, int searchRegionsMax,
    bool forceAllowGlobalSearch, RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions,
    bool lookInHaulSources) => throw new NotImplementedException();

  [PatchLevel(Level.Safe)]
  public static void Prefix(ref IntVec3 root, ref Map map, TraverseParms traverseParams)
  {
    if (!map.CrossMapContext || traverseParams.pawn is not { } pawn) return;

    if (root == pawn.Position && map == pawn.Map)
    {
      map = pawn.DepartMap ?? map;
      root = pawn.DepartPosition ?? root;
    }
  }

  [PatchLevel(Level.Safe)]
  public static void Postfix(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode,
    TraverseParms traverseParams, float maxDistance, Predicate<Thing> validator,
    IEnumerable<Thing> customGlobalSearchSet, int searchRegionsMin, int searchRegionsMax, bool forceAllowGlobalSearch,
    RegionType traversableRegionTypes, bool ignoreEntirelyForbiddenRegions, bool lookInHaulSources, ref Thing __result)
  {
    if (!map.CrossMapContext || traverseParams.pawn is not { } pawn) return;

    // 非プレイヤーポーンが車両マップの椅子に座ろうとすることなどの防止
    if (!ForceCrossMap && pawn is { Faction.IsPlayer: false }) return;
    customGlobalSearchSet = customGlobalSearchSet?.Where(t => t.Map != map);
    __result ??= GenClosestCrossMap.ClosestThingReachable(root, map, thingReq, peMode, traverseParams, maxDistance,
      validator, customGlobalSearchSet, searchRegionsMin, searchRegionsMax, forceAllowGlobalSearch,
      traversableRegionTypes, ignoreEntirelyForbiddenRegions, lookInHaulSources);
  }
}

[HarmonyPatch(typeof(GenClosest), nameof(GenClosest.ClosestThing_Regionwise_ReachablePrioritized))]
[PatchLevel(Level.Safe)]
public static class Patch_GenClosest_ClosestThing_Regionwise_ReachablePrioritized
{
  public static void Prefix(ref IntVec3 root, ref Map map, TraverseParms traverseParams)
  {
    if (!map.CrossMapContext || traverseParams.pawn is not { } pawn) return;

    if (root == pawn.Position && map == pawn.Map)
    {
      map = pawn.DepartMap ?? map;
      root = pawn.DepartPosition ?? root;
    }
  }

  public static void Postfix(IntVec3 root, Map map, ThingRequest thingReq, PathEndMode peMode,
    TraverseParms traverseParams, float maxDistance, Predicate<Thing> validator, Func<Thing, float> priorityGetter,
    int minRegions, int maxRegions, bool lookInHaulSources, ref Thing __result)
  {
    if (traverseParams.pawn is null or { Faction.IsPlayer: false }) return;
    __result ??= GenClosestCrossMap.ClosestThing_Regionwise_ReachablePrioritized(root, map, thingReq, peMode,
      traverseParams, maxDistance, validator, priorityGetter, minRegions, maxRegions, lookInHaulSources);
  }
}

[HarmonyPatch(typeof(RegionProcessorClosestThingReachable), "ProcessThing")]
[HarmonyPriority(Priority.High)]
[PatchLevel(Level.Mandatory)]
public static class Patch_RegionProcessorClosestThingReachable_ProcessThing
{
  [HarmonyReversePatch(HarmonyReversePatchType.Snapshot)]
  public static void ProcessThing(RegionProcessorClosestThingReachable instance, Region reg, Thing t)
  {
    _ = Transpiler(null);
    throw new NotImplementedException();

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
      return instructions.MethodReplacer(CachedMethodInfo.g_Thing_PositionHeld,
        CachedMethodInfo.m_PositionHeldOnBaseMap);
    }
  }
}

[HarmonyPatch(typeof(RegionProcessorClosestThingReachable), "RegionProcessor")]
[HarmonyPriority(Priority.Normal)]
[PatchLevel(Level.Mandatory)]
public static class Patch_RegionProcessorClosestThingReachable_RegionProcessor
{
  [HarmonyReversePatch(HarmonyReversePatchType.Snapshot)]
  public static bool RegionProcessorBaseMapCoord(this RegionProcessorClosestThingReachable instance, Region reg)
  {
    _ = Transpiler(null);
    throw new NotImplementedException();

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
      var m_ProcessThingOrig = AccessTools.Method(typeof(RegionProcessorClosestThingReachable), "ProcessThing");
      var m_ProcessThing = ((Delegate)Patch_RegionProcessorClosestThingReachable_ProcessThing.ProcessThing).Method;
      return instructions.MethodReplacer(m_ProcessThingOrig, m_ProcessThing);
    }
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.Reserve))]
public static class Patch_ReservationManager_Reserve
{
  [PatchLevel(Level.Safe)]
  public static void Prefix(ref ReservationManager __instance, Map ___map, Pawn claimant, Job job,
    LocalTargetInfo target)
  {
    if (ShouldReplace(___map, claimant, target, false, out var map, job))
    {
      __instance = map.reservationManager;
    }
  }

  public static bool ShouldReplace(Map ___map, Pawn claimant, LocalTargetInfo target, bool allowSameMap, out Map map,
    Job job = null)
  {
    //CTDに繋がる可能性があるので無限ループが起きないよう注意
    map = target.Thing?.MapHeld ?? claimant.TargetMap ??
      (job is not null && (LocalTargetInfo)job.globalTarget == target ? job.globalTarget.Map :
        claimant.GetLord() is { LordJob: LordJob_Ritual } lord ? lord.Map : null);
    if (map is null) return false;
    return allowSameMap || ___map != map;
  }

  [PatchLevel(Level.Sensitive)]
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var codes = PatchHelper.CreateCodeMatcherFast(instructions);
    codes.MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_Map));
    codes.Repeat(c =>
    {
      c.InstructionAt(-1).opcode = OpCodes.Ldarg_0;
      c.Opcode = OpCodes.Ldfld;
      c.Operand = AccessTools.Field(typeof(ReservationManager), "map");
    });
    return codes.Instructions();
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.ReservedBy), typeof(LocalTargetInfo), typeof(Pawn),
  typeof(Job))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationManager_ReservedBy
{
  public static void Prefix(ref ReservationManager __instance, Map ___map, Pawn claimant, LocalTargetInfo target,
    Job job)
  {
    if (Patch_ReservationManager_Reserve.ShouldReplace(___map, claimant, target, false, out var map, job))
    {
      __instance = map.reservationManager;
    }
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.CanReserve))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationManager_CanReserve
{
  public static bool Prefix(Map ___map, Pawn claimant, LocalTargetInfo target, int maxPawns, int stackCount,
    ReservationLayerDef layer, bool ignoreOtherReservations, ref bool __result)
  {
    if (Patch_ReservationManager_Reserve.ShouldReplace(___map, claimant, target, true, out var map))
    {
      __result = claimant.CanReserve(target, maxPawns, stackCount, layer, ignoreOtherReservations, map);
      return false;
    }
    if (claimant.Map != ___map)
    {
      __result = claimant.CanReserve(target, maxPawns, stackCount, layer, ignoreOtherReservations, ___map);
      return false;
    }

    return true;
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.CanReserveStack))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationManager_CanReserveStack
{
  public static bool Prefix(Map ___map, Pawn claimant, LocalTargetInfo target, int maxPawns,
    ReservationLayerDef layer, bool ignoreOtherReservations, ref int __result)
  {
    if (Patch_ReservationManager_Reserve.ShouldReplace(___map, claimant, target, true, out var map))
    {
      __result = claimant.CanReserveStack(target, maxPawns, layer, ignoreOtherReservations, map);
      return false;
    }
    if (claimant.Map != ___map)
    {
      __result = claimant.CanReserveStack(target, maxPawns, layer, ignoreOtherReservations, ___map);
      return false;
    }

    return true;
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.TryGetReserver))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationManager_TryGetReserver
{
  public static bool Prefix(ref ReservationManager __instance, Map ___map, LocalTargetInfo target)
  {
    Map thingMap;
    if ((thingMap = target.Thing?.MapHeld) != null && ___map != thingMap)
    {
      __instance = thingMap.reservationManager;
      return false;
    }

    return true;
  }
}

[HarmonyPatch(typeof(ReservationManager), nameof(ReservationManager.FirstRespectedReserver))]
[PatchLevel(Level.Safe)]
public static class Patch_ReservationManager_FirstRespectedReserver
{
  public static void Prefix(ref ReservationManager __instance, Map ___map, LocalTargetInfo target, Pawn claimant)
  {
    if (Patch_ReservationManager_Reserve.ShouldReplace(___map, claimant, target, false, out var map))
    {
      __instance = map.reservationManager;
    }
  }
}

//FoodSourceの一覧に車上マップの物を含める
[HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.BestFoodSourceOnMap))]
[PatchLevel(Level.Sensitive)]
public static class Patch_FoodUtility_BestFoodSourceOnMap
{
  private static readonly List<Thing> searchSet = [];

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var codes = instructions.ToList();

    var m_ThingsMatching = AccessTools.Method(typeof(ListerThings), nameof(ListerThings.ThingsMatching));
    var pos = codes.FindIndex(c => c.opcode == OpCodes.Callvirt && c.OperandIs(m_ThingsMatching)) + 1;
    codes.InsertRange(pos,
    [
      CodeInstruction.LoadArgument(0),
      CodeInstruction.LoadLocal(1),
      ((Delegate)AddSearchSet).Method.CallInstruction
    ]);
    return codes;
  }

  private static List<Thing> AddSearchSet(List<Thing> list, Pawn getter, ThingRequest req)
  {
    searchSet.Clear();
    searchSet.AddRange(list);
    var maps = getter.Map.BaseMapAndVehicleMaps(false);
    foreach (var map in maps)
    {
      searchSet.AddRange(map.listerThings.ThingsMatching(req));
    }

    return searchSet;
  }
}

[HarmonyPatch(typeof(RestUtility), nameof(RestUtility.CanUseBedNow))]
[PatchLevel(Level.Sensitive)]
public static class Patch_RestUtility_CanUseBedNow
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    //!building_Bed.Position.IsInPrisonCell(building_Bed.Map)があるので置き換えるのは最初のMapのみ
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_Map))
      .Set(OpCodes.Call, CachedMethodInfo.m_BaseMapOrCaravan_Thing)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_MapHeld))
      .Set(OpCodes.Call, CachedMethodInfo.m_MapHeldBaseMapOrCaravan)
      .Instructions();
  }
}

[HarmonyPatch(typeof(ToilFailConditions), nameof(ToilFailConditions.DespawnedOrNull))]
[PatchLevel(Level.Cautious)]
public static class Patch_ToilFailConditions_DespawnedOrNull
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMapOrCaravan_Thing);
  }
}

[HarmonyPatch(typeof(ToilFailConditions), nameof(ToilFailConditions.SelfAndParentsDespawnedOrNull))]
[PatchLevel(Level.Cautious)]
public static class Patch_ToilFailConditions_SelfAndParentsDespawnedOrNull
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_MapHeld, CachedMethodInfo.m_MapHeldBaseMapOrCaravan),
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMapOrCaravan_Thing));
  }
}

[HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.IsForbidden))]
public static class Patch_ForbidUtility_IsForbidden
{
  [ThreadStatic] private static bool working;
  
  [HarmonyPatch([typeof(IntVec3), typeof(Pawn)])]
  [PatchLevel(Level.Safe)]
  public static bool Prefix(IntVec3 c, Pawn pawn, ref bool __result)
  {
    if (working || pawn.CurJob is not { } curJob)
      return true;

    var targetMap = curJob.targetA.IsValid && c == curJob.targetA.Cell ? curJob.targetA.Thing?.MapHeld : null;
    targetMap ??= curJob.targetB.IsValid && c == curJob.targetB.Cell ? curJob.targetB.Thing?.MapHeld : null;
    targetMap ??= curJob.targetC.IsValid && c == curJob.targetC.Cell ? curJob.targetC.Thing?.MapHeld : null;
    targetMap ??= pawn.PawnTargetMap;
    if (targetMap is not null && pawn.Map != targetMap)
    {
      __result = c.IsForbidden(pawn, targetMap);
      return false;
    }

    return true;
  }
  
  [HarmonyPatch([typeof(Thing), typeof(Pawn)])]
  [PatchLevel(Level.Sensitive)]
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.m_IsForbidden))
      .InsertAndAdvance(CodeInstruction.LoadArgument(0))
      .SetOperandAndAdvance(CachedMethodInfo.m_CrossMapIsForbidden1)
      .InstructionEnumeration();
  }

  public readonly struct PrefixDisabler : IDisposable
  {
    public PrefixDisabler() => working = true;
    void IDisposable.Dispose() => working = false;
  }
}

[HarmonyPatch(typeof(ForbidUtility), nameof(ForbidUtility.InAllowedArea))]
[PatchLevel(Level.Safe)]
public static class Patch_ForbidUtility_InAllowedArea
{
  public static bool Prefix(IntVec3 c, Pawn forPawn)
  {
    return c.InBounds(forPawn.MapHeld);
  }

  public static void Postfix(IntVec3 c, Pawn forPawn, ref bool __result)
  {
    if (forPawn.IsOnVehicleMapOf(out var vehicle) && vehicle.Spawned && __result)
    {
      var cell = c.ToBaseMapCoord(vehicle);
      if (cell.InBounds(vehicle.Map))
      {
        using var _ = new VirtualTeleporter(forPawn, vehicle.Map, setDepartMap: true);
        __result = InAllowedArea(cell);
      }
    }

    return;

    bool InAllowedArea(IntVec3 c2)
    {
      var effectiveAreaRestrictionInPawnCurrentMap = forPawn.playerSettings?.EffectiveAreaRestrictionInPawnCurrentMap;
      return effectiveAreaRestrictionInPawnCurrentMap is not { TrueCount: > 0 } ||
             effectiveAreaRestrictionInPawnCurrentMap[c2];
    }
  }
}

[HarmonyPatch(typeof(PawnUtility), nameof(PawnUtility.DutyLocation))]
[PatchLevel(Level.Cautious)]
public static class Patch_PawnUtility_DutyLocation
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned),
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
  }
}

//JobDriver_GotoDestMapはnextJobを使ってReservationを行っているので、それを使って解放しなければならない
[HarmonyPatch(typeof(Pawn), nameof(Pawn.ClearReservationsForJob))]
[PatchLevel(Level.Mandatory)]
public static class Patch_Pawn_ClearReservationsForJob
{
  public static void Prefix(ref Job job, Pawn __instance)
  {
    if (job?.def != null && job.GetCachedDriver(__instance) is JobDriver_GotoDestMap gotoDestMap)
    {
      job = gotoDestMap.nextJob;
    }
  }
}

[HarmonyPatch(typeof(TransporterUtility), nameof(TransporterUtility.GetTransportersInGroup))]
[PatchLevel(Level.Safe)]
public static class Patch_TransporterUtility_GetTransportersInGroup
{
  public static void Postfix(int transportersGroup, Map map, List<CompTransporter> outTransporters)
  {
    if (transportersGroup < 0)
    {
      return;
    }

    outTransporters.AddRange(VehiclePawnWithMapCache.AllVehiclesOn(map.BaseMap())
      .SelectMany(vehicle => vehicle.ContainerComps)
      .Where(compTransporter => compTransporter.groupID == transportersGroup));
  }
}

[HarmonyPatch(typeof(ThingOwner), "NotifyAdded")]
[PatchLevel(Level.Safe)]
public static class Patch_ThingOwner_NotifyAdded
{
  public static void Postfix(Thing item, IThingHolder ___owner)
  {
    if (___owner is Pawn_InventoryTracker { pawn: VehiclePawnWithMap vehicle })
    {
      foreach (var container in vehicle.VehicleMap.listerBuildings.allBuildingsColonist.Where(b =>
                 b.HasComp<CompBuildableContainer>()))
      {
        var comp = container.TryGetComp<CompBuildableContainer>();
        comp.Notify_ThingAdded(item);
      }
    }
  }
}

[HarmonyPatch(typeof(ThingOwner), "NotifyAddedAndMergedWith")]
[PatchLevel(Level.Safe)]
public static class Patch_ThingOwner_NotifyAddedAndMergedWith
{
  public static void Postfix(Thing item, IThingHolder ___owner, int mergedCount)
  {
    if (___owner is Pawn_InventoryTracker { pawn: VehiclePawnWithMap vehicle })
    {
      foreach (var container in vehicle.VehicleMap.listerBuildings.allBuildingsColonist.Where(b =>
                 b.HasComp<CompBuildableContainer>()))
      {
        var comp = container.TryGetComp<CompBuildableContainer>();
        comp.Notify_ThingAddedAndMergedWith(item, mergedCount);
      }
    }
  }
}

[HarmonyPatch(typeof(JobDriver_Ingest), nameof(JobDriver_Ingest.ModifyCarriedThingDrawPosWorker))]
[PatchLevel(Level.Safe)]
public static class Patch_JobDriver_Ingest_ModifyCarriedThingDrawPosWorker
{
  public static void Postfix(ref Vector3 drawPos, Pawn pawn, bool __result)
  {
    if (__result && pawn.IsOnNonFocusedVehicleMapOf(out var vehicle))
    {
      drawPos = drawPos.ToBaseMapCoord(vehicle).WithY(drawPos.y);
    }
  }
}

//FoodDeliverはtargetCのセルに向かってStartPathしてるのでtargetB（囚人）とのマップの違いをチェックしてそのマップに行く必要がある
[HarmonyPatch(typeof(JobDriver_FoodDeliver), "MakeNewToils")]
[PatchLevel(Level.Safe)]
public static class Patch_JobDriver_FoodDeliver_MakeNewToils
{
  public static IEnumerable<Toil> Postfix(IEnumerable<Toil> values, Job ___job)
  {
    var found = false;
    foreach (var toil in values)
    {
      if (toil.debugName == "MakeNewToils" && !found)
      {
        found = true;
        toil.AddPreInitAction(() =>
        {
          if (___job.targetB.HasThing && toil.actor.Map != ___job.targetB.Thing.MapHeld &&
              toil.actor.CanReach(___job.targetB, PathEndMode.Touch, Danger.Deadly, false, false,
                TraverseMode.ByPawn, ___job.targetB.Thing.MapHeld, out var exitSpot, out var enterSpot,
                out var spotsQueue))
          {
            JobAcrossMapsUtility.StartGotoDestMapJob(toil.actor, exitSpot, enterSpot, spotsQueue);
          }
        });
      }

      yield return toil;
    }
  }
}

//billGiverRootCell.GetRegion(pawn.Map, RegionType.Set_Passable); -> billGiverRootCell.GetRegion(billGiver.Map, RegionType.Set_Passable);
[HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestIngredientsHelper")]
[PatchLevel(Level.Sensitive)]
public static class Patch_WorkGiver_DoBill_TryFindBestIngredientsHelper
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var codes = instructions.ToList();
    var pos = codes.FindIndex(c => c.Calls(CachedMethodInfo.g_Thing_Map));
    codes.InsertRange(pos,
    [
      new CodeInstruction(OpCodes.Pop),
      CodeInstruction.LoadArgument(4)
    ]);
    return codes.MethodReplacer(CachedMethodInfo.m_BreadthFirstTraverse,
      CachedMethodInfo.m_BreadthFirstTraverseAcrossMaps);
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_WorkGiver_DoBill_TryFindBestIngredientsHelper_Predicate
{
  private static MethodBase TargetMethod()
  {
    return AccessTools.FindIncludingInnerTypes(typeof(WorkGiver_DoBill),
      t => t.GetDeclaredMethods().FirstOrDefault(m => m.Name == "<TryFindBestIngredientsHelper>b__0"));
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMap);
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_WorkGiver_ConstructDeliverResources_ResourceDeliverJobFor_Delegate
{
  private static MethodBase TargetMethod()
  {
    Type[] fields = [typeof(Thing)];
    Type[] args = [typeof(Thing)];
    return AccessTools.FindIncludingInnerTypes(typeof(WorkGiver_ConstructDeliverResources), t =>
    {
      if (!t.GetDeclaredFields().Select(f => f.FieldType).SequenceEqual(fields)) return null;
      return t.GetDeclaredMethods().FirstOrDefault(m =>
      {
        return m.GetParameters().Select(p => p.ParameterType).SequenceEqual(args) &&
               m.Name.Contains("<ResourceDeliverJobFor>");
      });
    });
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMap);
  }
}

[HarmonyPatch(typeof(PhysicalInteractionReservationManager), nameof(PhysicalInteractionReservationManager.IsReserved))]
[PatchLevel(Level.Safe)]
public static class Patch_PhysicalInteractionReservationManager_IsReserved
{
  public static void Prefix(ref PhysicalInteractionReservationManager __instance, LocalTargetInfo target)
  {
    if (target.Thing?.MapHeld is { } thingMap && thingMap.physicalInteractionReservationManager != __instance)
      __instance = thingMap.physicalInteractionReservationManager;
  }
}

[HarmonyPatch(typeof(PhysicalInteractionReservationManager), nameof(PhysicalInteractionReservationManager.IsReservedBy))]
[PatchLevel(Level.Safe)]
public static class Patch_PhysicalInteractionReservationManager_IsReservedBy
{
  public static void Prefix(ref PhysicalInteractionReservationManager __instance, Pawn claimant, LocalTargetInfo target)
  {
    var targetMap = target.Thing?.MapHeld;
    if (targetMap is null && claimant.CurJob?.globalTarget.Cell == target.Cell)
      targetMap = claimant.CurJob.globalTarget.Map;
    if (targetMap is not null && targetMap.physicalInteractionReservationManager != __instance)
      __instance = targetMap.physicalInteractionReservationManager;
  }
}

[HarmonyPatch(typeof(FireUtility), nameof(FireUtility.ContainsStaticFire))]
[PatchLevel(Level.Safe)]
public static class Patch_FireUtility_ContainsStaticFire
{
  public static void Prefix(IntVec3 c, ref Map map)
  {
    if (!c.InBounds(map))
      map = map.GroundMap;
  }
}

[HarmonyPatch(typeof(WanderUtility), nameof(WanderUtility.GetColonyWanderRoot))]
[PatchLevel(Level.Cautious)]
public static class Patch_WanderUtility_GetColonyWanderRoot
{
  public static List<Pawn> FreeColonistsSpawned(MapPawns instance) =>
    Patch_MapPawns_FreeHumanlikesSpawnedOfFaction.FreeHumanlikesSpawnedOfFaction(instance, Faction.OfPlayer);

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      AccessTools.PropertyGetter(typeof(MapPawns), nameof(MapPawns.FreeColonistsSpawned)),
      ((Delegate)FreeColonistsSpawned).Method);
  }
}

[HarmonyPatch(typeof(Reachability), nameof(Reachability.ClearCache))]
[PatchLevel(Level.Sensitive)]
public static class Patch_Reachability_ClearCache
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(
        CodeMatch.Calls(AccessTools.Method(typeof(ReachabilityCache), nameof(ReachabilityCache.Clear))))
      .InsertAfter(
        CodeInstruction.LoadArgument(0),
        CodeInstruction.LoadField(typeof(Reachability), "map"),
        new CodeInstruction(OpCodes.Ldc_I4_0),
        ((Action<Map, bool>)CrossMapReachabilityCache.ClearCacheFor).Method.CallInstruction)
      .InstructionEnumeration();
  }
}

[HarmonyPatch(typeof(Region), nameof(Region.Notify_AreaChanged))]
[PatchLevel(Level.Safe)]
public static class Patch_Region_Notify_AreaChanged
{
  public static void Postfix(Area a)
  {
    if (a is Area_Allowed)
    {
      CrossMapReachabilityCache.ClearCacheFor(a.Map);
    }
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_PaintUtility_FindNearbyDyes
{
  private static IEnumerable<MethodBase> TargetMethods()
  {
    yield return AccessTools.Method(typeof(PaintUtility), nameof(PaintUtility.FindNearbyDyes));
    yield return AccessTools.Method(typeof(WorkGiver_PaintBuilding), "ShouldPaintThing");
    yield return AccessTools.Method(typeof(WorkGiver_PaintFloor), "ShouldPaintCell");
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MakeThingsOfDefCrossMap()
      .InstructionEnumeration();
  }
}

[HarmonyPatch]
[PatchLevel(Level.Cautious)]
public static class Patch_ChildcareUtility_CanHaulBaby
{
  private static IEnumerable<MethodBase> TargetMethods()
  {
    yield return AccessTools.Method(typeof(ChildcareUtility), nameof(ChildcareUtility.CanHaulBaby));
    yield return AccessTools.Method(typeof(ChildcareUtility), nameof(ChildcareUtility.CanHaulToMom));
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMapOrCaravan_Thing),
      (CachedMethodInfo.g_Thing_MapHeld, CachedMethodInfo.m_MapHeldBaseMapOrCaravan));
  }
}

[HarmonyPatch(typeof(ChildcareUtility), nameof(ChildcareUtility.FindUnsafeBaby))]
[PatchLevel(Level.Cautious)]
public static class Patch_ChildcareUtility_FindUnsafeBaby
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_MapHeld, CachedMethodInfo.m_MapHeldBaseMap);
  }
}

[HarmonyPatch(typeof(JoyGiver_SocialRelax), "TryFindChairNear")]
[PatchLevel(Level.Cautious)]
public static class Patch_JoyGiver_SocialRelax_TryFindChairNear
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var m_GetEdifice = AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetEdifice));
    var m_GetEdificeSafe = AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetEdificeSafe));
    return instructions.MethodReplacer(m_GetEdifice, m_GetEdificeSafe);
  }
}

[HarmonyPatch]
[PatchLevel(Level.Sensitive)]
public static class Patch_LordJob_Joinable_Gathering_VoluntaryJoinPriorityFor
{
  private static IEnumerable<MethodBase> TargetMethods()
  {
    return typeof(LordJob_Joinable_Gathering).AllSubclassesNonAbstract()
      .Select(t => AccessTools.DeclaredMethod(t, nameof(LordJob_Joinable_Gathering.VoluntaryJoinPriorityFor)))
      .Where(m =>
      {
        if (m is null) return false;
        return PatchHelper.ReadMethodBodyWrapper(m).Any(i =>
          CachedMethodInfo.m_IsForbidden.Equals(i.Value));
      });
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    foreach (var instruction in instructions)
    {
      if (instruction.Calls(CachedMethodInfo.m_IsForbidden))
      {
        yield return CodeInstruction.LoadArgument(0);
        yield return new CodeInstruction(OpCodes.Callvirt,
          AccessTools.PropertyGetter(typeof(LordJob), nameof(LordJob.Map)));
        yield return new CodeInstruction(OpCodes.Call, CachedMethodInfo.m_CrossMapIsForbidden2);
      }
      else yield return instruction;
    }
  }
}

[HarmonyPatch(typeof(LordJob_Ritual), nameof(LordJob_Ritual.IsParticipating))]
[PatchLevel(Level.Cautious)]
public static class Patch_LordJob_Ritual_IsParticipating
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_MapHeld, CachedMethodInfo.m_LordMapOrMapHeld);
  }
}

[HarmonyPatch(typeof(RitualOutcomeComp_ParticipantCount), nameof(RitualOutcomeComp_ParticipantCount.Tick))]
[PatchLevel(Level.Sensitive)]
public static class Patch_RitualOutcomeComp_ParticipantCount_Tick
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_MapHeld, CachedMethodInfo.m_LordMapOrMapHeld);
  }
}

// マップ端から18マス以内にritualTargetがある時エラーが起きるはず。これバニラバグじゃない？
[HarmonyPatch(typeof(RitualOutcomeComp_BuildingsPresent), "CountAvailable")]
[PatchLevel(Level.Sensitive)]
public static class Patch_RitualOutcomeComp_BuildingsPresent_CountAvailable
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(((Delegate)default(CellRect).GetEnumerator).Method))
      .Insert(
        new CodeInstruction(OpCodes.Dup),
        CodeInstruction.LoadArgument(2, true),
        CachedMethodInfo.g_TargetInfo_Map.CallInstruction,
        CachedMethodInfo.m_CellRect_ClipInsideMap.CallInstruction,
        new CodeInstruction(OpCodes.Pop))
      .InstructionEnumeration();
  }
}

[HarmonyPatch]
[PatchLevel(Level.Safe)]
public static class Patch_JobGiver_Lord_TryGiveJob
{
  private static IEnumerable<MethodBase> TargetMethods()
  {
    yield return AccessTools.Method(typeof(JobGiver_SpectateDutySpectateRect), "TryGiveJob");
    yield return AccessTools.Method(typeof(JobGiver_GotoTravelDestination), "TryGiveJob");
  }

  public static void Prefix(Pawn pawn, ref VirtualTeleporter? __state)
  {
    var mapHeld = pawn.MapHeld;
    var lordMap = pawn.GetLord()?.Map;
    if (mapHeld is not null && lordMap is not null && mapHeld != lordMap)
    {
      __state = new VirtualTeleporter(pawn, lordMap, setDepartMap: true);
    }
  }

  public static void Finalizer(Pawn pawn, VirtualTeleporter? __state, ref Job __result)
  {
    if (__state is not null)
    {
      if (__result is not null &&
          pawn.CanReach(__result.targetA, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn,
            pawn.Map, out var exitSpot, out var enterSpot, out var spotsQueue))
        __result = JobAcrossMapsUtility.GotoDestMapJob(pawn, exitSpot, enterSpot, spotsQueue, __result);
      __state.Value.Dispose();
    }
  }
}

[HarmonyPatch(typeof(RitualStage), nameof(RitualStage.GetPawnPosition))]
[PatchLevel(Level.Safe)]
public static class Patch_RitualStage_GetPawnPosition
{
  public static void Prefix(Pawn pawn, LordJob_Ritual ritual, ref VirtualTeleporter? __state)
  {
    if (pawn.Map != ritual.Map)
    {
      __state = new VirtualTeleporter(pawn, ritual.Map);
    }
  }

  public static void Finalizer(ref VirtualTeleporter? __state)
  {
    __state?.Dispose();
  }
}

[HarmonyPatch(typeof(SocialInteractionUtility), nameof(SocialInteractionUtility.BestInteractableCell))]
[PatchLevel(Level.Safe)]
public static class Patch_SocialInteractionUtility_BestInteractableCell
{
  public static void Prefix(Pawn actor, Pawn targetPawn, ref VirtualTeleporter? __state)
  {
    if (actor.Map != targetPawn.Map)
    {
      __state = new VirtualTeleporter(actor, targetPawn.Map, actor.PositionOnAnotherThingMap(targetPawn), true);
    }
  }

  public static void Finalizer(ref VirtualTeleporter? __state)
  {
    __state?.Dispose();
  }
}