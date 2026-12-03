using RimWorld;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal class Test_BuildRoofs(VehicleGroup group) : CrossMapWorkGiverTestBase(group)
{

  private IntVec3 cell;

  private Thing wall;

  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("BuildRoofs");

  public override void SetUp()
  {
    base.SetUp();
    wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
    cell = FromRUCorner(GroundMap, 3);
    GenSpawn.Spawn(wall, cell, GroundMap);
    GroundMap.areaManager.BuildRoof[cell] = true;
  }

  public override void TearDown()
  {
    var map = GroundMap;
    base.TearDown();
    map.areaManager.BuildRoof[cell] = false;
    map.roofGrid.SetRoof(wall.Position, null);
    wall.Destroy();
    wall = null;
  }
}
