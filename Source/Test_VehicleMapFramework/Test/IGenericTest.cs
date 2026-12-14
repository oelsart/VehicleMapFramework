using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

public interface IGenericTest
{
  MapVehicleGroup Group { get; set; }

  VehiclePawnWithMap Vehicle => Group.vehicle;

  Pawn Pawn => Group.pawns[0];

  Map Map => Group.vehicle.Map;

  Map VehicleMap => Vehicle.VehicleMap;

  void SetGroup()
  {
    Group = DefaultVehicleGroup;
    TestUtils.ForceSpawn(Vehicle);
  }

  void DisposeGroup()
  {
    Group.Dispose();
  }
}
