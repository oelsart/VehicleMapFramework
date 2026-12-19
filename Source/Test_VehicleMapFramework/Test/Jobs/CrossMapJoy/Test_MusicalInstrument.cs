using DevTools.Testing;
using RimWorld;

namespace VehicleMapFramework.Test;

[LoadIfRoyaltyActive]
[TestFixture(TestType.Playing)]
internal sealed class Test_MusicalInstrument : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_MusicalInstrument";
}
