using System.IO;
using CSharpCodeAnalyst.Persistence.Dto;
using CSharpCodeAnalyst.Resources;

namespace CSharpCodeAnalyst.Persistence;

/// <summary>
///     The version of the project file format. It is written into every project file and checked before
///     the content is read, so a file that does not fit gives a clear message instead of a JSON error or a
///     project with parts silently missing.
///     <para>
///         It is not the version of the application. When the format changes:
///     </para>
///     <list type="bullet">
///         <item>An added property with a useful default needs no new version.</item>
///         <item>
///             Raise <see cref="Current" /> when an older application would misread the new file or lose data
///             when saving it again.
///         </item>
///         <item>
///             Raise <see cref="OldestReadable" /> as well when this application can no longer read the old
///             files.
///         </item>
///     </list>
/// </summary>
public static class ProjectFormat
{
    /// <summary>The version this application writes, and the newest one it can read.</summary>
    public const int Current = 1;

    /// <summary>
    ///     The oldest version this application can read. 0 stands for the files saved before the version
    ///     existed; they have no <see cref="ProjectData.FormatVersion" />.
    /// </summary>
    public const int OldestReadable = 0;

    /// <summary>Throws with a message for the user when a file of the given version cannot be read.</summary>
    public static void EnsureReadable(int version, int oldestReadable = OldestReadable, int current = Current)
    {
        if (version > current)
        {
            throw new InvalidDataException(string.Format(Strings.ProjectFormat_TooNew_Message, version, current));
        }

        if (version < oldestReadable)
        {
            throw new InvalidDataException(string.Format(Strings.ProjectFormat_TooOld_Message, version, oldestReadable));
        }
    }
}
