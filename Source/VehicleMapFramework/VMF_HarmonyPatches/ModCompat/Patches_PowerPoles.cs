using System.Reflection;
using HarmonyLib;
using RimWorld;
using SmashTools;
using UnityEngine;
using Verse;
using static VehicleMapFramework.ModCompat.PowerPoles;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
internal static class Patches_PowerPoles
{
  static Patches_PowerPoles()
  {
    if (PowerPoles.Active)
    {
      VMF_Harmony.PatchCategory(PatchCategories.PowerPoles);
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PowerPoles)]
[HarmonyPatch("RimForge.Buildings.Building_LongDistanceCabled", "UponLinkAdded")]
[PatchLevel(Level.Safe)]
public static class Patch_Building_LongDistanceCabled_UponLinkAdded
{
  public static void Postfix(Building __instance, Building to, bool isOwner)
  {
    if (isOwner && LongEventHandler.ShouldWaitForEvent)
    {
      LongEventHandler.ExecuteWhenFinished(AddEvent);
      return;
    }

    AddEvent();
    return;

    void AddEvent()
    {
      if (isOwner && __instance.IsOnNonFocusedVehicleMapOf(out var vehicle) &&
          to.def.thingClass.SameOrSubclassOf(Building_LongDistanceCabled))
      {
        vehicle.AddEvent(MapVehicleEventDefOf.RecacheDrawPos,
          () => GeneratePointsAsync(__instance, Params<(object, object)>.Get((__instance, to))),
          HashCode.Combine(__instance, to).ToString());
      }
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PowerPoles)]
[HarmonyPatch("RimForge.Buildings.Building_LongDistanceCabled", "UponLinkRemoved")]
[PatchLevel(Level.Safe)]
public static class Patch_Building_LongDistanceCabled_UponLinkRemoved
{
  public static void Postfix(Building __instance, Building from, bool isOwner)
  {
    if (isOwner && __instance.IsOnNonFocusedVehicleMapOf(out var vehicle) &&
        from.def.thingClass.SameOrSubclassOf(Building_LongDistanceCabled))
    {
      vehicle.RemoveEvent(MapVehicleEventDefOf.RecacheDrawPos, HashCode.Combine(__instance, from).ToString());
    }
  }
}

[HarmonyPatchCategory(PatchCategories.PowerPoles)]
[HarmonyPatch]
[PatchLevel(Level.Cautious)]
public static class Patch_CompPowerPole_GetFlatConnectionPoint
{
  public static IEnumerable<MethodBase> TargetMethods()
  {
    return Building_LongDistanceCabled.AllSubclasses()
      .Select(t => AccessTools.DeclaredMethod(t, "GetFlatConnectionPoint"))
      .Where(m => m != null);
  }

  public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return instructions.MethodReplacer(CachedMethodInfo.g_Thing_Rotation, CachedMethodInfo.m_BaseRotation);
  }

  public static void Postfix(Thing __instance, ref Vector2 __result)
  {
    if (__instance.IsOnVehicleMapOf(out var vehicle))
    {
      __result = Ext_Math.RotatePoint(__result.ToVector3(), __instance.DrawPos, -vehicle.ExtraAngle).ToVector2();
    }
  }
}

// TODO 1.8: Remove
[HarmonyPatchCategory(PatchCategories.PowerPoles)]
[HarmonyPatch("RimForge.Buildings.Building_LongDistancePower", "Power", MethodType.Getter)]
[PatchLevel(Level.Mandatory)]
public static class Patch_Building_LongDistancePower_Power
{
  public static void Postfix(ThingWithComps __instance, ref CompPower __result)
  {
    __result ??= __instance.GetComp<CompPowerTrader>();
  }
}
