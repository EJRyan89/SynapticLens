using System.IO.Abstractions.TestingHelpers;

namespace SynapticLens.Api.Tests;

/// <summary>
/// How the worker apphost is found, on the platform running the test and on the one that is not.
/// </summary>
/// <remarks>
/// The apphost's file name is the whole subject: a self-contained publish emits
/// <c>SynapticLens.Hl7.Worker.exe</c> on Windows and an extensionless <c>SynapticLens.Hl7.Worker</c> elsewhere.
/// Getting it wrong does not throw. The publish writes the managed dll beside the apphost — confirmed against a
/// real <c>linux-x64</c> publish, not assumed — so a resolver that misses the apphost finds the dll instead and
/// returns a <c>dotnet</c> launcher that needs a shared runtime the deployment does not ship. Hence a case per
/// platform, and a case for the dll sitting beside the apphost, with the names written out rather than taken
/// from the production constant.
/// </remarks>
public class WorkerLauncherResolverTests
{
    #region Non-Public Data Members

    private const string BaseDirectory = "/app";

    #endregion

    #region Non-Public Properties/Methods

    private static MockFileSystem FileSystemWith(params string[] fileNames)
    {
        MockFileSystem fileSystem = new();
        fileSystem.AddDirectory(BaseDirectory);
        foreach (string fileName in fileNames)
        {
            fileSystem.AddFile(
                fileSystem.Path.Combine(BaseDirectory, fileName),
                new MockFileData(string.Empty));
        }

        return fileSystem;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void WindowsPrefersTheDotExeApphost()
    {
        MockFileSystem fileSystem = FileSystemWith("SynapticLens.Hl7.Worker.exe");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows: true);

        Assert.NotNull(launcher);
        Assert.EndsWith("SynapticLens.Hl7.Worker.exe", launcher.Value.FileName);
        Assert.Empty(launcher.Value.Args);
    }

    [Fact]
    public void ElsewherePrefersTheExtensionlessApphost()
    {
        MockFileSystem fileSystem = FileSystemWith("SynapticLens.Hl7.Worker");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows: false);

        Assert.NotNull(launcher);
        Assert.EndsWith("SynapticLens.Hl7.Worker", launcher.Value.FileName);
        Assert.Empty(launcher.Value.Args);
    }

    // A publish for one platform can be sitting in the directory while the host is the other — a stale tree, or
    // a cross-publish. Selecting it would hand the process an executable it cannot run, which is worse than
    // falling back, so the name is required to match the platform rather than merely to exist.
    [Fact]
    public void ElsewhereIgnoresADotExeApphost()
    {
        MockFileSystem fileSystem = FileSystemWith("SynapticLens.Hl7.Worker.exe");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows: false);

        Assert.Null(launcher);
    }

    [Fact]
    public void WindowsIgnoresAnExtensionlessApphost()
    {
        MockFileSystem fileSystem = FileSystemWith("SynapticLens.Hl7.Worker");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows: true);

        Assert.Null(launcher);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheDllFallsBackToTheSharedRuntimeOnEitherPlatform(bool isWindows)
    {
        MockFileSystem fileSystem = FileSystemWith("SynapticLens.Hl7.Worker.dll");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows);

        Assert.NotNull(launcher);
        Assert.Equal("dotnet", launcher.Value.FileName);
        Assert.EndsWith("SynapticLens.Hl7.Worker.dll", Assert.Single(launcher.Value.Args));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingPublishedRunsInProcess(bool isWindows)
    {
        MockFileSystem fileSystem = FileSystemWith();

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows);

        Assert.Null(launcher);
    }

    // The apphost wins when both are present: a self-contained publish emits the dll beside it, so the dll
    // existing is not evidence that a shared runtime is what should be used.
    [Fact]
    public void TheApphostWinsOverADllBesideIt()
    {
        MockFileSystem fileSystem = FileSystemWith(
            "SynapticLens.Hl7.Worker",
            "SynapticLens.Hl7.Worker.dll");

        (string FileName, string[] Args)? launcher =
            WorkerLauncherResolver.Resolve(fileSystem, BaseDirectory, isWindows: false);

        Assert.NotNull(launcher);
        Assert.EndsWith("SynapticLens.Hl7.Worker", launcher.Value.FileName);
        Assert.Empty(launcher.Value.Args);
    }

    #endregion
}
