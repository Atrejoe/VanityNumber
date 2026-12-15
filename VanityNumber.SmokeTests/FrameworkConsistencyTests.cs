using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VanityNumber.SmokeTests;

/// <summary>
/// Guards against a partial .NET upgrade: every project, framework-versioned package,
/// Dockerfile base image and the CI SDK must all target the same .NET version.
/// </summary>
public partial class FrameworkConsistencyTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly char[] PathSeparators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    [Fact]
    public void AllProjects_TargetTheSameFramework()
    {
        var frameworks = ProjectFiles()
            .Select(p => (Project: Path.GetFileName(p), Tfm: TargetFramework(p)))
            .ToList();

        var distinct = frameworks.Select(f => f.Tfm).Distinct().ToList();
        Assert.True(
            distinct.Count == 1,
            "Projects target different frameworks: " + string.Join(", ", frameworks.Select(f => $"{f.Project}={f.Tfm}")));
    }

    [Fact]
    public void FrameworkVersionedPackages_MatchTargetFramework()
    {
        var expectedMajor = ExpectedFrameworkVersion().Split('.')[0];

        var mismatches = ProjectFiles()
            .SelectMany(p => XDocument.Load(p).Descendants("PackageReference")
                .Select(r => (Project: Path.GetFileName(p), Id: (string?)r.Attribute("Include") ?? "", Version: (string?)r.Attribute("Version") ?? "")))
            .Where(r => r.Id.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal))
            .Where(r => r.Version.Split('.')[0] != expectedMajor)
            .Select(r => $"{r.Project}: {r.Id} {r.Version}")
            .ToList();

        Assert.True(mismatches.Count == 0, $"Expected major version {expectedMajor} for: " + string.Join(", ", mismatches));
    }

    [Theory]
    [InlineData("VanityNumber.Api/Dockerfile", "sdk")]
    [InlineData("VanityNumber.Api/Dockerfile", "aspnet")]
    [InlineData("VanityNumber.Web/Dockerfile", "sdk")]
    public void Dockerfile_UsesTargetFrameworkImage(string dockerfile, string image)
    {
        var expected = ExpectedFrameworkVersion();
        var content = File.ReadAllText(Path.Combine(RepoRoot, dockerfile));

        var tags = DotnetImageRegex().Matches(content)
            .Where(m => m.Groups["image"].Value == image)
            .Select(m => m.Groups["tag"].Value)
            .ToList();

        Assert.NotEmpty(tags);
        Assert.All(tags, tag =>
        {
            Assert.True(
                tag == expected || tag.StartsWith(expected + ".", StringComparison.Ordinal) || tag.StartsWith(expected + "-", StringComparison.Ordinal),
                $"{dockerfile} uses dotnet/{image}:{tag}, expected {expected}");
            Assert.DoesNotContain("preview", tag, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void CiWorkflow_InstallsTargetFrameworkSdk()
    {
        var expected = ExpectedFrameworkVersion();
        var workflow = File.ReadAllText(Path.Combine(RepoRoot, ".github", "workflows", "pr-validation.yml"));

        var versions = CiDotnetVersionRegex().Matches(workflow).Select(m => m.Groups["version"].Value).ToList();

        Assert.NotEmpty(versions);
        Assert.All(versions, v => Assert.StartsWith(expected + ".", v, StringComparison.Ordinal));
    }

    /// <summary>"net11.0" → "11.0", taken from the API project as the reference.</summary>
    private static string ExpectedFrameworkVersion() =>
        TargetFramework(Path.Combine(RepoRoot, "VanityNumber.Api", "VanityNumber.Api.csproj"))["net".Length..];

    private static string TargetFramework(string projectPath) =>
        XDocument.Load(projectPath).Descendants("TargetFramework").Single().Value.Trim();

    private static IEnumerable<string> ProjectFiles() =>
        Directory.EnumerateFiles(RepoRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !Path.GetRelativePath(RepoRoot, p).Split(PathSeparators)
                .Any(segment => segment is "bin" or "obj" or ".claude" or ".git"));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VanityNumber.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not locate VanityNumber.sln above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"^\s*FROM\s+mcr\.microsoft\.com/dotnet/(?<image>[a-z-]+):(?<tag>\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DotnetImageRegex();

    [GeneratedRegex(@"dotnet-version:\s*['""]?(?<version>[0-9][^\s'""]*)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CiDotnetVersionRegex();
}
