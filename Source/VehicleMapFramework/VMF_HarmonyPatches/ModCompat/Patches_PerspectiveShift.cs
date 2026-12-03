using System.Reflection.Emit;
using HarmonyLib;
using SmashTools;
using UnityEngine;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
internal static class Patches_PerspectiveShift
{
  static Patches_PerspectiveShift()
  {
    if (PerspectiveShift)
    {
      VMF_Harmony.PatchCategory(PatchCategories.PerspectiveShift);
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.State", "OnGUI")]
[PatchLevel(Level.Sensitive)]
public static class Patch_State_OnGUI
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    CodeInstruction[] code = [new(OpCodes.Call, CachedMethodInfo.m_BaseMapOrCaravan_Map)];
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Find_CurrentMap))
      .Repeat(matcher => matcher.InsertAndAdvance(code).InsertAfter(code).Advance())
      .InstructionEnumeration();
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "UpdatePhysics")]
[PatchLevel(Level.Sensitive)]
public static class Patch_Avatar_UpdatePhysics
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Find_CurrentMap))
      .InsertAndAdvance(CachedMethodInfo.m_BaseMapOrCaravan_Map.CallInstruction)
      .InsertAfter(CachedMethodInfo.m_BaseMapOrCaravan_Map.CallInstruction)
      .InstructionEnumeration();
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "UpdateCamera")]
[PatchLevel(Level.Sensitive)]
public static class Patch_Avatar_UpdateCamera
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
  {
    CodeInstruction[] code = [new(OpCodes.Call, CachedMethodInfo.m_BaseMapOrCaravan_Map)];
    var matcher = PatchHelper.CreateCodeMatcherFast(instructions, generator);
    matcher
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Find_CurrentMap))
      .Repeat(matcher2 => matcher2.InsertAndAdvance(code).InsertAfter(code).Advance())
      .Reset()
      .MatchEndForward(
        CodeMatch.Calls(AccessTools.Method(typeof(Vector3?), nameof(Nullable<>.GetValueOrDefault))),
        new CodeMatch(OpCodes.Stloc_2));
    var code2 = CodeInstruction.LoadArgument(0).MoveLabelsFrom(matcher.Instruction);
    return matcher
      .CreateLabel(out var label)
      .DeclareLocal(typeof(VehiclePawnWithMap), out var vehicle)
      .Insert(
        code2,
        new CodeInstruction(OpCodes.Ldfld, AccessTools.Field("PerspectiveShift.Avatar:pawn")),
        new CodeInstruction(OpCodes.Ldloca_S, vehicle),
        new CodeInstruction(OpCodes.Call, CachedMethodInfo.m_IsOnNonFocusedVehicleMapOf),
        new CodeInstruction(OpCodes.Brfalse_S, label),
        new CodeInstruction(OpCodes.Ldloc_S, vehicle),
        new CodeInstruction(OpCodes.Call, CachedMethodInfo.m_ToBaseMapCoord2))
      .InstructionEnumeration();
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "UpdateInput")]
[PatchLevel(Level.Safe)]
public static class Patch_Avatar_UpdateInput
{
  public static void Postfix(ref Vector3 ___moveInput, Pawn ___pawn)
  {
    if (___pawn.IsOnNonFocusedVehicleMapOf(out var vehicle))
    {
      ___moveInput = ___moveInput.RotatedBy(-vehicle.FullAngle);
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "ProcessMovement")]
[PatchLevel(Level.Safe)]
public static class Patch_Avatar_ProcessMovement
{
  private static CompVehicleEnterSpot compVehicleEnterSpot;

  private static readonly AccessTools.FieldRef<PawnTweener, Vector3> tweenedPos =
    AccessTools.FieldRefAccess<PawnTweener, Vector3>("tweenedPos");

