using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Pouch;

/// <summary>Pouch on somebody else's computer: other fonts, and a file that says what it is.</summary>
static class ReachTests
{
    /// <summary>What this computer lacks for a test, a Windows without any language to read pictures in for example. Null when it can run.</summary>
    public static string Lacks(string test) => !test.StartsWith("TestScribe") || test == "TestScribeFollows" ? null
        : Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Count == 0 ? "this Windows cannot read text in pictures"
        : test == "TestScribeReadsEnglish" && WordTests.Reads("en") == null ? "this Windows does not read English"
        : test == "TestScribeReadsAccents" && WordTests.Reads(WordTests.Accents) == null ? "no language of this Windows knows accents" : null;

    static FormattedText Say(string t, FontFamily f, FontWeight w, double size = 13) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(f, FontStyles.Normal, w, FontStretches.Normal), size, Brushes.Black, 1);

    static void TestReachLetters()
    {
        // WPF looks inside a program only once there is an Application, or at least its class.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        FontFamily ours = new(Look.Face.BaseUri, "./fonts/#Inter"), all = new(Look.Face.BaseUri, "./fonts/#Inter, Segoe UI Variable Text, Segoe UI"), segoe = new("Segoe UI Variable Text, Segoe UI");
        GlyphTypeface Glyphs(FontWeight w) => new Typeface(ours, FontStyles.Normal, w, FontStretches.Normal).TryGetGlyphTypeface(out var g) ? g : null; GlyphTypeface plain = Glyphs(FontWeights.Normal), strong = Glyphs(FontWeights.Medium);
        Tests.Check(plain?.FamilyNames.Values.Contains("Inter") == true && strong?.FamilyNames.Values.Contains("Inter") == true, "the lettering is inside the program"); if (plain == null || strong == null) return;
        Tests.Check(plain.Weight == FontWeights.Normal && strong.Weight == FontWeights.Medium && plain.StyleSimulations == StyleSimulations.None && strong.StyleSimulations == StyleSimulations.None, "in the two weights we use, neither of them faked");
        var t100 = Say("H", ours, FontWeights.Medium, 100); var b100 = t100.BuildGeometry(new Point()).Bounds; Tests.Check(Math.Abs((b100.Top + b100.Bottom) / 2 - t100.Height / 2) < 3, "capitals stand in the middle of their line");
        foreach (var c in "Copy path 0123456789 .,:;!?'\"()[]{}<>/\\|@#%&*+-=_~^`$€£ éèêëàâäçîïôöûüùñßæœøåłžşğ ĄĘŐŰ ΑΒγδ Привет Ґїў ạềộ … – — “ ” ‘ ’ « » • · ✓ → ↑ ↓ ← ×") Tests.Check(c == ' ' || plain.CharacterToGlyphMap.ContainsKey(c) && strong.CharacterToGlyphMap.ContainsKey(c), $"it has the letter {c}");
        // What it lacks comes from Windows, letter by letter.
        foreach (var t in new[] { "請求書 スクリーンショット", "חשבונית", "فاتورة", "청구서", "🍞" }) { Rect a = Say(t, all, FontWeights.Normal).BuildGeometry(new Point()).Bounds, b = Say(t, segoe, FontWeights.Normal).BuildGeometry(new Point()).Bounds; Tests.Check(Math.Abs(a.Width - b.Width) < 4.5 && Math.Abs(a.Height - b.Height) < 0.5, $"names in other alphabets look the same: {t}, {a.Width:0.0} x {a.Height:0.0} against {b.Width:0.0} x {b.Height:0.0}"); }
    }

    static void TestReachVersion()
    {
        var v = FileVersionInfo.GetVersionInfo(typeof(About).Assembly.Location); Tests.Same(v.FileVersion, About.Version, "the file says its version"); Tests.Same(typeof(About).Assembly.GetName().Version.ToString(3), About.Version, "the same as the program"); Tests.Check(About.Version.Split('.').Length == 3 && About.Version.Split('.').All(n => int.TryParse(n, out _)), "three numbers, as the release expects");
        Tests.Check(v.ProductName == "Pouch" && v.CompanyName == "Pouch" && v.LegalCopyright.Contains("the Pouch authors") && v.Comments.Length > 20, "and whose it is");
    }
}
