using RimWorld;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal class Test_Fish(VehicleGroup group) : CrossMapWorkGiverTestBase(group)
{
  private IntVec3 cell;
  private Zone_Fishing zone;
  private TerrainDef terrain;

  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("Fish");

  public override void SetUp()
  {
    base.SetUp();
    var map = GroundMap;
    zone = new Zone_Fishing(map.zoneManager);
    map.zoneManager.RegisterZone(zone);
    cell = FromRUCorner(map, 4);
    zone.AddCell(cell);
    terrain = cell.GetTerrain(map);
    map.terrainGrid.SetTerrain(cell, TerrainDefOf.WaterShallow);
    cell.GetWaterBody(map).Population = 200;
  }

  public override void TearDown()
  {
    zone.Delete();
    zone = null;
    GroundMap.terrainGrid.SetTerrain(cell, terrain);
    base.TearDown();
  }
}
