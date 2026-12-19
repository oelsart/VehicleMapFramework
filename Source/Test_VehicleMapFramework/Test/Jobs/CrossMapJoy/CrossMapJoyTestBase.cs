using System.Collections;
using DevTools.Testing;
using RimWorld;
using UnityEngine.Assertions;
using VehicleMapFramework.VMF_HarmonyPatches;
using Vehicles.Tests;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

[TestCategory("CrossMapJoy")]
internal abstract class CrossMapJoyTestBase : IGenericTest
{
  public MapVehicleGroup Group { get; set; }

  protected IGenericTest Context => this;
  protected abstract string JoyName { get; }
  private readonly List<Thing> additionalThings = [];

  [OneTimeSetUp]
  protected void SetUpFixture()
  {
    VMF_Harmony.DynamicPatchAllNow(Level.All);
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(12, 12), drivers = 1, disableThread = false
    });
    TestUtils.ForceSpawn(Context.Vehicle);
    MakePawnPerfect(Context.Pawn);
  }

  [OneTimeTearDown]
  protected void TearDownFixture() => Context.DisposeGroup();

  [TearDown]
  protected void TearDown()
  {
    var pawn = Context.Pawn;
    Test_WorkGivers.ClearPawnState(pawn);
    if (pawn.Spawned)
      pawn.DeSpawn();
    foreach (var thing in additionalThings)
    {
      if (!thing.Destroyed)
        thing.Destroy();
    }
    additionalThings.Clear();
    CrossMapReachabilityCache.ClearCache();
  }

  protected virtual void PrepareTarget(Thing target) { }

  protected virtual IEnumerator VerifyAfterArrival(Pawn pawn, Thing target)
  {
    var joyJob = pawn.NextJobOrCurJob?.def;
    var joyBefore = pawn.needs.joy.CurLevel;
    using (new TimeSpeedScope(TimeSpeed.Ultrafast))
    {
      var deadline = Find.TickManager.TicksGame + 2500;
      var frames = 0;
      while (pawn.needs.joy.CurLevel <= joyBefore && pawn.NextJobOrCurJob?.def == joyJob &&
             Find.TickManager.TicksGame < deadline && frames++ < 10000)
        yield return null;
    }

    Expect.GreaterThan(pawn.needs.joy.CurLevel, joyBefore, $"{JoyName} must increase joy");
  }

  protected void AddChair(Thing target, int distance)
  {
    var chair = ThingMaker.MakeThing(ThingDef.Named("DiningChair"), ThingDefOf.WoodLog);
    additionalThings.Add(chair);
    chair.SetFaction(Faction.OfPlayer);
    var spawned = GenSpawn.Spawn(chair, target.Position + IntVec3.South * distance, target.Map, Rot4.North);
    Assert.IsNotNull(spawned);
  }

  [Test]
  [TestCase(false)]
  [TestCase(true)]
  protected IEnumerator JoyTargetOnOtherMap_IsSelectedAndReached(bool pawnInVehicle)
  {
    var pawn = Context.Pawn;
    var pawnMap = pawnInVehicle ? Context.VehicleMap : Context.Map;
    var targetMap = pawnInVehicle ? Context.Map : Context.VehicleMap;
    var groundCell = Context.Vehicle.Position + IntVec3.East * 9;
    var targetCell = pawnInVehicle ? groundCell : Context.VehicleMap.Center;
    var pawnCell = pawnInVehicle ? Context.VehicleMap.Center : groundCell;
    var joyDef = DefDatabase<JoyGiverDef>.GetNamed(JoyName);
    var thingDef = joyDef.thingDefs[0];
    var target = ThingMaker.MakeThing(thingDef, thingDef.MadeFromStuff ? ThingDefOf.WoodLog : null);
    using var targetScope = new ScopeEntity(target);
    try
    {
      if (target.def.category == ThingCategory.Building)
        target.SetFaction(Faction.OfPlayer);
      var spawnedTarget = GenSpawn.Spawn(target, targetCell, targetMap);
      Assert.IsNotNull(spawnedTarget);
      PrepareTarget(target);

      var spawnedPawn = GenSpawn.Spawn(pawn, pawnCell, pawnMap);
      Assert.IsNotNull(spawnedPawn);
      pawn.needs.joy.CurLevel = 0.1f;
      Assert.IsTrue(VehicleMapFramework.Settings.joyPatches, "Cross-map joy search must be enabled.");
      var reachable = pawn.CanReach(target, PathEndMode.Touch, Danger.Deadly, false, false, TraverseMode.ByPawn,
        targetMap, out _, out _, out _);
      Assert.IsTrue(reachable, $"Target must be reachable: {JoyName}, {pawnMap}, {targetMap}");

      var job = new DirectJoyGiver().GetJob(joyDef, pawn);
      Assert.IsNotNull(job, $"No job for {JoyName}; pawnInVehicle={pawnInVehicle}");
      Expect.AreEqual(target, job.targetA.Thing, $"{JoyName} target");
      Expect.AreEqual(pawnMap, pawn.Map, "Searching must not move the pawn");

      var jobDef = job.def;
      pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        var deadline = Find.TickManager.TicksGame + 2500;
        var frames = 0;
        while (pawn.Map != targetMap && Find.TickManager.TicksGame < deadline && frames++ < 10000)
          yield return null;
      }
      Expect.AreEqual(targetMap, pawn.Map, $"{JoyName} must reach the target map");
      Expect.AreEqual(jobDef, pawn.NextJobOrCurJob?.def, $"{JoyName} must remain active after crossing");
      if (pawn.Map == targetMap && pawn.NextJobOrCurJob?.def == jobDef)
        yield return VerifyAfterArrival(pawn, target);
    }
    finally
    {
      if (pawn.Spawned)
        Test_WorkGivers.ClearPawnState(pawn);
    }
  }

  private sealed class DirectJoyGiver : JobGiver_GetJoy
  {
    public Job GetJob(JoyGiverDef def, Pawn pawn) => TryGiveJobFromJoyGiverDefDirect(def, pawn);
  }
}
