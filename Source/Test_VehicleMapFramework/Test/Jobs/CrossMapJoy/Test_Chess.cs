using DevTools.Testing;
using RimWorld;
using UnityEngine.Assertions;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Chess : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_Chess";
  protected override void PrepareTarget(Thing target) => AddChair(target, 1);

  [Test]
  [TestCase(false)]
  [TestCase(true)]
  private void TryGivePlayJob_ExceptionRestoresPawnMap(bool crossMap)
  {
    var pawn = Context.Pawn;
    var pawnMap = Context.Map;
    var targetMap = crossMap ? Context.VehicleMap : pawnMap;
    var pawnCell = Context.Vehicle.Position + IntVec3.East * 9;
    var targetCell = crossMap ? Context.VehicleMap.Center : pawnCell + IntVec3.East * 3;
    var joyDef = DefDatabase<JoyGiverDef>.GetNamed(JoyName);
    var target = ThingMaker.MakeThing(joyDef.thingDefs[0], ThingDefOf.WoodLog);
    using var targetScope = new ScopeEntity(target);
    target.SetFaction(Faction.OfPlayer);
    Assert.IsNotNull(GenSpawn.Spawn(target, targetCell, targetMap));
    Assert.IsNotNull(GenSpawn.Spawn(pawn, pawnCell, pawnMap));

    var giver = new ThrowingJoyGiver { def = joyDef };
    Expect.Throws<InvalidOperationException>(() => giver.TryGiveJob(pawn));
    Expect.AreEqual(targetMap, giver.ObservedMap, "The target map must be used while creating the job");
    Expect.AreEqual(pawnMap, pawn.Map, "The pawn's map must be restored after an exception");
    Expect.AreEqual(pawnCell, pawn.Position, "The pawn's position must be preserved");
  }

  private sealed class ThrowingJoyGiver : JoyGiver_InteractBuilding
  {
    public Map ObservedMap { get; private set; }

    protected override Job TryGivePlayJob(Pawn pawn, Thing bestGame)
    {
      ObservedMap = pawn.Map;
      throw new InvalidOperationException();
    }
  }
}
