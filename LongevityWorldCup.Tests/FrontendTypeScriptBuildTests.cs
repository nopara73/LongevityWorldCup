using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class FrontendTypeScriptBuildTests
{
    private static readonly string[] ClassicScripts =
    [
        "apply-flow-feel",
        "athlete-browse-motion",
        "athlete-dialog-loader",
        "athlete-highlights",
        "bioage-dates",
        "bioage-flow",
        "charts",
        "celebration",
        "custom-event-markup",
        "empty-state",
        "field-validation",
        "flow-action-dock",
        "form-controls",
        "highlights-figures",
        "history-timeline",
        "initial-view",
        "lab-application",
        "lab-result",
        "lab-upload",
        "icons",
        "leaderboard-dock",
        "leaderboard-feel",
        "leaderboard-own-row",
        "leaderboard-podium",
        "leaderboard-row-preview",
        "layout-system",
        "lmx-discussion",
        "longevitymaxxing",
        "media-kit-feel",
        "page-ready",
        "play-arena",
        "pointer",
        "motion",
        "portrait-system",
        "proof-desk",
        "ruleset-figures",
        "result-units",
        "submission-retry",
        "upload-photo",
        "share-sheet",
        "touch",
        "depth-system",
        "image-viewer",
        "result-visits",
        "disclosure",
        "site-statistics",
        "site-statistics-tracking"
    ];

    [Fact]
    public void CompilerConfigurationKeepsStrictBehaviorPreservingEmission()
    {
        var tsconfigPath = Path.Combine(FindRepoRoot(), "LongevityWorldCup.Website", "tsconfig.json");
        using var document = JsonDocument.Parse(File.ReadAllText(tsconfigPath));
        var options = document.RootElement.GetProperty("compilerOptions");

        Assert.True(options.GetProperty("strict").GetBoolean());
        Assert.True(options.GetProperty("noUncheckedIndexedAccess").GetBoolean());
        Assert.True(options.GetProperty("exactOptionalPropertyTypes").GetBoolean());
        Assert.True(options.GetProperty("erasableSyntaxOnly").GetBoolean());
        Assert.True(options.GetProperty("noEmitOnError").GetBoolean());
        Assert.Equal("wwwroot/js", options.GetProperty("outDir").GetString());
    }

    [Fact]
    public void SourceFilesPreserveClassicAndModuleLoadingContracts()
    {
        var sourceRoot = Path.Combine(FindRepoRoot(), "LongevityWorldCup.Website", "Frontend");
        var outputRoot = Path.Combine(FindRepoRoot(), "LongevityWorldCup.Website", "wwwroot", "js");
        // TypeScript omits the empty export marker when a file already has
        // runtime imports or exports. Dynamic import() also works in classic scripts.
        var moduleSyntax = new Regex(@"(?m)^[\t ]*(?:export\b|import\b[\t ]*(?:[\w$*{""']|\.meta\b))");
        foreach (var sourcePath in Directory.GetFiles(sourceRoot, "*.ts"))
        {
            var scriptName = Path.GetFileNameWithoutExtension(sourcePath);
            var source = File.ReadAllText(sourcePath);
            var output = File.ReadAllText(Path.Combine(outputRoot, $"{scriptName}.js"));
            var isClassic = ClassicScripts.Contains(scriptName, StringComparer.Ordinal);

            if (isClassic)
            {
                Assert.DoesNotMatch(moduleSyntax, source);
                Assert.DoesNotMatch(moduleSyntax, output);
            }
            else
            {
                Assert.Matches(moduleSyntax, source);
                Assert.Matches(moduleSyntax, output);
            }
        }
    }

    private static string FindRepoRoot([CallerFilePath] string sourceFilePath = "")
    {
        var startDirectory = Path.GetDirectoryName(sourceFilePath) ?? AppContext.BaseDirectory;
        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "LongevityWorldCup.sln")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException($"Could not find repository root from {startDirectory}.");
    }
}
