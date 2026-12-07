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

RiverTests.All(Check);
TimberTests.All(Check);
RaftTests.All(Check);

Console.WriteLine(failed == 0 ? "All tests passed." : $"{failed} test(s) failed.");
return failed == 0 ? 0 : 1;
