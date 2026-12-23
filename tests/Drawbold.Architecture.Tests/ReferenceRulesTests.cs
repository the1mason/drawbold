// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Drawbold.Architecture.Tests;

/// <summary>
/// The reference rules of docs/architecture.md §2, checked on the project files so that they
/// also run on machines without the macOS workload.
/// </summary>
public class ReferenceRulesTests
{
    private static readonly string Src = Path.Combine(RepositoryRoot(), "src");

    public static TheoryData<string, string[]> AllowedCoreReferences => new()
    {
        { "Drawbold.Core.Protocol", [] },
        { "Drawbold.Core.Transport", ["Drawbold.Core.Protocol"] },
        { "Drawbold.Core.Codec", ["Drawbold.Core.Protocol"] },
        { "Drawbold.Core.Session", ["Drawbold.Core.Protocol", "Drawbold.Core.Transport", "Drawbold.Core.Codec"] },
    };

    [Theory]
    [MemberData(nameof(AllowedCoreReferences))]
    public void Core_project_references_only_what_is_allowed(string project, string[] allowed)
    {
        var references = Items(project, "ProjectReference").Select(ProjectName);

        Assert.Empty(references.Except(allowed));
    }

    [Fact]
    public void Every_core_project_has_a_rule()
    {
        var ruled = AllowedCoreReferences.Select(row => (string)row[0]);

        Assert.Equal(ruled.Order(), CoreProjects().Order());
    }

    [Fact]
    public void Core_projects_target_plain_net()
    {
        Assert.All(CoreProjects(), project =>
        {
            var xml = Load(project);
            Assert.Equal("net11.0", xml.Descendants("TargetFramework").Single().Value);
            Assert.Empty(xml.Descendants("TargetFrameworks"));
        });
    }

    [Fact]
    public void Protocol_uses_only_the_base_class_library()
    {
        Assert.Empty(Items("Drawbold.Core.Protocol", "PackageReference"));
        Assert.Empty(Items("Drawbold.Core.Protocol", "Reference"));
    }

    private static IEnumerable<string> CoreProjects() =>
        Directory.GetDirectories(Src, "Drawbold.Core.*").Select(path => Path.GetFileName(path));

    private static IEnumerable<string> Items(string project, string kind) =>
        Load(project).Descendants(kind).Select(item => item.Attribute("Include")!.Value);

    private static XDocument Load(string project) =>
        XDocument.Load(Path.Combine(Src, project, project + ".csproj"));

    private static string ProjectName(string path) =>
        Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));

    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
