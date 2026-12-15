#if !UNITY_5_3_OR_NEWER
using System.IO;
using System.Text.RegularExpressions;

namespace AvatarStroop.Tests
{
    internal static class ReportLanguageTests
    {
        // These synthetic records use ASCII identifiers. Real identifiers and
        // source text must be escaped but never translated or filtered.
        internal static void CheckEnglishFiles(string directory, bool pilot)
        {
            var names = pilot ? new[] { "report.html", "methods.txt", "fields.txt" } :
                new[] { "report.html", "methods.txt" };
            foreach (var name in names)
            {
                var contents = File.ReadAllText(Path.Combine(directory, name));
                Check.True(!Regex.IsMatch(contents, @"[\u3000-\u303f\u3400-\u9fff\uf900-\ufaff\uff01-\uff65]"),
                    "Unexpected non-English label or punctuation in " + name);
            }
            var html = File.ReadAllText(Path.Combine(directory, "report.html"));
            Check.True(html.Contains("<html lang='en'>") && html.Contains("Data and methods"));
            Check.True(html.Contains("href='methods.txt'") && html.Contains("href='trials.csv'"));
            if (!pilot)
                return;
            Check.True(html.Contains("Response windows") || html.Contains("No single analysis view"));
            Check.True(html.Contains("aria-label='Reaction time in milliseconds by trial.") && html.Contains("<title>Trial "));
            Check.True(html.Contains("href='fields.txt'") && html.Contains("Yoked replay clips"));
            Check.True(File.ReadAllText(Path.Combine(directory, "methods.txt")).Contains("Gaze response windows"));
            Check.True(File.ReadAllText(Path.Combine(directory, "fields.txt")).Contains("Field definitions and units"));
        }
    }
}
#endif
