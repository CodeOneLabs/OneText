using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace HappyText.Tests
{
    /// <summary>
    /// The natives are laid out the way the loader expects.
    ///
    /// A missing or mis-tagged binary is not a compile error and not a test
    /// failure anywhere else — it is a build that succeeds and an app that
    /// shows no text, discovered on a device. Everything here is checkable from
    /// the editor on any host, so the whole matrix is covered by one CI run
    /// even though only one platform can actually be exercised.
    /// </summary>
    public class NativesTests
    {
        private const string PluginRoot = "Packages/com.happytext.core/Runtime/Plugins";

        private static readonly (string path, string platform, string cpu)[] Expected =
        {
            ("macOS/libHarfBuzzSharp.dylib", "OSXUniversal", "AnyCPU"),
            ("Windows/x86_64/libHarfBuzzSharp.dll", "Win64", "x86_64"),
            ("Windows/x86/libHarfBuzzSharp.dll", "Win", "x86"),
            ("Windows/ARM64/libHarfBuzzSharp.dll", "Win64", "ARM64"),
            ("Linux/x86_64/libHarfBuzzSharp.so", "Linux64", "x86_64"),
            ("Android/arm64-v8a/libHarfBuzzSharp.so", "Android", "ARM64"),
            ("Android/armeabi-v7a/libHarfBuzzSharp.so", "Android", "ARMv7"),
            ("Android/x86_64/libHarfBuzzSharp.so", "Android", "X86_64"),
            ("iOS/libHarfBuzzSharp.framework", "iOS", "AnyCPU"),
            ("iOS/Simulator/libHarfBuzzSharp.framework", "iOS", "AnyCPU"),
        };

        [Test]
        public void EveryPlatformHasABinary()
        {
            var missing = new List<string>();
            foreach (var (path, _, _) in Expected)
            {
                string full = Path.GetFullPath($"{PluginRoot}/{path}");
                if (!File.Exists(full) && !Directory.Exists(full)) missing.Add(path);
            }
            CollectionAssert.IsEmpty(missing,
                "a platform in the shipping matrix has no HarfBuzz binary — that platform builds " +
                "and then draws nothing. See Docs/NATIVES.md to re-vendor.");
        }

        [Test]
        public void EveryBinaryIsTaggedForExactlyItsOwnPlatform()
        {
            // Every one of these files is called libHarfBuzzSharp. Two enabled
            // for one platform is a build error; one enabled for none is silent.
            foreach (var (path, platform, cpu) in Expected)
            {
                string assetPath = $"{PluginRoot}/{path}";
                var importer = AssetImporter.GetAtPath(assetPath) as PluginImporter;
                Assert.IsNotNull(importer, $"{path} is not imported as a plugin — its .meta is missing " +
                    "or wrong, and Unity will not ship it");

                Assert.IsFalse(importer.GetCompatibleWithAnyPlatform(),
                    $"{path} is marked Any Platform; it collides with every other libHarfBuzzSharp");

                if (System.Enum.TryParse<BuildTarget>(
                        platform == "Win64" ? "StandaloneWindows64" :
                        platform == "Win" ? "StandaloneWindows" :
                        platform == "Linux64" ? "StandaloneLinux64" :
                        platform == "OSXUniversal" ? "StandaloneOSX" : platform,
                        out var target))
                {
                    Assert.IsTrue(importer.GetCompatibleWithPlatform(target),
                        $"{path} is not enabled for {target}");
                    Assert.AreEqual(cpu, importer.GetPlatformData(target, "CPU"),
                        $"{path} is tagged for the wrong CPU — Unity would ship it to the wrong ABI");
                }
            }
        }

        [Test]
        public void AndroidSixtyFourBitBinariesAre16KbAligned()
        {
            // Google requires 16 KB page alignment for 64-bit Android libraries.
            // Unity records what it found in the importer, so the check is free
            // and does not need an ELF parser or an Android host.
            foreach (var abi in new[] { "arm64-v8a", "x86_64" })
            {
                string assetPath = $"{PluginRoot}/Android/{abi}/libHarfBuzzSharp.so";
                var importer = AssetImporter.GetAtPath(assetPath) as PluginImporter;
                Assert.IsNotNull(importer, assetPath);
                Assert.AreEqual("true", importer.GetPlatformData(BuildTarget.Android, "Is16KbAligned"),
                    $"Android/{abi} is not 16 KB page aligned — Google Play rejects 64-bit " +
                    "libraries that are not, and the failure is at submission, not at build");
            }
        }

        [Test]
        public void IosShipsADeviceFrameworkAndASimulatorOne()
        {
            var device = AssetImporter.GetAtPath($"{PluginRoot}/iOS/libHarfBuzzSharp.framework") as PluginImporter;
            var simulator = AssetImporter.GetAtPath($"{PluginRoot}/iOS/Simulator/libHarfBuzzSharp.framework") as PluginImporter;
            Assert.IsNotNull(device);
            Assert.IsNotNull(simulator);

            // Same framework name on both, so the SDK is the only thing keeping
            // them from colliding.
            Assert.AreEqual("DeviceSDK", device.GetPlatformData(BuildTarget.iOS, "SDK"));
            Assert.AreEqual("SimulatorSDK", simulator.GetPlatformData(BuildTarget.iOS, "SDK"));

            // A dynamic framework that is not embedded is in the Xcode project
            // and absent from the app that ships.
            Assert.AreEqual("true", device.GetPlatformData(BuildTarget.iOS, "AddToEmbeddedBinaries"),
                "the iOS framework is not embedded — it links and then is not there at runtime");

            // Microsoft's device framework ships a simulator Info.plist; left
            // alone it fails device install and App Store validation.
            string plist = File.ReadAllText(
                Path.GetFullPath($"{PluginRoot}/iOS/libHarfBuzzSharp.framework/Info.plist"));
            StringAssert.Contains("iPhoneOS", plist,
                "the iOS device framework claims to be a simulator build");
        }

        [Test]
        public void SubsettingIsAvailable_OnThisPlatform()
        {
            // Subsetting runs in the editor, so strictly it is only needed where
            // the editor runs — but a platform build that omits harfbuzz-subset
            // makes the feature platform-dependent, which is worse than not
            // having it. This asserts it for the host; Docs/NATIVES.md records
            // the symbol count verified for every other binary at vendor time.
            Assert.IsTrue(HarfBuzzSubset.IsAvailable,
                "the vendored HarfBuzz has no subsetting API — the binary was built without " +
                "harfbuzz-subset, which is a separate library in HarfBuzz's build");
        }

        [Test]
        public void HarfBuzzLoadsAndReportsItsVersion()
        {
            string version = Shaper.HarfBuzzVersion;
            Assert.IsFalse(string.IsNullOrEmpty(version), "HarfBuzz did not load");
            Debug.Log($"[natives] HarfBuzz {version} on {Application.platform}");
        }
    }
}