  public static bool Prefix(Vector3 ___moveInput, ref Vector3? ___physicsPosition, ref IntVec3 ___prevCell, Pawn ___pawn)
  {
    if (___pawn.Map is null || ___physicsPosition is null)
    {
      return true;
    }

    ___pawn.IsOnVehicleMapOf(out var vehicle);
    if (compVehicleEnterSpot is not null)
    {
      if (compVehicleEnterSpot.parent is { Spawned: false } ||
          ___pawn.Position != compVehicleEnterSpot.parent.Position ||
          compVehicleEnterSpot is not { AvailableAccessSpot: { IsValid: true } accessSpot })
      {
        compVehicleEnterSpot = null;
        return true;
      }
      if (___moveInput != Vector3.zero)
      {
        var drawPosA = ___pawn.DrawPos;
        var drawPosB = accessSpot.CenterVector3OnGroundMap;
        var drawPosC = compVehicleEnterSpot.parent.DrawPos;
        var line = drawPosB - drawPosA;
        var pathLength = line.MagnitudeHorizontal();
        var totalLengthSquared = (drawPosC - drawPosB).MagnitudeHorizontalSquared();
        if (totalLengthSquared < pathLength * pathLength)
        {
          compVehicleEnterSpot = null;
          return true;
        }

        var normalized = new Vector3(line.x / pathLength, 0f, line.z / pathLength);
        if (vehicle is not null)
        {
          normalized = normalized.RotatedBy(vehicle.FullAngle);
        }

        //ジップラインの先端から登る場合は遅くなるわな
        var back = Vector3.Dot(normalized, ___moveInput) < 0f;
        var moveDistance = compVehicleEnterSpot.MovePerTick(___pawn);
        if (back) moveDistance *= -1f;

        ___physicsPosition += normalized * moveDistance;
        if ((drawPosC - drawPosA).MagnitudeHorizontalSquared() > totalLengthSquared)
        {
          RespawnPawn(___pawn, accessSpot.Cell, accessSpot.Map, out ___prevCell);
          ___physicsPosition = ___physicsPosition.Value
            .ToThingBaseMapCoord(compVehicleEnterSpot.parent);
          if (accessSpot.Map.IsNonFocusedVehicleMapOf(out var vehicle2))
            ___physicsPosition = ___physicsPosition.Value.ToVehicleMapCoord(vehicle2);
          tweenedPos(___pawn.Drawer.tweener) = ___physicsPosition.Value;
          compVehicleEnterSpot = null;
        }
      }
      return false;
    }

    foreach (var thing in ___pawn.Position.GetThingList(___pawn.Map))
    {
      var comp = thing.TryGetComp<CompVehicleEnterSpot>();
      if (comp is { AvailableAccessSpot: { IsValid: true } accessSpot2 })
      {
        var centerVector3 = accessSpot2.CenterVector3OnGroundMap;
        if ((centerVector3 - ___pawn.DrawPos).MagnitudeHorizontalSquared() <
            (centerVector3 - comp.parent.DrawPos).MagnitudeHorizontalSquared())
        {
          compVehicleEnterSpot = comp;
          return true;
        }
      }
    }

    if (___moveInput == Vector3.zero)
    {
      if (!___physicsPosition.Value.ToIntVec3().WalkableBy(___pawn.Map, ___pawn))
      {
        ___pawn.pather.TryRecoverFromUnwalkablePosition(false);
        ___physicsPosition = ___pawn.Position.ToVector3Shifted();
        return false;
      }
      return true;
    }
    switch (vehicle)
    {
      case { Spawned: true } when vehicle.CachedWalkableMapEdgeCells.Keys.Contains(___pawn.Position):
      {
        var baseMapCoord = ___physicsPosition.Value.ToBaseMapCoord(vehicle);
        var baseMapMove = ___moveInput.RotatedBy(vehicle.FullAngle);
        var moveToTentative = baseMapCoord + baseMapMove / 2f;
        if (moveToTentative.TryGetVehicleMap(vehicle, VehicleMapFlag.None))
        {
          if (!___physicsPosition.Value.ToIntVec3().WalkableBy(___pawn.Map, ___pawn))
          {
            ___pawn.pather.TryRecoverFromUnwalkablePosition(false);
            ___physicsPosition = ___pawn.Position.ToVector3Shifted();
          }
          return true;
        }
        var groundMap = vehicle.Map;
        var ticks = ___pawn.TicksPerMoveCardinal * 4f;
        if (!___pawn.Position.GetThingList(vehicle.VehicleMap)
              .Any(t => t.TryGetComp<CompVehicleEnterSpot>(out var comp2) && comp2 is not CompZipline))
          ticks *= 2f;
        var offset = Time.deltaTime * (60f / ticks) * baseMapMove;

        var moveTo = baseMapCoord + offset;
        var moveToCell = moveTo.ToIntVec3();
        if (!moveToCell.InBounds(groundMap)) return true;

        var thingList = moveToCell.GetThingList(groundMap);
        var containsVehicle = false;
        for (var i = 0; i < thingList.Count; i++)
        {
          if (thingList[i] == vehicle)
          {
            containsVehicle = true;
            break;
          }
        }
        if (containsVehicle)
        {
          ___physicsPosition += Time.deltaTime * (60f / ticks) * ___moveInput;
          var rot = Rot8.FromAngle(___moveInput.AngleFlat());
          if (vehicle.Rotation.IsHorizontal) rot = rot.RotForVehicleDraw();
          ___pawn.Rotation = rot;
          if (___pawn.Position.TryGetFirstThing<Building_VehicleRamp>(vehicle.VehicleMap, out var ramp))
          {
            ramp.StartManualOpenBy(___pawn);
          }
          return false;
        }
        if (moveToCell.Walkable(groundMap))
        {
          RespawnPawn(___pawn, moveToCell, groundMap, out ___prevCell);
          ___physicsPosition = moveTo;
          tweenedPos(___pawn.Drawer.tweener) = ___physicsPosition.Value;
          return false;
        }
        break;
      }
      case null:
      {
        var moveTo = ___physicsPosition.Value + ___moveInput;
        var moveToCell = moveTo.ToIntVec3();
        if (moveToCell.InBounds(___pawn.Map) && moveToCell.TryGetFirstThing(___pawn.Map, out vehicle))
        {
          var vehicleMapCoord = moveTo.ToVehicleMapCoord(vehicle);
          var intVec3 = vehicleMapCoord.ToIntVec3();
          var edgeCell = moveToCell.ClosestEdgeCell(vehicle);
          if (!edgeCell.IsValid) return true;
          var ticks = ___pawn.TicksPerMoveCardinal * 4f;
          if (edgeCell.AdjacentTo8WayOrInside(intVec3))
          {
            if (edgeCell.GetDoor(vehicle.VehicleMap) is { } door && door.PawnCanOpen(___pawn))
            {
              door.StartManualOpenBy(___pawn);
            }
            if (edgeCell.TryGetFirstThing<Building_VehicleRamp>(vehicle.VehicleMap, out var ramp))
            {
              ramp.StartManualOpenBy(___pawn);
            }

            if (!edgeCell.GetThingList(vehicle.VehicleMap)
                  .Any(t => t.TryGetComp<CompVehicleEnterSpot>(out var comp2) && comp2 is not CompZipline))
              ticks *= 2f;
          }

          var offset = Time.deltaTime * (60f / ticks) * ___moveInput;
          ___physicsPosition += offset;
          ___pawn.Rotation = Rot8.FromAngle(___moveInput.AngleFlat());

          if (___physicsPosition.Value.TryGetVehicleMap(vehicle, VehicleMapFlag.None))
          {
            var vehicleMapCoord2 = ___physicsPosition.Value.ToVehicleMapCoord(vehicle);
            var cell = vehicleMapCoord2.ToIntVec3();
            if (cell.Walkable(vehicle.VehicleMap))
            {
              RespawnPawn(___pawn, cell, vehicle.VehicleMap, out ___prevCell);
              ___physicsPosition = vehicleMapCoord2;
              tweenedPos(___pawn.Drawer.tweener) = ___physicsPosition.Value;
              return false;
            }

            ___physicsPosition -= offset;
          }

          return false;
        }
        break;
      }
    }

    return true;

    static void RespawnPawn(Pawn pawn, IntVec3 cell, Map map, out IntVec3 prevCell)
    {
      pawn.DeSpawnWithoutJobClear();
      GenSpawn.Spawn(pawn, cell, map);
      prevCell = IntVec3.Invalid;
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "RotateTowardsMouse")]
[PatchLevel(Level.Cautious)]
public static class Patch_Avatar_RotateTowardsMouse
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMap);
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "HandleLeftClickInt")]
[PatchLevel(Level.Safe)]
public static class Patch_Avatar_HandleLeftClickInt
{
  public static void Prefix(Pawn ___pawn, ref (VirtualTeleporter?, FocusVehicleScope?) __state)
  {
    if (!___pawn.Spawned) return;
    var mouseMapPosition = UI.MouseMapPosition();
    var currentMap = Find.CurrentMap;
    var map = mouseMapPosition.TryGetVehicleMap(currentMap, out var vehicle, VehicleMapFlag.ExpandableCells)
      ? vehicle.VehicleMap
      : currentMap;

    var mousePositionLocal = vehicle is not null ? mouseMapPosition.ToVehicleMapCoord(vehicle) : mouseMapPosition;
    if (vehicle is not null)
    {
      var localPos = mousePositionLocal.ToIntVec3();
      if (!mousePositionLocal.InBounds(map) ||
          vehicle.ImpassableCellGrid[localPos] &&
          localPos.GetThingList(map).Empty() &&
          localPos.GetZone(map) is null)
      {
        vehicle = null;
        map = currentMap;
      }
    }
    
    if (___pawn.Map != map)
    {
      var pos = ___pawn.PositionOnBaseMap;
      if (vehicle is not null)
      {
        if (!mousePositionLocal.InBounds(vehicle.VehicleMap))
        {
          return; // 外のポーンから車両マップ外のクリック時エラーが出るのを防止
        }
        pos = pos.ToVehicleMapCoord(vehicle);
      }
      __state.Item1 = new VirtualTeleporter(___pawn, map, pos, true);
    }

    if (vehicle is not null)
    {
      __state.Item2 = new FocusVehicleScope(vehicle);
      GenUIOnVehicle.vehicleForSelector = vehicle;
    }
  }

