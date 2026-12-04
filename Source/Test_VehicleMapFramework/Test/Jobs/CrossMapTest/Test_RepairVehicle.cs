using RimWorld;
using SmashTools;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal class Test_RepairVehicle(VehicleGroup group) : CrossMapWorkGiverTestBase(group)
{
  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("RepairVehicle");
  
  public override void SetUp()
  {
    base.SetUp();
    var component = Vehicle.statHandler.components.FirstOrDefault();
    Assert.IsNotNull(component);
    component?.TakeDamage(Vehicle, new DamageInfo(DamageDefOf.Vaporize, component.Health * 0.5f), ignoreArmor: true);
    Vehicle.Notify_TookDamage();
    Assert.IsTrue(
      Vehicle.Map.GetCachedMapComponent<ListerVehiclesRepairable>().RepairsForFaction(Pawn.Faction).Contains(Vehicle),
      "Vehicle is not listed as repairable.");
  }

  public override void TearDown()
  {
    foreach (var component in Vehicle.statHandler.components)
    {
      component.HealComponent(float.MaxValue);
    } 
    Vehicle.Map.GetCachedMapComponent<ListerVehiclesRepairable>().NotifyVehicleRepaired(Vehicle);
    base.TearDown();
  }
}