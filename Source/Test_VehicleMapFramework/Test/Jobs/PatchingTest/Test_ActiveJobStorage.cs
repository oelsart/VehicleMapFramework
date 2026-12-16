using System.Collections;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using UnityEngine.Assertions;
using Vehicles.Tests;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_ActiveJobStorage : IGenericTest
{
  public MapVehicleGroup Group { get; set; }
  private IGenericTest This => this;

  [OneTimeSetUp]
  public void SetUpGroup()
  {
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), drivers = 1, disableThread = false
    });
    TestUtils.ForceSpawn(Group.vehicle);
  }

  [OneTimeTearDown]
  public void TearDownGroup() => This.DisposeGroup();

  [Test]
  [TestCase(true, true)]
  [TestCase(false, false)]
  [TestCase(true, false)]
  [TestCase(false, true)]
  public IEnumerator NewHaulJobIgnoresPreviousJobsTargetMap(bool pawnInVehicle, bool destinationInVehicle)
  {
    var pawn = This.Pawn;
    var vehicleMap = This.VehicleMap;
    var groundMap = This.Map;
    var pawnMap = pawnInVehicle ? vehicleMap : groundMap;
    var destinationMap = destinationInVehicle ? vehicleMap : groundMap;
    var previousTargetMap = destinationInVehicle ? groundMap : vehicleMap;
    var groundCell = This.Vehicle.Position + IntVec3.East * 4;
    var destination = destinationInVehicle ? vehicleMap.Center : groundCell;
    var pawnCell = (pawnInVehicle ? vehicleMap.Center : groundCell) + IntVec3.West;
    var item = ThingMaker.MakeThing(ThingDefOf.WoodLog);
    using var itemScope = new ScopeEntity(item);
    var zone = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, destinationMap.zoneManager);
    destinationMap.zoneManager.RegisterZone(zone);
    zone.AddCell(destination);
    try
    {
      GenSpawn.Spawn(pawn, pawnCell, pawnMap);
      GenSpawn.Spawn(item, pawnCell + IntVec3.South, pawnMap);
      var previousJob = JobMaker.MakeJob(JobDefOf.Wait);
      pawn.jobs.StartJob(previousJob, JobCondition.InterruptForced);
      previousJob.globalTarget = new GlobalTargetInfo(previousTargetMap.Center, previousTargetMap);
      pawn.RemoveTargetInfo();
      Assert.IsNull(pawn.TargetMap);
      Assert.AreEqual(previousTargetMap, pawn.CurJob.globalTarget.Map);

      Expect.IsTrue(StoreUtility.IsGoodStoreCell(pawnCell, pawnMap, item, pawn, pawn.Faction),
        "Storage-cell validation must still accept suitable cells outside stockpiles");
      if (destinationMap != pawnMap)
        pawn.TargetInfo = new TargetInfo(destination, destinationMap);
      var haulJob = HaulAIUtility.HaulToCellStorageJob(pawn, item, destination, false);
      Assert.IsNotNull(haulJob);
      Assert.IsTrue(haulJob.count > 0);
      pawn.jobs.StartJob(haulJob, JobCondition.InterruptForced);
      yield return pawn.WaitUntilIdle();
      Expect.AreEqual(destinationMap, item.Map, "The item should be hauled to the storage map");
      Expect.AreEqual(destination, item.Position, "The item should be hauled to the selected stockpile");
    }
    finally
    {
      Test_WorkGivers.ClearPawnState(pawn);
      if (pawn.Spawned) pawn.DeSpawn();
      zone.Delete();
      CrossMapReachabilityCache.ClearCache();
    }
  }
}