  public static void Finalizer(Pawn ___pawn, (VirtualTeleporter?, FocusVehicleScope?) __state)
  {
    __state.Item1?.Dispose();
    __state.Item2?.Dispose();
    GenUIOnVehicle.vehicleForSelector = null;
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "DrawReticle")]
[PatchLevel(Level.Cautious)]
public static class Patch_Avatar_DrawReticle
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing);
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "GetBestTarget")]
[PatchLevel(Level.Cautious)]
public static class Patch_Avatar_GetBestTarget
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_Map))
      .Set(OpCodes.Call, CachedMethodInfo.m_BaseMap_Thing)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.m_GetThingList))
      .SetOperandAndAdvance(CachedMethodInfo.m_GetThingListAcrossMaps)
      .Insert(((Delegate)RemoveMapVehicles).Method.CallInstruction)
      .InstructionEnumeration();
  }

  private static List<Thing> RemoveMapVehicles(List<Thing> list)
  {
    list.RemoveAll(t => t is VehiclePawnWithMap);
    return list;
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "HandleFiring")]
[PatchLevel(Level.Sensitive)]
public static class Patch_Avatar_HandleFiring
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.Avatar", "MouseOverJobTarget")]
[PatchLevel(Level.Safe)]
public static class Patch_Avatar_MouseOverJobTarget
{
  public static void Prefix(Pawn ___pawn, ref FocusVehicleScope? __state)
  {
    if (___pawn.IsOnNonFocusedVehicleMapOf(out var vehicle))
      __state = new FocusVehicleScope(vehicle);
  }
  
  public static void Finalizer(FocusVehicleScope? __state) => __state?.Dispose();
}

[HarmonyPatchCategory(PatchCategories.PerspectiveShift)]
[HarmonyPatch("PerspectiveShift.PSFishingUtility", "TryGetFishingSpot")]
[PatchLevel(Level.Safe)]
public static class Patch_PSFishingUtility_TryGetFishingSpot
{
  public static void Prefix(Pawn pawn, IntVec3 cell, ref VirtualTeleporter? __state)
  {
    var targetMap = pawn?.TargetInfo.Map;
    if (targetMap is not null && pawn.Map != targetMap && pawn.TargetInfo.Cell == cell)
    {
      __state = new VirtualTeleporter(pawn, targetMap, setDepartMap: true);
    }
  }

  public static void Finalizer(Pawn pawn, IntVec3 standCell, VirtualTeleporter? __state, bool __result)
  {
    if (__state is not null)
    {
      if (__result)
      {
        pawn.TargetInfo = new TargetInfo(standCell, pawn.Map);
      }
      __state.Value.Dispose();
    }
  }
}