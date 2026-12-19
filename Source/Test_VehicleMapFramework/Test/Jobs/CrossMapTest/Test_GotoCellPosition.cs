using System.Collections;
using DevTools.Testing;
using RimWorld;
using UnityEngine.Assertions;
using VehicleMapFramework.VMF_HarmonyPatches;
using Vehicles.Tests;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
[TestCategory("CrossMapJobs")]
internal sealed class Test_GotoCellPosition : IGenericTest
{
  private const int GroundOffset = 9;
  private const int PawnOffset = 4;
  private const int TimeoutTicks = 2500;
  private const int MaxFrames = 10000;
  private const int AllocationIterations = 256;

  private enum TargetSlot { A, B, C, QueueA, QueueB }

  public MapVehicleGroup Group { get; set; }
  private IGenericTest Context => this;

  [OneTimeSetUp]
  private void SetUpFixture()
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
  private void TearDownFixture() => Context.DisposeGroup();

  [TearDown]
  private void TearDown()
  {
    var pawn = Context.Pawn;
    Test_WorkGivers.ClearPawnState(pawn);
    if (pawn.Spawned)
      pawn.DeSpawn();
    CrossMapReachabilityCache.ClearCache();
  }

  [Test]
  [TestCase(false)]
  [TestCase(true)]
  private void JobAssignment_InfersThingTarget(bool ordered)
  {
    var pawn = Context.Pawn;
    var thing = ThingMaker.MakeThing(ThingDefOf.WoodLog);
    using var thingScope = new ScopeEntity(thing);
    try
    {
      var spawnedThing = GenSpawn.Spawn(thing, Context.Vehicle.Position + IntVec3.East * GroundOffset, Context.Map);
      var spawnedPawn = GenSpawn.Spawn(pawn, Context.VehicleMap.Center, Context.VehicleMap);
      Assert.IsNotNull(spawnedThing);
      Assert.IsNotNull(spawnedPawn);
      pawn.RemoveTargetInfo();
      var job = JobMaker.MakeJob(JobDefOf.Wait, thing);
      Assert.IsFalse(job.globalTarget.IsValid);
      if (ordered)
      {
        var accepted = pawn.jobs.TryTakeOrderedJob(job);
        Assert.IsTrue(accepted);
      }
      else
      {
        pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      }

      Expect.AreEqual(thing, job.globalTarget.Thing, "Job assignment must infer the Thing as its global target.");
    }
    finally
    {
      Test_WorkGivers.ClearPawnState(pawn);
    }
  }

