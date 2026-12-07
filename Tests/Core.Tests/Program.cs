// Headless tests of Game/Core. Run: dotnet run --project Tests/Core.Tests -c Release
using Riverborn.Core;

int failed = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    if (!ok) failed++;
}

Check("High is the default preset", Quality.FromArgs(Array.Empty<string>()) == Quality.High);
Check("--low picks Low", Quality.FromArgs(new[] { "--low" }) == Quality.Low);
Check("Low switches off the expensive effects",
    !Quality.Low.Sdfgi && !Quality.Low.Ssr && !Quality.Low.VolumetricFog && !Quality.Low.Ssil);
Check("High switches everything on",
    Quality.High is { Sdfgi: true, Ssil: true, Ssao: true, Ssr: true, VolumetricFog: true, Glow: true, Taa: true });

// TestBank: the BadWORLD rules (deterministic, a seed per object, things on dry ground)
Check("Trees are deterministic", Enumerable.Range(0, TestBank.TreeCount).All(i => TestBank.Tree(i) == TestBank.Tree(i)));
Check("A tree depends only on its own index", TestBank.Tree(5) == TestBank.Tree(5) && TestBank.Tree(5) != TestBank.Tree(6));
Check("Trees stand on dry ground", Enumerable.Range(0, TestBank.TreeCount).All(i => float.IsNaN(TestBank.Water(TestBank.Tree(i).X, TestBank.Tree(i).Z))));
Check("The river channel is wet", !float.IsNaN(TestBank.Water(0, TestBank.RiverZ)));
Check("Rand stays in [0, 1)", Enumerable.Range(0, 10000).All(i => TestBank.Rand(i, 3) is >= 0f and < 1f));

RiverTests.All(Check);

Console.WriteLine(failed == 0 ? "All tests passed." : $"{failed} test(s) failed.");
return failed == 0 ? 0 : 1;
