using RimWorld;

namespace VehicleMapFramework;

[DefOf]
public static class MapVehicleEventDefOf
{
  public static MapVehicleEventDef RecacheDrawPos;
  
  static MapVehicleEventDefOf()
  {
    DefOfHelper.EnsureInitializedInCtor(typeof(MapVehicleEventDefOf));
  }
}