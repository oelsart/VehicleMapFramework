using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Vehicles.World;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[HarmonyPatch(typeof(CameraJumper), nameof(CameraJumper.GetWorldTarget))]
[PatchLevel(Level.Safe)]
public static class Patch_CameraJumper_GetWorldTarget
{
  public static void Prefix(ref GlobalTargetInfo target)
  {
    if (target.Thing.IsOnVehicleMapOf(out var vehicle))
    {
      target = vehicle;
    }
  }
}

[HarmonyPatch(typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.MapParentAt))]
[PatchLevel(Level.Sensitive)]
public static class Patch_WorldObjectsHolder_MapParentAt
{
  public static void Postfix(ref MapParent __result, List<MapParent> ___mapParents, PlanetTile tile)
  {
    if (__result is MapParent_Vehicle)
    {
      __result = ___mapParents.FirstOrDefault(p => p.Tile == tile && p is not MapParent_Vehicle);
    }
  }
}

[HarmonyPatch(typeof(Game), nameof(Game.FindMap), typeof(PlanetTile))]
[PatchLevel(Level.Sensitive)]
public static class Patch_Game_FindMap
{
  public static void Postfix(ref Map __result, List<Map> ___maps, PlanetTile tile)
  {
    if (__result.IsVehicleMap)
    {
      __result = ___maps.FirstOrDefault(m => m.Tile == tile && !m.IsVehicleMap);
    }
  }
}

// ワールドマップ上でスポーンしている車両マップがクリックされるのを防止する
[HarmonyPatch(typeof(WorldSelector), nameof(WorldSelector.SelectableObjectsUnderMouse),
  [typeof(bool), typeof(bool)], [ArgumentType.Out, ArgumentType.Out])]
[PatchLevel(Level.Safe)]
public static class Patch_WorldSelector_SelectableObjectsUnderMouse
{
  public static void Postfix(IEnumerable<WorldObject> __result)
  {
    if (__result is List<WorldObject> list)
    {
      list.RemoveAll(w => w is MapParent_Vehicle { vehicle.Spawned: true });
    }
  }
}

[HarmonyPatch(typeof(Selector), nameof(Selector.SelectorOnGUI_BeforeMainTabs))]
[PatchLevel(Level.Safe)]
public static class Patch_Selector_SelectorOnGUI_BeforeMainTabs
{
  private static readonly AccessTools.FieldRef<WorldCameraDriver, float> desiredAltitude =
    AccessTools.FieldRefAccess<WorldCameraDriver, float>("desiredAltitude");

  public static void Postfix(Selector __instance)
  {
    if (Event.current.type == EventType.MouseDown && Event.current.button == 1 &&
        Event.current.shift &&
        Find.CurrentMap.IsVehicleMapOf(out var vehicle) &&
        vehicle.ParentHolder is VehicleCaravan { IsPlayerControlled: true } caravan &&
        __instance.SelectedPawns.Empty() &&
        new Rect(Vector2.zero, VehicleMapView.MeshSize).Contains(UI.MouseMapPosition().ToVector2()))
    {
      using (new VehicleMapView.WorldCameraScope(Find.WorldCamera, caravan, true))
      {
        Find.WorldSelector.ClearSelection();
        Find.WorldSelector.Select(caravan, false);
#if !DEV // TODO VF Updates: Ext_Caravans::EnsureWorldGridInitialized will be obsolete in next VF update.
        caravan.EnsureWorldGridInitialized();
#endif
        Find.WorldSelector.WorldSelectorOnGUI();
        Event.current.Use();
      }
    }
  }
}

[HarmonyPatch(typeof(GenWorld), nameof(GenWorld.TileAt))]
[PatchLevel(Level.Safe)]
public static class Patch_GenWorld_TileAt
{
  public static void Prefix()
  {
    if (WorldRendererUtility.DrawingMap && Find.CurrentMap is { IsVehicleMap: true })
    {
      Find.WorldCamera?.gameObject.SetActive(true);
    }
  }
}