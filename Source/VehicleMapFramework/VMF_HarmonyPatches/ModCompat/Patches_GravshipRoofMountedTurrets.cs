using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
internal static class Patches_GravshipRoofMountedTurrets
{
  static Patches_GravshipRoofMountedTurrets()
  {
    if (GravshipRoofMountedTurrets.Active)
    {
      VMF_Harmony.PatchCategory(PatchCategories.GravshipRoofMountedTurrets);
    }
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.Verb_TryFindShootLineFromTo_Patch", "Prefix")]
[PatchLevel(Level.Cautious)]
public static class Patch_Verb_TryFindShootLineFromTo_Prefix
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.m_OccupiedRect, CachedMethodInfo.m_MovedOccupiedRect),
      (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretUtility", "ShipTransparentLineOfSightToThing")]
[PatchLevel(Level.Cautious)]
public static class Patch_RoofTurretUtility_ShipTransparentLineOfSightToThing
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned),
      (CachedMethodInfo.m_OccupiedRect, CachedMethodInfo.m_MovedOccupiedRect));
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretUtility", "ShipTransparentLineOfSight")]
[PatchLevel(Level.Cautious)]
public static class Patch_RoofTurretUtility_ShipTransparentLineOfSight
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      CachedMethodInfo.m_CanBeSeenOverFast, CachedMethodInfo.m_CanBeSeenOverOnVehicleFast);
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretUtility", "CanTargetThing")]
[PatchLevel(Level.Safe)]
public static class Patch_RoofTurretUtility_CanTargetThing
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned);
  }
}


[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretUtility", "CanTargetCell")]
[PatchLevel(Level.Safe)]
public static class Patch_RoofTurretUtility_CanTargetCell
{
	public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
	{
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
	}
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretUtility", "IsSubstructureCell")]
[PatchLevel(Level.Safe)]
public static class Patch_RoofTurretUtility_IsSubstructureCell
{
  public static void Postfix(IntVec3 pos, Map map, ref bool __result)
  {
    if (!__result && pos.TryGetVehicleMap(map, out var vehicle))
    {
      var posOnVehicleMap = pos.ToVehicleMapCoord(vehicle);
      if (!posOnVehicleMap.InBounds(vehicle.VehicleMap))
        return;
      __result = vehicle.VehicleMap.terrainGrid.FoundationAt(posOnVehicleMap) is { IsSubstructure: true };
    }
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.RoofTurretCombat", "IsValidRoofTarget")]
[PatchLevel(Level.Safe)]
public static class Patch_RoofTurretCombat_IsValidRoofTarget
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.Projectile_Launch_Patch", "Prefix")]
[PatchLevel(Level.Mandatory)]
public static class Patch_Projectile_Launch_Patch_Prefix
{
  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch("BTD.RoofTurrets.AttackTargetFinder_CanSee_Patch", "Postfix")]
[PatchLevel(Level.Mandatory)]
public static class Patch_AttackTargetFinder_CanSee_Patch
{
  [MethodImpl(MethodImplOptions.NoInlining)]
  [HarmonyReversePatch]
  public static void CanSeePostfix(Thing seer, Thing target, ref bool __result)
  {
    _ = Transpiler(null);
    throw new NotImplementedException();
    
    IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
      return instructions.MethodReplacer(
        (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
        (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
    }
  }
}

[HarmonyPatchCategory(PatchCategories.GravshipRoofMountedTurrets)]
[HarmonyPatch(typeof(AttackTargetFinderOnVehicle), nameof(AttackTargetFinderOnVehicle.CanSee))]
[PatchLevel(Level.Safe)]
public static class Patch_AttackTargetFinderOnVehicle_CanSee
{
  public static void Postfix(Thing seer, Thing target, ref bool __result)
  {
    Patch_AttackTargetFinder_CanSee_Patch.CanSeePostfix(seer, target, ref __result);
  }
}

