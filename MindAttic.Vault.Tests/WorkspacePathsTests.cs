using MindAttic.Vault.Paths;
using NUnit.Framework;

namespace MindAttic.Vault.Tests;

/// <summary>M.VALT-T263: the workspace root and Temp folder resolve env var, then setup.json, then today's default.</summary>
[TestFixture]
public sealed class WorkspacePathsTests
{
    private static Func<string, string?> Env(string name, string? value) => n => n == name ? value : null;
    private static readonly Func<string, string?> NoEnv = _ => null;
    private static Func<string?> Setup(string? json) => () => json;

    [Test]
    public void EnvironmentVariable_Wins_OverSetupFile()
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.WorkspaceEnvVar, "Workspace", WorkspacePaths.DefaultWorkspace,
            Env(WorkspacePaths.WorkspaceEnvVar, @"E:\Work\"), Setup("""{ "Workspace": "F:\\Other\\" }"""));
        Assert.That(path, Is.EqualTo(@"E:\Work"));
    }

    [Test]
    public void SetupFile_Used_WhenNoEnvironmentVariable()
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.TempEnvVar, "TempFolder", WorkspacePaths.DefaultTemp,
            NoEnv, Setup("""{ "Workspace": "F:\\Other\\", "TempFolder": "T:\\" }"""));
        Assert.That(path, Is.EqualTo(@"T:\"), "a drive root keeps its backslash");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not json")]
    [TestCase("""{ "Workspace": "" }""")]
    [TestCase("""{ "Workspace": 5 }""")]
    public void Default_Used_WhenNothingNamesAPath(string? setupJson)
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.WorkspaceEnvVar, "Workspace", WorkspacePaths.DefaultWorkspace,
            Env(WorkspacePaths.WorkspaceEnvVar, "  "), Setup(setupJson));
        Assert.That(path, Is.EqualTo(@"D:\Projects\MindAttic"));
    }

    [Test]
    public void Release_EnvironmentVariable_Wins_OverSetupFile()
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.ReleaseEnvVar, "ReleaseFolder", WorkspacePaths.DefaultRelease(@"R:\"),
            Env(WorkspacePaths.ReleaseEnvVar, @"E:\Release\"), Setup("""{ "ReleaseFolder": "F:\\Apps\\" }"""));
        Assert.That(path, Is.EqualTo(@"E:\Release"));
    }

    [Test]
    public void Release_SetupFile_Used_WhenNoEnvironmentVariable()
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.ReleaseEnvVar, "ReleaseFolder", WorkspacePaths.DefaultRelease(@"R:\"),
            NoEnv, Setup("""{ "TempFolder": "T:\\", "ReleaseFolder": "F:\\Apps\\" }"""));
        Assert.That(path, Is.EqualTo(@"F:\Apps"));
    }

    [Test]
    public void Release_DefaultsTo_TempApps()
    {
        var path = WorkspacePaths.Resolve(WorkspacePaths.ReleaseEnvVar, "ReleaseFolder", WorkspacePaths.DefaultRelease(@"R:\"),
            NoEnv, Setup("""{ "TempFolder": "T:\\" }"""));
        Assert.That(path, Is.EqualTo(@"R:\Apps"));
    }

    [Test]
    public void ReleaseApp_IsRepoUnderRelease()
    {
        Assert.That(WorkspacePaths.ReleaseApp("MindAttic.Vault"),
            Is.EqualTo(Path.Combine(WorkspacePaths.Release, "MindAttic.Vault")));
        Assert.Throws<ArgumentException>(() => WorkspacePaths.ReleaseApp(" "));
    }

    [TestCase(@"D:\Projects\MindAttic\", @"D:\Projects\MindAttic")]
    [TestCase(@" R: ", @"R:\")]
    [TestCase(@"R:\", @"R:\")]
    [TestCase(@"/home/me/work/", @"/home/me/work")]
    public void Normalize_DropsTrailingSeparator_ExceptDriveRoot(string input, string expected)
    {
        Assert.That(WorkspacePaths.Normalize(input), Is.EqualTo(expected));
    }
}
