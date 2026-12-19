using System.Collections;
using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using UnityEngine.Assertions;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Billiards : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_Billiards";

  protected override IEnumerator VerifyAfterArrival(Pawn pawn, Thing target)
  {
    var joyJob = DefDatabase<JoyGiverDef>.GetNamed(JoyName).jobDef;
    var joyBefore = pawn.needs.joy.CurLevel;
    using (new TimeSpeedScope(TimeSpeed.Ultrafast))
    {
      var deadline = Find.TickManager.TicksGame + 2500;
      var frames = 0;
      while (pawn.needs.joy.CurLevel <= joyBefore && pawn.CurJobDef == joyJob &&
             Find.TickManager.TicksGame < deadline && frames++ < 10000)
        yield return null;
    }

    Expect.AreEqual(target.Map, pawn.Map, "The pawn must play on the table's map");
    Expect.AreEqual(joyJob, pawn.CurJobDef, "The billiards job must still be active");
    Expect.GreaterThan(pawn.needs.joy.CurLevel, joyBefore, "Playing billiards must increase joy");
  }

  [Test]
  [TestCase(false, true)]
  [TestCase(true, true)]
  [TestCase(false, false)]
  [TestCase(true, false)]
  [TestDescription("Billiards' adjacent-cell toil must accept a target on another map of the same vehicle.")]
  private void BilliardsToil_FindsAdjacentCell(bool pawnInVehicle, bool crossMap)
  {
    var pawn = Context.Pawn;
    var pawnMap = pawnInVehicle ? Context.VehicleMap : Context.Map;
    var targetMap = crossMap ? (pawnInVehicle ? Context.Map : Context.VehicleMap) : pawnMap;
    var groundCell = Context.Vehicle.Position + IntVec3.East * 9;
    var targetCell = targetMap == Context.Map ? groundCell : Context.VehicleMap.Center;
    var pawnCell = crossMap ? (pawnInVehicle ? Context.VehicleMap.Center : groundCell) : targetCell + IntVec3.East * 4;
    var table = ThingMaker.MakeThing(ThingDef.Named("BilliardsTable"), ThingDefOf.WoodLog);
    using var tableScope = new ScopeEntity(table);
    table.SetFaction(Faction.OfPlayer);
    var spawnedTable = GenSpawn.Spawn(table, targetCell, targetMap);
    var spawnedPawn = GenSpawn.Spawn(pawn, pawnCell, pawnMap);
    Assert.IsNotNull(spawnedTable);
    Assert.IsNotNull(spawnedPawn);

    var job = JobMaker.MakeJob(JobDefOf.Wait);
    pawn.jobs.StartJob(job, JobCondition.InterruptForced);
    Assert.AreEqual(job, pawn.CurJob);
    job.SetTarget(TargetIndex.A, table);
    var toil = Toils_Misc.FindRandomAdjacentReachableCell(TargetIndex.A, TargetIndex.B);
    try
    {
      toil.actor = pawn;
      toil.initAction();
      Expect.AreEqual(job, pawn.CurJob, "The map check must not end the job");
      Expect.IsTrue(job.targetB.IsValid, "The toil must select a cell");
      Expect.IsTrue(table.OccupiedRect().ExpandedBy(1).Contains(job.targetB.Cell),
        $"Selected cell {job.targetB.Cell} must be adjacent to the table");
      Expect.IsTrue(job.targetB.Cell.Standable(targetMap), "Selected cell must be standable on the table's map");
      if (crossMap)
      {
        Expect.AreEqual(job.targetB.Cell, job.globalTarget.Cell, "The selected cell must be the global target");
        Expect.AreEqual(targetMap, job.globalTarget.Map, "The global target must use the table's map");
      }
      else
      {
        Expect.IsFalse(job.globalTarget.IsValid, "A same-map search must not set a global target");
      }
      Expect.AreEqual(pawnMap, pawn.Map, "The pawn's map must be restored after the search");
    }
    finally
    {
      toil.ReturnToPool();
    }
  }

  [Test]
  [TestCase(false)]
  [TestCase(true)]
  private IEnumerator GotoCell_SameCoordinatesOnOtherMap_StartsMapTransition(bool stalePawnTarget)
  {
    var pawn = Context.Pawn;
    var cell = Context.VehicleMap.Center;
    var destinationMap = Context.Map;
    var spawnedPawn = GenSpawn.Spawn(pawn, cell, Context.VehicleMap);
    Assert.IsNotNull(spawnedPawn);
    var reachable = pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly, false, false, TraverseMode.ByPawn,
      destinationMap, out _, out _, out _);
    Assert.IsTrue(reachable, $"The ground cell {cell} must be reachable.");

    var job = JobMaker.MakeJob(JobDefOf.Goto, cell);
    job.globalTarget = new GlobalTargetInfo(cell, destinationMap);
    if (stalePawnTarget)
      pawn.TargetInfo = new TargetInfo(cell, Context.VehicleMap);
    pawn.jobs.StartJob(job, JobCondition.InterruptForced);
    Expect.AreEqual(VMF_DefOf.VMF_GotoDestMap, pawn.CurJobDef,
      "Identical coordinates on different maps must not count as arrival");
    if (pawn.CurJobDef != VMF_DefOf.VMF_GotoDestMap)
      yield break;

    using (new TimeSpeedScope(TimeSpeed.Ultrafast))
    {
      var deadline = Find.TickManager.TicksGame + 2500;
      var frames = 0;
      while (pawn.Map != destinationMap && Find.TickManager.TicksGame < deadline && frames++ < 10000)
        yield return null;
    }

    Expect.AreEqual(destinationMap, pawn.Map, "The pawn must reach the destination map.");
    Expect.AreEqual(JobDefOf.Goto, pawn.CurJobDef, "The original job must resume after crossing.");
  }

  [Test]
  private void GotoCell_ConflictingPawnTarget_DoesNotOverrideJobTarget()
  {
    var pawn = Context.Pawn;
    var cell = Context.VehicleMap.Center;
    var spawnedPawn = GenSpawn.Spawn(pawn, cell, Context.VehicleMap);
    Assert.IsNotNull(spawnedPawn);
    var job = JobMaker.MakeJob(JobDefOf.Goto, cell);
    job.globalTarget = new GlobalTargetInfo(cell + IntVec3.North, Context.Map);
    pawn.TargetInfo = new TargetInfo(cell, Context.Map);

    pawn.jobs.StartJob(job, JobCondition.InterruptForced);
    Expect.AreNotEqual(VMF_DefOf.VMF_GotoDestMap, pawn.CurJobDef,
      "A pawn target must not override a different job destination.");
    Expect.AreEqual(Context.VehicleMap, pawn.Map);
  }
}