  [Test]
  [TestCase(TargetSlot.A, false)]
  [TestCase(TargetSlot.B, false)]
  [TestCase(TargetSlot.C, false)]
  [TestCase(TargetSlot.QueueA, false)]
  [TestCase(TargetSlot.QueueB, false)]
  [TestCase(TargetSlot.A, true)]
  [TestCase(TargetSlot.QueueB, true)]
  private IEnumerator GotoCell_FindsThingTarget(TargetSlot slot, bool interactionCell)
  {
    var pawn = Context.Pawn;
    var bench = ThingMaker.MakeThing(ThingDefOf.SimpleResearchBench, ThingDefOf.WoodLog);
    using var benchScope = new ScopeEntity(bench);
    Toil toil = null;
    try
    {
      var spawnedBench = GenSpawn.Spawn(bench, Context.VehicleMap.Center, Context.VehicleMap);
      var spawnedPawn = GenSpawn.Spawn(pawn, Context.Vehicle.Position + IntVec3.East * GroundOffset, Context.Map);
      Assert.IsNotNull(spawnedBench);
      Assert.IsNotNull(spawnedPawn);
      var reachable = pawn.CanReach(bench, PathEndMode.InteractionCell, Danger.Deadly, false, false,
        TraverseMode.ByPawn, Context.VehicleMap);
      Assert.IsTrue(reachable, "The bench must be reachable on its own map.");

      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        var startTick = Find.TickManager.TicksGame;
        var frames = 0;
        while (Find.TickManager.TicksGame == startTick && frames++ < MaxFrames)
          yield return null;
        Assert.AreNotEqual(startTick, Find.TickManager.TicksGame, "The pawn must tick before starting a new job.");
      }

      var job = JobMaker.MakeJob(JobDefOf.Wait);
      pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      Assert.AreEqual(job, pawn.CurJob);
      switch (slot)
      {
        case TargetSlot.A: job.targetA = bench; break;
        case TargetSlot.B: job.targetB = bench; break;
        case TargetSlot.C: job.targetC = bench; break;
        case TargetSlot.QueueA: job.targetQueueA = [IntVec3.Invalid, bench]; break;
        case TargetSlot.QueueB:
          job.targetQueueA = [IntVec3.Invalid];
          job.targetQueueB = [IntVec3.Invalid, bench];
          break;
      }

      var cell = interactionCell ? bench.InteractionCell : bench.Position;
      if (interactionCell)
        Assert.AreNotEqual(bench.Position, cell);
      toil = Toils_Goto.GotoCell(cell, PathEndMode.InteractionCell);
      toil.actor = pawn;
      Assert.IsNotNull(toil.preInitActions);
      foreach (var action in toil.preInitActions)
        action();

      Expect.AreEqual(VMF_DefOf.VMF_GotoDestMap, pawn.CurJobDef, "The target's map must be reached first.");
    }
    finally
    {
      toil?.ReturnToPool();
      Test_WorkGivers.ClearPawnState(pawn);
    }
  }

  [Test]
  private IEnumerator GotoCell_TargetLookupDoesNotAllocate()
  {
    var pawn = Context.Pawn;
    var thing = ThingMaker.MakeThing(ThingDefOf.WoodLog);
    using var thingScope = new ScopeEntity(thing);
    Toil toil = null;
    try
    {
      var pawnCell = Context.Vehicle.Position + IntVec3.East * GroundOffset;
      var spawnedThing = GenSpawn.Spawn(thing, pawnCell + IntVec3.North, Context.Map);
      var spawnedPawn = GenSpawn.Spawn(pawn, pawnCell, Context.Map);
      Assert.IsNotNull(spawnedThing);
      Assert.IsNotNull(spawnedPawn);
      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        var startTick = Find.TickManager.TicksGame;
        var frames = 0;
        while (Find.TickManager.TicksGame == startTick && frames++ < MaxFrames)
          yield return null;
        Assert.AreNotEqual(startTick, Find.TickManager.TicksGame, "The pawn must tick before starting a new job.");
      }

      var job = JobMaker.MakeJob(JobDefOf.Wait);
      pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      Assert.AreEqual(job, pawn.CurJob);
      job.targetQueueA = [IntVec3.Invalid];
      job.targetQueueB = [IntVec3.Invalid, thing];
      toil = ToilMaker.MakeToil();
      toil.actor = pawn;
      Patch_Toils_Goto_GotoCell.Postfix(thing.Position, PathEndMode.ClosestTouch, toil);
      var action = toil.preInitActions[0];
      for (var i = 0; i < AllocationIterations; i++)
        action();

      var before = System.GC.GetAllocatedBytesForCurrentThread();
      for (var i = 0; i < AllocationIterations; i++)
        action();
      var allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
      Expect.AreEqual(0L, allocated, "Repeated target lookups must not allocate.");
    }
    finally
    {
      toil?.ReturnToPool();
      Test_WorkGivers.ClearPawnState(pawn);
    }
  }

  [Test]
  private IEnumerator GotoCell_FirstMatchingTargetTakesPrecedence()
  {
    var pawn = Context.Pawn;
    var local = ThingMaker.MakeThing(ThingDefOf.WoodLog);
    var remote = ThingMaker.MakeThing(ThingDefOf.WoodLog);
    using var localScope = new ScopeEntity(local);
    using var remoteScope = new ScopeEntity(remote);
    Toil toil = null;
    try
    {
      var cell = Context.VehicleMap.Center;
      var spawnedLocal = GenSpawn.Spawn(local, cell, Context.Map);
      var spawnedRemote = GenSpawn.Spawn(remote, cell, Context.VehicleMap);
      var spawnedPawn = GenSpawn.Spawn(pawn, Context.Vehicle.Position + IntVec3.East * GroundOffset, Context.Map);
      Assert.IsNotNull(spawnedLocal);
      Assert.IsNotNull(spawnedRemote);
      Assert.IsNotNull(spawnedPawn);
      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        var startTick = Find.TickManager.TicksGame;
        var frames = 0;
        while (Find.TickManager.TicksGame == startTick && frames++ < MaxFrames)
          yield return null;
        Assert.AreNotEqual(startTick, Find.TickManager.TicksGame, "The pawn must tick before starting a new job.");
      }

      var job = JobMaker.MakeJob(JobDefOf.Wait);
      pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      Assert.AreEqual(job, pawn.CurJob);
      job.targetA = local;
      job.targetQueueA = [remote];

      toil = Toils_Goto.GotoCell(cell, PathEndMode.ClosestTouch);
      toil.actor = pawn;
      Assert.IsNotNull(toil.preInitActions);
      foreach (var action in toil.preInitActions)
        action();

      Expect.AreEqual(job, pawn.CurJob, "A later matching target must not override the first one.");
    }
    finally
    {
      toil?.ReturnToPool();
      Test_WorkGivers.ClearPawnState(pawn);
    }
  }

  [Test]
  [TestCase(false, false, false)]
  [TestCase(true, false, false)]
  [TestCase(false, true, false)]
  [TestCase(true, true, false)]
  [TestCase(false, true, true)]
  [TestCase(true, true, true)]
  private IEnumerator Reading_ReachesBookBeforePickingItUp(bool pawnInVehicle, bool crossMap, bool sameCoordinates)
  {
    var pawn = Context.Pawn;
    var pawnMap = pawnInVehicle ? Context.VehicleMap : Context.Map;
    var targetMap = crossMap ? (pawnInVehicle ? Context.Map : Context.VehicleMap) : pawnMap;
    var groundCell = sameCoordinates ? Context.VehicleMap.Center : Context.Vehicle.Position + IntVec3.East * GroundOffset;
    var targetCell = targetMap == Context.Map ? groundCell : Context.VehicleMap.Center;
    var pawnCell = crossMap ? (pawnInVehicle ? Context.VehicleMap.Center : groundCell) : targetCell + IntVec3.West * PawnOffset;
    var book = ThingMaker.MakeThing(ThingDefOf.TextBook);
    using var bookScope = new ScopeEntity(book);
    try
    {
      var spawnedBook = GenSpawn.Spawn(book, targetCell, targetMap);
      var spawnedPawn = GenSpawn.Spawn(pawn, pawnCell, pawnMap);
      Assert.IsNotNull(spawnedBook);
      Assert.IsNotNull(spawnedPawn);
      var reachable = pawn.CanReach(book, PathEndMode.ClosestTouch, Danger.Deadly, false, false,
        TraverseMode.ByPawn, targetMap);
      Assert.IsTrue(reachable, "The book must be reachable on its own map.");

      var job = JobMaker.MakeJob(JobDefOf.Reading, book);
      Assert.IsFalse(job.globalTarget.IsValid, "The job must start without an explicit global target.");
      pawn.jobs.StartJob(job, JobCondition.InterruptForced);
      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        var deadline = Find.TickManager.TicksGame + TimeoutTicks;
        var frames = 0;
        while (!pawn.IsCarryingThing(book) && pawn.NextJobOrCurJobDef == JobDefOf.Reading &&
               Find.TickManager.TicksGame < deadline && frames++ < MaxFrames)
          yield return null;
      }

      Expect.AreEqual(targetMap, pawn.Map, "The reader must reach the book's map before picking it up.");
      Expect.IsTrue(pawn.IsCarryingThing(book), "The reader must pick up the book.");
    }
    finally
    {
      Test_WorkGivers.ClearPawnState(pawn);
    }
  }
}
