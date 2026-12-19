using HarmonyLib;
using RimWorld;
using System.Reflection.Emit;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[HarmonyPatch(typeof(JoyGiver), "GetSearchSet")]
[PatchLevel(Level.Safe)]
public static class Patch_JoyGiver_GetSearchSet
{
  private static bool working;
  private static readonly List<Thing> tmpCandidates = [];
  private static readonly Action<JoyGiver, Pawn, List<Thing>> GetSearchSet =
    AccessTools.MethodDelegate<Action<JoyGiver, Pawn, List<Thing>>>(
      AccessTools.Method(typeof(JoyGiver), "GetSearchSet"));
  
  private static bool Prepare() => VehicleMapFramework.Settings is { joyPatches: true };
  
  public static void Postfix(JoyGiver __instance, Pawn pawn, List<Thing> outCandidates)
  {
    if (working) return;

    working = true;
    try
    {
      foreach (var map in pawn.Map.BaseMapAndVehicleMaps(false))
      {
        using var _ = new VirtualTeleporter(pawn, map);
        GetSearchSet(__instance, pawn, tmpCandidates);
        outCandidates.AddRange(tmpCandidates);
        tmpCandidates.Clear();
      }
    }
    finally
    {
      working = false;
    }
  }
}

[HarmonyPatch(typeof(JobGiver_GetJoy), "TryGiveJobFromJoyGiverDefDirect")]
[PatchLevel(Level.Safe)]
public static class Patch_JobGiver_GetJoy_TryGiveJobFromJoyGiverDefDirect
{
  private static bool Prepare() => VehicleMapFramework.Settings is { joyPatches: true };
  
  public static void Postfix(Pawn pawn, Job __result)
  {
    var thingMap = __result?.targetA.Thing?.MapHeld;
    if (thingMap != null && thingMap != pawn.Map &&
        !__result.targetB.HasThing)
    {
      // CanReserveSittableOrSpotのパッチはTargetMapしか考慮できないため、Jobではなくpawnにセットしておく
      pawn.TargetInfo = new TargetInfo(__result.targetB.Cell, thingMap);
    }
  }
}

[HarmonyPatch(typeof(JoyGiver_InteractBuilding), nameof(JoyGiver_InteractBuilding.TryGiveJob))]
[PatchLevel(Level.Sensitive)]
public static class Patch_JoyGiver_InteractBuilding_TryGiveJob
{
  private static bool Prepare() => VehicleMapFramework.Settings is { joyPatches: true };

  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
  {
    var calls = CodeMatch.Calls(AccessTools.Method(typeof(JoyGiver_InteractBuilding), "TryGivePlayJob"));
    return PatchHelper.CreateCodeMatcherFast(instructions, generator)
      .MatchStartForward(CodeMatch.IsLdarg(0), CodeMatch.IsLdarg(1), CodeMatch.IsLdloc(), calls)
      .DeclareLocal(typeof(VirtualTeleporter), out var teleporter)
      .InsertAndAdvance(
        CodeInstruction.LoadArgument(1),
        CodeInstruction.LoadLocal(0),
        ((Delegate)TeleportToTargetMap).Method.CallInstruction,
        new CodeInstruction(OpCodes.Stloc, teleporter))
      .WrapInTryFinally<Job>(
        [calls],
        out var result,
        new CodeInstruction(OpCodes.Ldloca, teleporter),
        new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(VirtualTeleporter), nameof(IDisposable.Dispose))))
      .Insert(new CodeInstruction(OpCodes.Ldloc_S, result))
      .Instructions();
  }

  private static VirtualTeleporter TeleportToTargetMap(Pawn pawn, Thing target)
  {
    var targetMap = target.MapHeld;
    if (targetMap is null || targetMap == pawn.Map || targetMap.GroundMap != pawn.GroundMap)
      return default;

    return new VirtualTeleporter(pawn, targetMap);
  }
}