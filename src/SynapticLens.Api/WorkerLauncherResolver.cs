using System.IO.Abstractions;

namespace SynapticLens.Api;

/// <summary>
/// Decides how the out-of-process HL7 worker is launched, or that it cannot be.
/// </summary>
/// <remarks>
/// Extracted from a local function in <c>Program.cs</c> so it can be tested. Every fact it needs arrives as a
/// parameter — the file system and the platform included — because the branch worth testing is the one for the
/// platform the test is not running on.
/// <para>
/// The apphost's name is the whole subject: a self-contained publish writes
/// <c>SynapticLens.Hl7.Worker.exe</c> on Windows and an extensionless <c>SynapticLens.Hl7.Worker</c> elsewhere,
/// verified against a real <c>linux-x64</c> publish. It writes the managed dll beside either one, so the
/// dll existing is not evidence that a shared runtime is what should be used — which is why the apphost is
/// checked first and why the name must match the platform rather than merely exist. Getting that wrong does not
/// throw: the resolver simply reaches the <c>dotnet</c> fallback and hands back a launcher that needs a runtime
/// a self-contained deployment does not ship.
/// </para>
/// </remarks>
public static class WorkerLauncherResolver
{
    #region Non-Public Data Members

    private const string WorkerAssemblyName = "SynapticLens.Hl7.Worker";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Resolves the command that launches the worker, or null to run in-process.
    /// </summary>
    /// <param name="fileSystem">File system to probe for the published worker.</param>
    /// <param name="baseDirectory">Directory the Api was loaded from.</param>
    /// <param name="isWindows">Whether the host is Windows, which decides the apphost's file name.</param>
    /// <returns>The executable and its arguments, or null when no worker was found.</returns>
    public static (string FileName, string[] Args)? Resolve(
        IFileSystem fileSystem,
        string baseDirectory,
        bool isWindows)
    {
        // Prefer the self-contained worker apphost (packaged app, no shared runtime); fall back to
        // `dotnet <worker.dll>` for framework-dependent dev builds; null -> run in-process.
        string extension = isWindows ? ".exe" : string.Empty;
        string apphost = fileSystem.Path.Combine(baseDirectory, $"{WorkerAssemblyName}{extension}");
        if (fileSystem.File.Exists(apphost))
        {
            return (apphost, []);
        }

        string dll = fileSystem.Path.Combine(baseDirectory, $"{WorkerAssemblyName}.dll");
        return fileSystem.File.Exists(dll) ? ("dotnet", [dll]) : null;
    }

    #endregion
}
