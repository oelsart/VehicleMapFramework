using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Vehicles.World;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

// AllInventoryItemsに車両マップの物を含める
[HarmonyPatch(typeof(CaravanInventoryUtility), nameof(CaravanInventoryUtility.AllInventoryItems))]
[HarmonyPriority(Priority.High)]
public static class Patch_CaravanInventoryUtility_AllInventoryItems
{
  [PatchLevel(Level.Mandatory)]
  [HarmonyReversePatch]
  [MethodImpl(MethodImplOptions.NoInlining)]
  public static List<Thing> AllInventoryItems(Caravan caravan) => throw new NotImplementedException();

  [PatchLevel(Level.Safe)]
  public static void Postfix(Caravan caravan, List<Thing> __result)
  {
    if (!VehicleMapFramework.Settings.includeMapThings || caravan is not VehicleCaravan vehicleCaravan) return;
    __result.AddRange(vehicleCaravan.Vehicles.OfType<VehiclePawnWithMap>().Where(v => !v.Destroyed)
      .SelectMany(v => v.VehicleMap.listerThings
        .GetAllThings(t => t.def.category == ThingCategory.Item || t is Pawn { IsSlaveOfColony: true })));
  }
}

[HarmonyPatch(typeof(CaravanInventoryUtility), nameof(CaravanInventoryUtility.GetOwnerOf))]
[PatchLevel(Level.Safe)]
public static class Patch_CaravanInventoryUtility_GetOwnerOf
{
  public static bool Prefix(Thing item, ref Pawn __result)
  {
    if (item.IsOnVehicleMapOf(out var vehicle))
    {
      __result = vehicle;
      return false;
    }

    return true;
  }
}

[HarmonyPatch(typeof(CaravanInventoryUtility), nameof(CaravanInventoryUtility.MoveInventoryToSomeoneElse))]
[PatchLevel(Level.Safe)]
public static class Patch_CaravanInventoryUtility_MoveInventoryToSomeoneElse
{
  public static bool Prefix(Pawn itemOwner, Thing item, List<Pawn> candidates, List<Pawn> ignoreCandidates,
    int numToMove)
  {
    if (item.def.category != ThingCategory.Item || !item.IsOnVehicleMapOf(out var vehicle) || itemOwner != vehicle)
      return true;
    if (numToMove <= 0 || numToMove > item.stackCount)
      return false;

    var recipient = CaravanInventoryUtility.FindPawnToMoveInventoryTo(item, candidates, ignoreCandidates, itemOwner);
    if (recipient is null || recipient.inventory.innerContainer.GetCountCanAccept(item) < numToMove)
      return false;

    var map = item.Map;
    var position = item.Position;
    var moved = item.SplitOff(numToMove);
    if (!recipient.inventory.innerContainer.TryAdd(moved))
    {
      VMF_Log.Error($"Could not add {moved} to {recipient}'s inventory.");
      if (!GenPlace.TryPlaceThing(moved, position, map, ThingPlaceMode.Near))
        VMF_Log.Error($"Could not return {moved} to its vehicle map.");
    }
    return false;
  }
}

[HarmonyPatch(typeof(Caravan_BedsTracker), "GetUsableBeds")]
[PatchLevel(Level.Cautious)]
[HarmonyPriority(Priority.Low)]
public static class Patch_Caravan_BedsTracker_GetUsableBeds
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.m_AllInventoryItems,
      CachedMethodInfo.m_AllInventoryItems_Original);
  }
}

[HarmonyPatch(typeof(Dialog_SplitCaravan), "AddPawnsToTransferables")]
[PatchLevel(Level.Safe)]
public static class Patch_Dialog_SplitCaravan_AddPawnsToTransferables
{
  public static void Postfix(Caravan ___caravan, List<TransferableOneWay> ___transferables)
  {
    if (!VehicleMapFramework.Settings.includeMapThings || ___caravan is not VehicleCaravan caravan) return;
    foreach (var vehicle in caravan.Vehicles.OfType<VehiclePawnWithMap>())
    {
      foreach (var pawn in vehicle.VehicleMap.mapPawns.AllPawnsSpawned)
      {
        if (!pawn.IsSlaveOfColony && CaravanMapTransferUtility.CanTransferPawn(pawn, caravan))
          CaravanMapTransferUtility.AddToTransferables(pawn, ___transferables);
      }
    }
  }
}

[HarmonyPatch(typeof(Dialog_SplitCaravan), "AnyNonDownedColonistLeftInSourceCaravan")]
[PatchLevel(Level.Safe)]
public static class Patch_Dialog_SplitCaravan_AnyNonDownedColonistLeftInSourceCaravan
{
  public static bool Prefix(List<Pawn> pawnsToTransfer, List<TransferableOneWay> ___transferables, ref bool __result)
  {
    __result = ___transferables.Any(t => t.things.Any(thing =>
      thing is Pawn pawn && CaravanUtility.IsOwner(pawn, Faction.OfPlayer) && !pawn.Downed &&
      !pawnsToTransfer.Contains(pawn) &&
      (!pawn.IsOnVehicleMapOf(out var vehicle) || !pawnsToTransfer.Contains(vehicle))));
    return false;
  }
}

[HarmonyPatch(typeof(CaravanEnterMapUtility), "FindNearEdgeCell")]
[PatchLevel(Level.Safe)]
public static class Patch_CaravanEnterMapUtility_FindNearEdgeCell
{
  public static bool Prefix(Map map, Predicate<IntVec3> extraCellValidator, ref IntVec3 __result)
  {
    if (!map.IsVehicleMapOf(out var vehicle)) return true;

    var hostFaction = map.ParentFaction;
    if (VehicleMapCellFinder.TryFindRandomEdgeCellWith(
          x => BaseValidator(x) && (extraCellValidator is null || extraCellValidator(x)) &&
               ((hostFaction is not null && map.reachability.CanReachFactionBase(x, hostFaction)) ||
                (hostFaction is null && map.reachability.CanReachBiggestMapEdgeDistrict(x))), vehicle, out var intVec) ||
        extraCellValidator is not null && VehicleMapCellFinder.TryFindRandomEdgeCellWith(
          x => BaseValidator(x) && extraCellValidator(x), vehicle, out intVec) ||
        VehicleMapCellFinder.TryFindRandomEdgeCellWith(BaseValidator, vehicle, out intVec))
    {
      __result = CellFinder.RandomClosewalkCellNear(intVec, map, 5);
      return false;
    }

    Log.Warning("Could not find any valid edge cell.");
    __result = CellFinder.RandomCell(map);
    return false;

    bool BaseValidator(IntVec3 x) => x.Standable(map);
  }
}