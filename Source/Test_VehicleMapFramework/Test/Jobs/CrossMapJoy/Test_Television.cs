using DevTools.Testing;
using RimWorld;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Television : CrossMapJoyTestBase
{
  protected override string JoyName => "WatchTelevision";

  protected override void PrepareTarget(Thing target)
  {
    target.Rotation = Rot4.South;
    target.TryGetComp<CompPowerTrader>().PowerOn = true;
    AddChair(target, 3);
  }
}
