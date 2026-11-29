using HarmonyLib;
using Verse;

namespace VehicleMapFramework;

public readonly struct VirtualTeleporter : IDisposable
{
  public static readonly AccessTools.FieldRef<Thing, sbyte> mapIndexOrState =
    AccessTools.FieldRefAccess<Thing, sbyte>("mapIndexOrState");

  private readonly Thing _thing;
  private readonly Map _map;
  private readonly IntVec3 _pos = IntVec3.Invalid;
  private readonly bool _setDepartMap;
  private readonly bool _setDepartPosition;
  private readonly Map _prevDepartMap;
  private readonly IntVec3? _prevDepartPosition;

  public VirtualTeleporter(Thing thing, Map map, IntVec3? c = null, bool setDepartMap = false)
  {
    _thing = thing;
    if (thing is not { Spawned: true }) return;

    _map = thing.Map;
    _pos = thing.Position;
    if (map is not null)
      mapIndexOrState(thing) = (sbyte)map.Index;
    _setDepartPosition = c.HasValue;
    if (_setDepartPosition) thing.SetPositionDirect(c.Value);
    _setDepartMap = setDepartMap;
    if (thing is Pawn pawn)
    {
      if (_setDepartMap)
      {
        _prevDepartMap = pawn.DepartMap;
        pawn.DepartMap ??= _map;
      }
      if (_setDepartPosition)
      {
        _prevDepartPosition = pawn.DepartPosition;
        pawn.DepartPosition ??= _pos;
      }
    }
  }

  public void Dispose()
  {
    if (_thing is not null)
    {
      if (_map is not null)
        mapIndexOrState(_thing) = (sbyte)_map.Index;
      if (_pos.IsValid)
        _thing.SetPositionDirect(_pos);
      if (_thing is Pawn pawn)
      {
        if (_setDepartMap)
        {
          pawn.DepartMap = _prevDepartMap;
        }
        if (_setDepartPosition)
        {
          pawn.DepartPosition = _prevDepartPosition;
        }
      }
    }
  }
}