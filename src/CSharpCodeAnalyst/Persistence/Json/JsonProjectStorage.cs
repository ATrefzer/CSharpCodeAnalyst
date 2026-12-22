using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CSharpCodeAnalyst.Persistence.Contracts;
using CSharpCodeAnalyst.Persistence.Dto;
using CSharpCodeAnalyst.Shared;

namespace CSharpCodeAnalyst.Persistence.Json;

/// <summary>
///     JSON-file based implementation of <see cref="IProjectStorage" />.
///     Pure I/O — no UI dependency, no file dialogs, no notifications, no events.
/// </summary>
public class JsonProjectStorage : IProjectStorage
{
    private ProjectData? _snapshot;

    public bool HasSnapshot => _snapshot != null;

    /// <inheritdoc />
    public async Task<Result<ProjectData>> LoadFromFileAsync(string filePath)
    {
        try
        {
            var projectData = await Task.Run(() => DeserializeProject(filePath));
            return Result<ProjectData>.Success(projectData);
        }
        catch (Exception ex)
        {
            return Result<ProjectData>.Failure(ex);
        }
    }

    /// <inheritdoc />
    public Result SaveToFile(ProjectData data, string filePath)
    {
        try
        {
            SerializeProject(data, filePath);
            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(ex);
        }
    }

    /// <inheritdoc />
    public void CreateSnapshot(ProjectData data)
    {
        _snapshot = data;
    }

    /// <inheritdoc />
    public Result<ProjectData> RestoreSnapshot()
    {
        if (_snapshot is null)
        {
            return Result<ProjectData>.Failure(new InvalidOperationException("No snapshot available."));
        }

        return Result<ProjectData>.Success(_snapshot);
    }

    private static ProjectData DeserializeProject(string filePath)
    {
        ReadOnlySpan<byte> utf8Json = File.ReadAllBytes(filePath);
        var bom = Encoding.UTF8.Preamble;
        if (utf8Json.StartsWith(bom))
        {
            utf8Json = utf8Json[bom.Length..];
        }

        // Before the content: a file of another format may not even fit into ProjectData.
        // FormatVersion is written first, so scanning top-level properties avoids parsing the whole file twice.
        var formatVersion = ReadFormatVersion(utf8Json);
        ProjectFormat.EnsureReadable(formatVersion);

        var options = new JsonSerializerOptions
        {
            ReferenceHandler = ReferenceHandler.Preserve
        };
        return JsonSerializer.Deserialize<ProjectData>(utf8Json, options)
               ?? throw new InvalidOperationException("Failed to deserialize project");
    }

    private static void SerializeProject(ProjectData projectData, string filePath)
    {
        projectData.FormatVersion = ProjectFormat.Current;

        var options = new JsonSerializerOptions { WriteIndented = false };
        var json = JsonSerializer.Serialize(projectData, options);
        File.WriteAllText(filePath, json);
    }

    /// <summary>
    ///     Reads the root <see cref="ProjectData.FormatVersion" /> property without deserializing the whole
    ///     file. Stops as soon as the property is seen (first property in current files); returns 0 when absent.
    /// </summary>
    private static int ReadFormatVersion(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return 0;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            if (reader.ValueTextEquals("FormatVersion"u8))
            {
                if (!reader.Read())
                {
                    break;
                }

                return reader.TokenType == JsonTokenType.Number ? reader.GetInt32() : 0;
            }

            if (!reader.Read())
            {
                break;
            }

            reader.Skip();
        }

        return 0;
    }
}
