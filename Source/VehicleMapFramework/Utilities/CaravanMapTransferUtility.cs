using RimWorld;
using RimWorld.Planet;
using Verse;

namespace VehicleMapFramework;

internal static class CaravanMapTransferUtility
{
  internal static bool CanTransferPawn(Pawn pawn, Caravan caravan) =>
    !pawn.Dead && (pawn.Faction == caravan.Faction || pawn.HostFaction == caravan.Faction);

  internal static void AddToTransferables(Thing thing, List<TransferableOneWay> transferables)
  {
    var transferable = TransferableUtility.TransferableMatching(thing, transferables,
      TransferAsOneMode.PodsOrCaravanPacking);
    if (transferable is null)
    {
      transferable = new TransferableOneWay();
      transferables.Add(transferable);
    }
    if (!transferable.things.Contains(thing)) transferable.things.Add(thing);
  }
}
