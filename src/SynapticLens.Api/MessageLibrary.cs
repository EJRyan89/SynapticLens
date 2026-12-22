using System.IO.Abstractions;
using System.Text;
using SynapticLens.Api.Endpoints;
using SynapticLens.Core.Refusals;

namespace SynapticLens.Api;

/// <summary>
/// A stored HL7 file in the message library folder: a .hl7, .txt or .msg file.
/// </summary>
public sealed record LibraryFile(string FileName, string FilePath, long SizeBytes, DateTimeOffset ModifiedUtc);

/// <summary>
/// Reads and writes the user-configured message library folder (the <c>hl7.simulator.libraryPath</c> setting):
/// the on-disk store of reusable HL7 messages/streams the Simulator can be populated from. The folder path is
/// supplied per call by the client (it lives in the Electron settings file, not the backend), as a
/// <see cref="LocalUserPath"/>: the folder is the user's own choice, opened as given.
/// </summary>
public sealed class MessageLibrary
{
    #region Non-Public Data Members

    private readonly IFileSystem _fileSystem;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Whether <paramref name="fileName"/> is one of the kinds this folder holds, compared without regard to case.
    /// </summary>
    private static bool IsLibraryFile(string fileName)
        => Extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    #endregion

    #region Public Interface

    /// <summary>
    /// The file kinds the library folder holds: what it lists, what it will delete, and what a saved name may
    /// already end in.
    /// </summary>
    /// <remarks>
    /// <c>.hl7</c> is what this app writes, but HL7 exports are as often named <c>.txt</c> or <c>.msg</c> — the NIST
    /// reference messages are <c>.txt</c> — and a folder showing <c>.hl7</c> alone hides exactly the files a user
    /// expects to find in it. Listing and deleting share the one list so that every row the folder shows has the
    /// same controls.
    /// </remarks>
    public static IReadOnlyList<string> Extensions { get; } = [".hl7", ".txt", ".msg"];

    /// <summary>
    /// Creates a library over the given file system.
    /// </summary>
    /// <param name="fileSystem">
    /// The store to read and write. Abstracted so the listing rules — the extension filter, the name ordering,
    /// and the size and timestamp each entry reports — can be tested without a real directory.
    /// </param>
    public MessageLibrary(IFileSystem fileSystem)
        => _fileSystem = fileSystem;

    /// <summary>
    /// List the library files — any of <see cref="Extensions"/> — in <paramref name="dir"/>. A null
    /// <paramref name="dir"/> yields an empty list: no folder is configured, which is not a failure.
    /// </summary>
    /// <exception cref="NotFoundRefusal">
    /// <paramref name="dir"/> names a folder that does not exist. Refused rather than listed as empty, because an
    /// empty list reads as "no files here" — true of nothing when the folder is a renamed one or a share that went
    /// offline, and the one wording that sends the user looking for files rather than for the folder.
    /// </exception>
    public IReadOnlyList<LibraryFile> List(LocalUserPath? dir)
    {
        if (dir is null)
        {
            return [];
        }

        if (!_fileSystem.Directory.Exists(dir.Value))
        {
            throw new NotFoundRefusal(
                EndpointRefusalKinds.LibraryDirNotFound,
                $"The library folder '{dir.Value}' does not exist.",
                new Dictionary<string, string> { ["path"] = dir.Value });
        }

        return [.. _fileSystem.Directory.EnumerateFiles(dir.Value, "*", SearchOption.TopDirectoryOnly)
            .Where(p => IsLibraryFile(_fileSystem.Path.GetFileName(p)))
            .Select(p =>
            {
                IFileInfo fi = _fileSystem.FileInfo.New(p);
                return new LibraryFile(fi.Name, fi.FullName, fi.Length, fi.LastWriteTimeUtc);
            })
            .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Write <paramref name="content"/> to <paramref name="fileName"/> inside <paramref name="dir"/> (created
    /// if needed). The name is reduced to its leaf and given a <c>.hl7</c> extension unless it already ends in one
    /// of <see cref="Extensions"/>. Returns the full path.
    /// </summary>
    /// <remarks>
    /// Both arguments are request fields, so a missing one is refused by name rather than by an argument guard:
    /// the host answers anything but a refusal as an empty 500, which tells the user nothing about a mistake
    /// they can put right.
    /// </remarks>
    /// <exception cref="InvalidRequestRefusal">
    /// <paramref name="dir"/> is null, or <paramref name="fileName"/> names no file — it is blank, or nothing is
    /// left of it once reduced to its leaf. Checked before anything is created on disk.
    /// </exception>
    public string Save(LocalUserPath? dir, string fileName, string content)
    {
        if (dir is null)
        {
            throw new InvalidRequestRefusal(EndpointRefusalKinds.LibraryDirRequired, "Dir is required.");
        }

        string safe = string.IsNullOrWhiteSpace(fileName)
            ? string.Empty
            : _fileSystem.Path.GetFileName(fileName.Trim()); // strip any path segments
        if (string.IsNullOrWhiteSpace(safe))
        {
            throw new InvalidRequestRefusal(
                EndpointRefusalKinds.LibraryFileNameRequired, "Enter a file name to save under.");
        }

        _fileSystem.Directory.CreateDirectory(dir.Value);
        if (!IsLibraryFile(safe))
        {
            safe += ".hl7";
        }

        string full = _fileSystem.Path.Combine(dir.Value, safe);
        _fileSystem.File.WriteAllText(full, content, new UTF8Encoding(false));
        return full;
    }

    /// <summary>
    /// Delete <paramref name="fileName"/> from inside <paramref name="dir"/>. Returns true if a file was removed.
    /// </summary>
    /// <remarks>
    /// <b>Takes a folder and a name rather than a path, and that is the guard.</b> The name is reduced to its
    /// leaf exactly as <see cref="Save"/> reduces it, so a traversal or a rooted path names a file inside
    /// <paramref name="dir"/> or nothing at all — there is no arrangement of the argument that reaches outside.
    /// Taking a whole path instead cannot be made safe by inspecting it: the caller is a request parameter, and
    /// every HL7 file on the machine satisfies an extension check. The check against <see cref="Extensions"/> that
    /// remains only keeps a delete to the kinds of file the folder lists.
    /// <para>
    /// Reducing rather than rejecting is deliberate, and it is why <c>Path.Combine</c> is not load-bearing
    /// here: <c>Combine</c> <em>discards</em> its first argument when the second is rooted, so a rooted name
    /// would escape a confinement built on it alone.
    /// </para>
    /// </remarks>
    public bool Delete(LocalUserPath? dir, string? fileName)
    {
        if (dir is null || string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string safe = _fileSystem.Path.GetFileName(fileName.Trim());
        if (!IsLibraryFile(safe))
        {
            return false;
        }

        string full = _fileSystem.Path.Combine(dir.Value, safe);
        if (!_fileSystem.File.Exists(full))
        {
            return false;
        }

        _fileSystem.File.Delete(full);
        return true;
    }

    #endregion
}
