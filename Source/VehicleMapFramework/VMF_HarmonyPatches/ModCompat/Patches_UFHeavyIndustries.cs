using System.Collections;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Verse;
using Waylith.Injection;
using static VehicleMapFramework.ModCompat.UFHeavyIndustries;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
internal static class Patches_UFHeavyIndustries
{
	static Patches_UFHeavyIndustries()
	{
		if (UFHeavyIndustries.Active)
		{
			VMF_Harmony.PatchCategory(PatchCategories.UFHeavyIndustries);
		}
	}
	
  private sealed class ShieldTransform
  {
    public Vector3 position;
    public float angle;
    public bool nonFocused;
    public bool initialized;
    public bool refreshing;
  }

  extension(VehiclePawnWithMap vehicle)
  {
    private extern ref Dictionary<int, ShieldTransform> ShieldTransformsField { [InjectedField] get; }
  }

  internal static bool InterceptBombardment(Bombardment bombardment, Bombardment.BombardmentProjectile projectile)
  {
    using var scope = FocusMapScope.FocusMapUnsafe(bombardment.Map.BaseMap());
    return !BombardmentIntercept(projectile.targetCell, bombardment.Map, bombardment.instigator, DamageDefOf.Bomb);
  }

  internal static bool HasShieldDevices(Map map)
  {
    var grid = map.GetComponent(ShieldGridType)
               ?? throw new InvalidOperationException($"ShieldGrid is missing from map {map}.");
    return (bool)ShieldGridHasDevices(grid);
  }

  internal static Map ProjectileShieldMap(Thing projectile)
  {
    return ReferenceEquals(ProjectileInterceptors.CurrentPrefix, UFHeavyIndustries.ProjectileInterceptor) &&
           ReferenceEquals(ProjectileInterceptors.CurrentPrefixProjectile, projectile)
      ? projectile.TargetMapOrMap
      : projectile.Map;
  }

  internal static void RefreshShieldPositions(MapComponent grid, IDictionary groups)
  {
    if (!grid.map.IsVehicleMapOf(out var vehicle) || !vehicle.Spawned || groups.Count == 0)
      return;

    var transforms = vehicle.ShieldTransformsField ??= [];
    if (!transforms.TryGetValue(grid.map.uniqueID, out var transform))
    {
      foreach (var mapId in transforms.Keys.ToArray())
      {
        if (!Find.Maps.Any(map => map.uniqueID == mapId))
          transforms.Remove(mapId);
      }
      transforms.Add(grid.map.uniqueID, transform = new ShieldTransform());
    }
    var position = vehicle.cachedDrawPos;
    var angle = vehicle.FullAngle;
    var nonFocused = grid.map.IsNonFocusedVehicleMap;
    if (transform.refreshing || transform.initialized && transform.position == position &&
        Mathf.Approximately(transform.angle, angle) && transform.nonFocused == nonFocused)
      return;

    transform.refreshing = true;
    try
    {
      grid.map.GetCachedMapComponent<VehiclePawnWithMapCache>().ForceResetDrawPosCache();
      foreach (var network in groups.Values)
      {
        // Rebuild geometry without advancing the shield's tick or recharge.
        UpdateShieldNetwork(network, Params<(bool, bool, bool, object)>.Get((false, false, true, null)));
        ReindexShieldNetwork(grid, SingleParam.Get(network));
      }

      transform.position = position;
      transform.angle = angle;
      transform.nonFocused = nonFocused;
      transform.initialized = true;
    }
    finally
    {
      transform.refreshing = false;
    }
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.ShieldGrid", "MapComponentTick")]
[PatchLevel(Level.Safe)]
public static class Patch_DeflectorShields_ShieldGrid_MapComponentTick
{
  public static void Prefix(MapComponent __instance, IDictionary ___groups)
  {
    Patches_UFHeavyIndustries.RefreshShieldPositions(__instance, ___groups);
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.ShieldGrid", "PrepareCoverageQueries")]
[PatchLevel(Level.Safe)]
public static class Patch_DeflectorShields_ShieldGrid_PrepareCoverageQueries
{
  public static void Prefix(MapComponent __instance, IDictionary ___groups)
  {
    Patches_UFHeavyIndustries.RefreshShieldPositions(__instance, ___groups);
  }
}

// ECT版Building_TurretGunHasSpeed特有のコードに対するパッチ
[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("ECT.Building_TurretGunHasSpeed", "DrawAt")]
[PatchLevel(Level.Sensitive)]
public static class Patch_Building_TurretGunHasSpeed_DrawAt
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions, generator)
      .NonFocusedMapVehicleForThing(out var vehicle)
      .AddAltitudeFor(vehicle)
      .Instructions();
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("ECT.Verb_ShootWithOffset", "BaseTryCastShot")]
[PatchLevel(Level.Cautious)]
public static class Patch_Verb_ShootWithOffsetECT_BaseTryCastShot
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned),
      (CachedMethodInfo.g_Thing_Position, CachedMethodInfo.m_PositionOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.ProjectileInterception", "Prefix")]
public static class Patch_DeflectorShields_ProjectileInterception_Prefix
{
  [PatchLevel(Level.Safe)]
  public static void Prefix([HarmonyArgument(0)] Projectile projectile, out int? __state)
  {
    __state = null;
    if (!ReferenceEquals(ProjectileInterceptors.CurrentPrefix, UFHeavyIndustries.ProjectileInterceptor) ||
        !ReferenceEquals(ProjectileInterceptors.CurrentPrefixProjectile, projectile) ||
        projectile.TargetMapOrMap != Find.CurrentMap || projectile.Map == Find.CurrentMap)
      return;

    __state = Current.Game.currentMapIndex;
    Current.Game.currentMapIndex = (sbyte)projectile.Map.Index;
  }

  [PatchLevel(Level.Safe)]
  public static void Finalizer(int? __state)
  {
    if (__state is { } index)
      Current.Game.currentMapIndex = (sbyte)index;
  }

  [PatchLevel(Level.Cautious)]
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_Map))
      .Set(OpCodes.Call, ((Func<Thing, Map>)Patches_UFHeavyIndustries.ProjectileShieldMap).Method)
      .Instructions();
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.OverheadLandingInterception", "Prefix")]
public static class Patch_DeflectorShields_OverheadLandingInterception_Prefix
{
  [ThreadStatic]
  private static bool checkingVehicleMaps;

