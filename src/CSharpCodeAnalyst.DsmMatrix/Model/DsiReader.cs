using System.IO;
using System.IO.Compression;
using System.Xml;
using CSharpCodeAnalyst.DsmMatrix.Resources;

namespace CSharpCodeAnalyst.DsmMatrix.Model;

/// <summary>
///     Reads a DSI file, the XML exchange format that DsmSuite defines and our own DSI export writes: a flat list
///     of elements with dotted names, and a list of weighted relations between them. Safe to run on a worker
///     thread.
/// </summary>
public static class DsiReader
{
    private const string RootNode = "dsimodel";
    private const string ElementNode = "element";
    private const string RelationNode = "relation";

    /// <exception cref="InvalidDataException">The file is not a DSI file.</exception>
    public static DsmModel Read(string path)
    {
        using var file = File.OpenRead(path);
        if (!IsZipArchive(file))
        {
            return Read(file);
        }

        // DsmSuite optionally writes the XML as the only entry of a zip archive.
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.Entries.Count != 1)
        {
            throw new InvalidDataException(Strings.DsiInvalid_Message);
        }

        using var entry = archive.Entries[0].Open();
        return Read(entry);
    }

    public static DsmModel Read(Stream stream)
    {
        var builder = new DsmModelBuilder();
        var elementsByPath = new Dictionary<string, DsmElement>();
        var elementsById = new Dictionary<string, DsmElement>();
        var relations = new List<(string Consumer, string Provider, int Weight)>();

        try
        {
            using var reader = XmlReader.Create(stream);
            if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != RootNode)
            {
                throw new InvalidDataException(Strings.DsiInvalid_Message);
            }

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                switch (reader.LocalName)
                {
                    case ElementNode:
                        elementsById[Required(reader, "id")] = AddElement(builder, elementsByPath,
                            Required(reader, "name"), reader.GetAttribute("type") ?? string.Empty);
                        break;

                    case RelationNode:
                        var weight = int.TryParse(reader.GetAttribute("weight"), out var value) ? value : 1;
                        relations.Add((Required(reader, "from"), Required(reader, "to"), weight));
                        break;
                }
            }
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(Strings.DsiInvalid_Message, ex);
        }

        // Resolved at the end, so the order of the two sections does not matter. A relation to an element that
        // is not in the file is dropped.
        foreach (var (consumerId, providerId, weight) in relations)
        {
            if (elementsById.TryGetValue(consumerId, out var consumer) &&
                elementsById.TryGetValue(providerId, out var provider))
            {
                builder.AddDependency(consumer, provider, weight);
            }
        }

        return builder.Build();
    }

    /// <summary>
    ///     The format has no parent information. The hierarchy is encoded in the dots of the name, and levels
    ///     without an element of their own are created on the way.
    /// </summary>
    private static DsmElement AddElement(DsmModelBuilder builder, Dictionary<string, DsmElement> elementsByPath,
        string name, string typeName)
    {
        DsmElement? parent = null;
        var path = string.Empty;

        foreach (var part in SplitName(name.TrimStart(' ', '.')))
        {
            path = path.Length == 0 ? part : $"{path}.{part}";
            if (!elementsByPath.TryGetValue(path, out var element))
            {
                element = builder.AddElement(part, string.Empty, parent);
                elementsByPath[path] = element;
            }

            parent = element;
        }

        // The element may already exist because one of its children came first.
        parent!.TypeName = typeName;
        return parent;
    }

    /// <summary>
    ///     Splits a name into its levels. A dot can also be part of a name: our own export writes the
    ///     constructor of A.B as "A.B..ctor".
    /// </summary>
    private static IEnumerable<string> SplitName(string fullName)
    {
        var dots = string.Empty;
        var hasParts = false;
        foreach (var part in fullName.Split('.'))
        {
            if (part.Length == 0)
            {
                dots += '.';
                continue;
            }

            hasParts = true;
            yield return dots + part;
            dots = string.Empty;
        }

        if (!hasParts)
        {
            yield return fullName;
        }
    }

    private static string Required(XmlReader reader, string attribute)
    {
        return reader.GetAttribute(attribute) ?? throw new InvalidDataException(Strings.DsiInvalid_Message);
    }

    private static bool IsZipArchive(Stream stream)
    {
        Span<byte> start = stackalloc byte[4];
        var read = stream.ReadAtLeast(start, start.Length, false);
        stream.Position = 0;
        return read == start.Length && start.SequenceEqual("PK\u0003\u0004"u8);
    }
}
