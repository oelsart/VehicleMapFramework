using SmashTools;
using Vehicles;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

public sealed class MapVehicleGroup : IDisposable
{
  public readonly VehiclePawnWithMap vehicle;
  public readonly List<Pawn> pawns;
  private readonly VehicleGroup group;
  private readonly bool threadState;
  
  private MapVehicleGroup(VehicleGroup group, bool disableThread = true)
  {
    this.group = group;
    vehicle = (VehiclePawnWithMap)group.vehicle;
    pawns = group.pawns;
    if (!disableThread)
      return;
    var mapping = vehicle.VehicleMap?.GetCachedMapComponent<VehiclePathingSystem>();
    if (mapping is { ThreadAlive: true })
    {
      threadState = !mapping.dedicatedThread.IsSuspended;
      mapping.dedicatedThread.Suspend();
    }
  }
  
  public static MapVehicleGroup CreateBasicMapVehicleGroup(VehicleGroup.MockSettings settings)
  {
    settings.vehicleDef ??= MapVehicleDefGenerator.CreateVehicleDef(settings);
    var group = VehicleGroup.CreateBasicVehicleGroup(settings);
    return new MapVehicleGroup(group,
      settings is not MockSettings { disableThread: false });
  }
  
  public void Dispose()
  {
    if (!vehicle.Destroyed && threadState &&
        vehicle.VehicleMap?.GetCachedMapComponent<VehiclePathingSystem>() is { ThreadAlive: true } mapping)
    {
      mapping.dedicatedThread.Unsuspend();
    }
    group.Dispose();
  }
  
  public class MockSettings : VehicleGroup.MockSettings
  {
    public bool disableThread = true;
  }
}