  private static Map ShieldMap(Thing projectile)
  {
    return checkingVehicleMaps ? projectile.TargetMapOrMap : projectile.Map;
  }

  [PatchLevel(Level.Safe)]
  public static bool Prefix([HarmonyArgument(0)] Projectile projectile, ref bool __result)
  {
    if (checkingVehicleMaps || !projectile.Spawned || !projectile.def.projectile.flyOverhead)
      return true;

    using var scope = FocusMapScope.FocusMapUnsafe(projectile.Map);
    checkingVehicleMaps = true;
    try
    {
      foreach (var vehicle in VehiclePawnWithMapCache.AllVehiclesOnAsReadOnlySpan(projectile.Map))
      {
        if (!Patches_UFHeavyIndustries.HasShieldDevices(vehicle.VehicleMap))
          continue;
        var target = projectile.TargetInfo;
        projectile.TargetMap = vehicle.VehicleMap;
        try
        {
          if (!OverheadIntercept(projectile))
          {
            __result = false;
            return false;
          }
        }
        finally
        {
          projectile.TargetInfo = target;
        }
      }
    }
    finally
    {
      checkingVehicleMaps = false;
    }
    return true;
  }

  [PatchLevel(Level.Cautious)]
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(CachedMethodInfo.g_Thing_Map))
      .Set(OpCodes.Call, ((Func<Thing, Map>)ShieldMap).Method)
      .Instructions();
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.BeamInterception", "Trace")]
[PatchLevel(Level.Safe)]
public static class Patch_DeflectorShields_BeamInterception_Trace
{
  [ThreadStatic]
  private static bool checkingVehicleMaps;

  public static void Postfix(Map map, Faction source, Vector3 start, Vector3 end, IntVec3 nativeHit,
    ref Vector3 contact, object[] __args, ref bool __result)
  {
    if (checkingVehicleMaps || map.IsVehicleMapOf(out _))
      return;

    using var scope = FocusMapScope.FocusMapUnsafe(map);
    checkingVehicleMaps = true;
    try
    {
      var bestDistance = __result ? (start - contact).sqrMagnitude : float.MaxValue;
      foreach (var vehicle in VehiclePawnWithMapCache.AllVehiclesOnAsReadOnlySpan(map))
      {
        if (!Patches_UFHeavyIndustries.HasShieldDevices(vehicle.VehicleMap))
          continue;
        var args = Params<(Map, Faction, Vector3, Vector3, IntVec3, object, Vector3)>.Get(
          (vehicle.VehicleMap, source, start, end, IntVec3.Invalid, null, Vector3.zero));
        if (!(bool)TraceBeam(null, args))
          continue;

        var vehicleContact = (Vector3)args[6];
        var distance = (start - vehicleContact).sqrMagnitude;
        if (distance >= bestDistance || IsBehindNativeHit(map, start, end, nativeHit, vehicleContact))
          continue;

        bestDistance = distance;
        __args[5] = args[5];
        contact = vehicleContact;
        // Harmony copies __args back after the postfix, including the named ref argument.
        __args[6] = contact;
        __result = true;
      }
    }
    finally
    {
      checkingVehicleMaps = false;
    }
  }

  private static bool IsBehindNativeHit(Map map, Vector3 start, Vector3 end, IntVec3 nativeHit, Vector3 contact)
  {
    if (!nativeHit.IsValid || !nativeHit.InBounds(map) || nativeHit.CanBeSeenOverFast(map))
      return false;
    return (end.x < start.x ? contact.x <= nativeHit.x + 1 : contact.x >= nativeHit.x) &&
           (end.z < start.z ? contact.z <= nativeHit.z + 1 : contact.z >= nativeHit.z);
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.InstantBeamInterception", "Intercept")]
[PatchLevel(Level.Cautious)]
public static class Patch_DeflectorShields_InstantBeamInterception
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
      (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned));
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.SweepBeamInterception", "ResolveShot")]
[PatchLevel(Level.Cautious)]
public static class Patch_DeflectorShields_SweepBeamInterception
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing);
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.BombardmentInterception", "TryIntercept")]
[PatchLevel(Level.Cautious)]
public static class Patch_DeflectorShields_BombardmentInterception
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(
      ((Func<IntVec3, Map, bool>)GenGrid.InBounds).Method,
      ((Func<IntVec3, Map, bool>)InBoundsOnBaseMap).Method);
  }

  private static bool InBoundsOnBaseMap(IntVec3 cell, Map map)
  {
    return cell.InBounds(map.BaseMap());
  }
}
