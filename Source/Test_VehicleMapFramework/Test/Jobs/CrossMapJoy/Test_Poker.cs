using DevTools.Testing;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Poker : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_Poker";
  protected override void PrepareTarget(Thing target) => AddChair(target, 1);
}
