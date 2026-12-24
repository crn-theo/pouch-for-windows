using System.Reflection;
using System.Runtime.Versioning;
using Pouch;

// Tells .NET Framework to use its current behaviour (per-monitor DPI, long paths) instead of the old one.
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("Pouch")]
[assembly: AssemblyProduct("Pouch")]
[assembly: AssemblyDescription("Your latest screenshots and downloads, one gesture away.")]
[assembly: AssemblyCompany("Pouch")]
[assembly: AssemblyCopyright("Copyright (c) 2026 the Pouch authors")]
[assembly: AssemblyVersion(About.Version)]
[assembly: AssemblyFileVersion(About.Version)]

namespace Pouch
{
    /// <summary>The version is written here and nowhere else: Settings, the properties of the file and the release all read it.</summary>
    static class About { public const string Version = "1.0.0"; }
}
