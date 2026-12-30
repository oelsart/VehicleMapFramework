using CombatExtended;
using HarmonyLib;
using UnityEngine;
using Verse;
using static VehicleMapFramework.MethodInfoCache;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
public static class Patches_CE_EnergyShieldCompat
{
  public const string Namespace = "zhuzi.AdvancedEnergy.Shields.Compatibility";
  public const string ClassFullName = Namespace + ".CombatExtendedCompatibility";
  
  static Patches_CE_EnergyShieldCompat()
  {
    if (EnergyShield.Active)
    {
      VMF_Harmony.PatchCategory(PatchCategories.EnergyShieldCECompat);
      var type = GenTypes.GetTypeInAnyAssembly(ClassFullName, Namespace);
      try
      {
        var m_ShieldZones = AccessTools.Method(type, "ShieldZones");
        var func = AccessTools.MethodDelegate<Func<Thing, IEnumerable<IEnumerable<IntVec3>>>>(m_ShieldZones);
        Patch_BlockerRegistry_ShieldZonesCallback.Callbacks.Add(func);
      }
      catch (Exception ex)
      {
        VMF_Log.Error($"Could not register EnergyShield ShieldZones callback for CE.\n{ex}");
      }

      try
      {
        var m_TryIntercept = AccessTools.Method(type, "TryIntercept");
        var func = AccessTools.MethodDelegate<Func<ProjectileCE, Vector3, Vector3, IntVec3?, bool, bool>>(m_TryIntercept);
        Patch_BlockerRegistry_CheckForCollisionBetweenCallback.Callbacks.Add((projectile, _, _) =>
          projectile.def.projectile.flyOverhead &&
          func(projectile, projectile.LastPos, projectile.ExactPosition, null, false));
        Patch_BlockerRegistry_CheckCellForCollisionCallback.Callbacks.Add((projectile, cell, _) =>
          func(projectile, projectile.LastPos, projectile.ExactPosition, cell, false));
        Patch_BlockerRegistry_ImpactSomethingCallback.Callbacks.Add((projectile, _) =>
          func(projectile, projectile.LastPos, projectile.ExactPosition, null, true));
      }
      catch (Exception ex)
      {
        VMF_Log.Error($"Could not register EnergyShield TryIntercept callback for CE.\n{ex}");
      }
    }
  }
}

[HarmonyPatchCategory(PatchCategories.EnergyShieldCECompat)]
[HarmonyPatch(Patches_CE_EnergyShieldCompat.ClassFullName, "FindShield")]
[PatchLevel(Level.Cautious)]
public static class Patch_CombatExtendedCompatibility_FindShield
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Map, CachedMethodInfo.m_TargetMapOrMap);
  }
}
