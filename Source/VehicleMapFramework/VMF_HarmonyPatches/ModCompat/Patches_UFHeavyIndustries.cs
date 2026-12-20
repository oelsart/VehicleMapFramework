using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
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
      Patch_Bombardment_TryDoExplosion.Prefixes.Add(InterceptBombardment);
    }
  }

  private static bool InterceptBombardment(Bombardment bombardment, Bombardment.BombardmentProjectile projectile)
  {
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
[PatchLevel(Level.Cautious)]
public static class Patch_DeflectorShields_ProjectileInterception_Prefix
{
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
[PatchLevel(Level.Sensitive)]
public static class Patch_DeflectorShields_InstantBeamInterception
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.IsLdarg(1))
      .ThrowIfInvalid("Could not find the instant beam origin.")
      .Repeat(matcher => matcher.Advance().InsertAndAdvance(
        new CodeInstruction(OpCodes.Ldarg_0),
        ((Delegate)ToBaseMapOrigin).Method.CallInstruction))
      .Instructions()
      .MethodReplacer(
        (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
        (CachedMethodInfo.g_LocalTargetInfo_Cell, CachedMethodInfo.m_CellOnBaseMapSpawned));
  }

  private static Vector3 ToBaseMapOrigin(Vector3 origin, Beam beam)
  {
    return beam.Launcher is { } launcher ? origin.ToThingBaseMapCoord(launcher) : origin;
  }
}

[HarmonyPatchCategory(PatchCategories.UFHeavyIndustries)]
[HarmonyPatch("DeflectorShields.SweepBeamInterception", "ResolveShot")]
[PatchLevel(Level.Sensitive)]
public static class Patch_DeflectorShields_SweepBeamInterception
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    var interpolatedPosition =
      AccessTools.PropertyGetter(typeof(Verb_ShootBeam), nameof(Verb_ShootBeam.InterpolatedPosition))
      ?? throw new MissingMethodException(nameof(Verb_ShootBeam), nameof(Verb_ShootBeam.InterpolatedPosition));
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchEndForward(CodeMatch.IsLdarga(1), CodeMatch.Calls(CachedMethodInfo.m_IntVec3_ToVector3Shifted))
      .ThrowIfInvalid("Could not find the sweep beam source.")
      .Advance()
      .InsertAndAdvance(
        new CodeInstruction(OpCodes.Ldarg_0),
        ((Delegate)ToBaseMapPosition).Method.CallInstruction)
      .MatchEndForward(CodeMatch.IsLdarg(3), CodeMatch.Calls(CachedMethodInfo.m_IntVec3_ToVector3Shifted))
      .ThrowIfInvalid("Could not find the sweep beam hit position.")
      .Advance()
      .InsertAndAdvance(
        new CodeInstruction(OpCodes.Ldarg_0),
        ((Delegate)ToBaseMapPosition).Method.CallInstruction)
      .Start()
      .MatchEndForward(CodeMatch.IsLdarg(3), new CodeMatch(OpCodes.Ldobj, typeof(IntVec3)))
      .ThrowIfInvalid("Could not find the sweep beam hit cell.")
      .Repeat(matcher => matcher.Advance().InsertAndAdvance(
        new CodeInstruction(OpCodes.Ldarg_0),
        ((Delegate)ToBaseMapCell).Method.CallInstruction))
      .Instructions()
      .MethodReplacer(
        (CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_BaseMap_Thing),
        (interpolatedPosition, ((Delegate)InterpolatedPositionOnBaseMap).Method));
  }

  private static Vector3 ToBaseMapPosition(Vector3 position, Verb_ShootBeam verb)
  {
    return position.ToThingBaseMapCoord(verb.Caster);
  }

  private static Vector3 InterpolatedPositionOnBaseMap(Verb_ShootBeam verb)
  {
    return verb.InterpolatedPosition.ToThingBaseMapCoord(verb.Caster);
  }

  private static IntVec3 ToBaseMapCell(IntVec3 cell, Verb_ShootBeam verb)
  {
    return cell.ToBaseMapCoord(verb.Caster.Map);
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
