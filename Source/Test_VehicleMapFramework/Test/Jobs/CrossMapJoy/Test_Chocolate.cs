using DevTools.Testing;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Chocolate : CrossMapJoyTestBase
{
  protected override string JoyName => "EatChocolate";
}
