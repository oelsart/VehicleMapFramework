using System.Collections;
using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using UnityEngine.Assertions;
using Vehicles.Tests;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test.JobGivers;

[TestFixture(TestType.Playing)]
internal sealed class Test_IngestSittingSpot : IGenericTest
{
  public MapVehicleGroup Group { get; set; }

  private IGenericTest This => this;
  private readonly Harmony observer = new("VehicleMapFramework.Test.IngestSittingSpot");
  private static Pawn observedPawn;
  private static Thing observedChair;
  private static int chairChecks;
  private static int spotSearches;
  private static IntVec3 selectedCell;
  private static bool chairCheckResult;
  private static IntVec3 reservedCell;
  private static bool executingJob;
  private static int executionSpotSearches;
  private static IntVec3 executionSelectedCell;

  [OneTimeSetUp]
  public void OneTimeSetUp()
  {
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), drivers = 1, disableThread = false
    });
    TestUtils.ForceSpawn(Group.vehicle);
    observer.Patch(((Delegate)Toils_Ingest.TryFindFreeSittingSpotOnThing).Method,
      prefix: ((Delegate)ObserveChair).Method,
      postfix: ((Delegate)ObserveChairResult).Method);
    observer.Patch(((Delegate)Toils_Ingest.TryFindChairOrSpot).Method,
      postfix: ((Delegate)ObserveSpot).Method);
    observer.Patch(((Func<Pawn, IntVec3, Thing, bool, bool>)ReservationUtility.CanReserveSittableOrSpot).Method,
      prefix: ((Delegate)ObserveReservation).Method);
  }

  [OneTimeTearDown]
  public void OneTimeTearDown()
  {
    observer.UnpatchAll(observer.Id);
    This.DisposeGroup();
  }

  private static void ObserveChair(Thing t, Pawn pawn)
  {
    if (pawn == observedPawn && t == observedChair)
    {
      chairChecks++;
    }
  }

  private static void ObserveChairResult(Thing t, Pawn pawn, bool __result)
  {
    if (pawn == observedPawn && t == observedChair)
      chairCheckResult = __result;
  }

  private static void ObserveSpot(Pawn pawn, IntVec3 cell)
  {
    if (pawn != observedPawn) return;
    spotSearches++;
    selectedCell = cell;
    if (executingJob)
    {
      executionSpotSearches++;
      executionSelectedCell = cell;
    }
  }

  private static void ObserveReservation(Pawn pawn, IntVec3 exactSittingPos)
  {
    if (pawn == observedPawn && exactSittingPos == observedChair.Position)
    {
      reservedCell = exactSittingPos;
    }
  }

  [Test]
  [TestCase(true, false, true)]
  [TestCase(false, true, false)]
  [TestCase(true, true, true)]
  [TestCase(false, false, false)]
  [TestCase(true, false, false)]
  [TestCase(false, true, true)]
  public IEnumerator HungryPawnFindsFoodAndChair(bool pawnInVehicle, bool chairInVehicle, bool foodInVehicle)
  {
    var pawn = This.Pawn;
    var groundMap = This.Map;
    var vehicleMap = This.VehicleMap;
    var pawnMap = pawnInVehicle ? vehicleMap : groundMap;
    var chairMap = chairInVehicle ? vehicleMap : groundMap;
    var foodMap = foodInVehicle ? vehicleMap : groundMap;
    var groundCell = This.Vehicle.Position + IntVec3.East * 4;
    var vehicleCell = vehicleMap.Center;
    var chairCell = chairInVehicle ? vehicleCell : groundCell;
    var pawnCell = pawnInVehicle ? vehicleCell + IntVec3.West : groundCell + IntVec3.West;
    var foodCell = foodInVehicle ? vehicleCell + IntVec3.South : groundCell + IntVec3.South;
    var chair = ThingMaker.MakeThing(ThingDef.Named("DiningChair"), ThingDefOf.WoodLog);
    var table = ThingMaker.MakeThing(ThingDef.Named("Table2x2c"), ThingDefOf.WoodLog);
    var food = ThingMaker.MakeThing(ThingDefOf.MealSimple);
    using var chairScope = new ScopeEntity(chair);
    using var tableScope = new ScopeEntity(table);
    using var foodScope = new ScopeEntity(food);
    var oldFoodLevel = pawn.needs.food.CurLevel;
    try
    {
      Assert.IsTrue(groundCell.InBounds(groundMap));
      Assert.IsTrue(vehicleMap.cellIndices.CellToIndex(groundCell) >= vehicleMap.cellIndices.NumGridCells);
      chair.SetFaction(Faction.OfPlayer);
      table.SetFaction(Faction.OfPlayer);
      var spawnedChair = GenSpawn.Spawn(chair, chairCell, chairMap);
      var spawnedTable = GenSpawn.Spawn(table, chairCell + IntVec3.East, chairMap);
      var spawnedFood = GenSpawn.Spawn(food, foodCell, foodMap);
      var spawnedPawn = GenSpawn.Spawn(pawn, pawnCell, pawnMap);
      Assert.IsNotNull(spawnedChair);
      Assert.IsNotNull(spawnedTable);
      Assert.IsNotNull(spawnedFood);
      Assert.IsNotNull(spawnedPawn);
      Assert.IsNull(pawn.CurJob);
      Assert.IsNull(pawn.TargetMap);
      pawn.needs.food.CurLevel = 0.1f;
      var chairReachable = CrossMapReachabilityUtility.CanReach(pawnMap, pawnCell, chair, PathEndMode.OnCell,
        TraverseParms.For(pawn), chairMap);
      Assert.IsTrue(chairReachable, "The test chair must be reachable.");
      Assert.IsFalse(chair.Position.Fogged(chairMap), "The test chair must be visible.");
      var foundChair = GenClosest.ClosestThingReachable(pawnCell, pawnMap,
        ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial), PathEndMode.OnCell, TraverseParms.For(pawn),
        32f, t => t == chair);
      Assert.AreEqual(chair, foundChair, "The chair must be found by the food job's building search.");

      observedPawn = pawn;
      observedChair = chair;
      chairChecks = 0;
      spotSearches = 0;
      selectedCell = IntVec3.Invalid;
      chairCheckResult = false;
      reservedCell = IntVec3.Invalid;
      executingJob = false;
      executionSpotSearches = 0;
      executionSelectedCell = IntVec3.Invalid;
      var result = new JobGiver_GetFood { forceScanWholeMap = true }.TryIssueJobPackage(pawn, default);
      Assert.IsNotNull(result.Job, "A hungry pawn should find the meal.");
      var job = result.Job.ActualJob(pawn);
      Assert.IsNotNull(job);
      Expect.AreEqual(JobDefOf.Ingest, job.def, "JobDef");
      Expect.AreEqual(food, job.targetA.Thing, "Food target");
      Expect.AreEqual(pawnMap, pawn.Map, "Pawn map after job search");

      Expect.IsTrue(spotSearches > 0, "The food job must search for a sitting spot.");
      Assert.IsTrue(chairChecks > 0, $"The food job did not inspect the test chair. TargetMap: {pawn.TargetMap}");
      Expect.AreEqual(chairCell, reservedCell, "The food job must check the chair reservation");
      Expect.AreEqual(pawnMap, pawn.Map, "Pawn map after chair search");
      var searchFoundFreeChair = chairCheckResult;
      var searchSelectedCell = selectedCell;

      var foodLevelBeforeEating = pawn.needs.food.CurLevel;
      executingJob = true;
      pawn.jobs.StartJob(result.Job, JobCondition.InterruptForced);
      Expect.AreEqual(job.def, pawn.NextJobOrCurJob?.def, "The food job should start");
      yield return pawn.WaitUntilIdle();
      Expect.IsTrue(food.Destroyed, "The meal should be consumed");
      Expect.GreaterThan(pawn.needs.food.CurLevel, foodLevelBeforeEating, "Eating should restore food level");
      Expect.IsTrue(executionSpotSearches > 0, "The ingest job must search for a sitting spot");
      Expect.AreEqual(chairCell, executionSelectedCell, "Sitting cell selected by the ingest job");
      Expect.IsTrue(searchFoundFreeChair, "Chair must have a free sitting spot");
      Expect.AreEqual(chairCell, searchSelectedCell, "Sitting cell selected by the food job");
    }
    finally
    {
      observedPawn = null;
      observedChair = null;
      executingJob = false;
      Test_WorkGivers.ClearPawnState(pawn);
      pawn.needs.food.CurLevel = oldFoodLevel;
      if (pawn.Spawned)
        pawn.DeSpawn();
      CrossMapReachabilityCache.ClearCache();
    }
  }
}
