using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RibbonEditor;

sealed record CommandEntry(string Id, string Name)
{
    public override string ToString() => $"{Name}     |     {Id}";
}

static class Catalog
{
    public static string Humanize(string id) => Regex.Replace(id.Split('.').Last(), "(?<=[a-z0-9])(?=[A-Z])|_", " ");

    public static IEnumerable<KeyValuePair<string, string>> ReadCommands(XDocument doc)
    {
        foreach (var node in doc.Descendants())
        {
            var id = (string?)node.Attribute("Command");
            if (node.Name.LocalName == "Command") id ??= (string?)node.Attribute("Id");
            if (string.IsNullOrWhiteSpace(id)) continue;
            var name = (string?)node.Attribute("FullText") ?? (string?)node.Attribute("ShortText");
            if (string.IsNullOrWhiteSpace(name) || name.Contains(':')) name = Humanize(id);
            yield return new(id, name);
        }
    }

    public static IEnumerable<KeyValuePair<string, string>> ReadList(string path)
    {
        foreach (var line in File.ReadLines(path))
        {
            var fields = line.Trim().Split('\t', 2);
            if (fields[0].Length == 0 || fields[0].StartsWith('#')) continue;
            yield return new(fields[0], fields.Length == 2 ? fields[1].Trim() : Humanize(fields[0]));
        }
    }

    public static (Dictionary<string, string> Commands, int FileCount) FromInstallation(TeklaVersion version)
    {
        var commands = new Dictionary<string, string>(StringComparer.Ordinal);
        var count = 0;
        void Add(XDocument doc)
        {
            foreach (var (id, name) in ReadCommands(doc))
                if (!commands.ContainsKey(id) || name != Humanize(id)) commands[id] = name;
            count++;
        }

        try
        {
            using var resources = OpenResources(version);
            if (resources != null) Add(ReadResource(resources, "commands/all.xml"));
        }
        catch (Exception error) when (ResourceError(error)) { }

        foreach (var path in version.XmlSources())
        {
            try
            {
                var doc = RibbonFile.Read(path);
                if (doc.Descendants().Any(e => e.Attribute("Command") != null || e.Name.LocalName == "Command")) Add(doc);
            }
            catch (Exception error) when (ResourceError(error)) { }
        }
        return (commands, count);
    }

    public static string[] BuiltInNames(TeklaVersion version)
    {
        try
        {
            using var resources = OpenResources(version);
            if (resources == null) return [];
            var names = new List<string>();
            var iterator = resources.GetEnumerator();
            while (iterator.MoveNext())
            {
                if (iterator.Key is string key && key.StartsWith("ribbons/") && key.EndsWith(".xml"))
                    names.Add(key);
            }
            return names.Order().ToArray();
        }
        catch (Exception error) when (ResourceError(error)) { return []; }
    }

    public static XDocument LoadBuiltIn(TeklaVersion version, string key)
    {
        using var resources = OpenResources(version);
        if (resources == null) throw new InvalidDataException("Ресурсы Tekla недоступны.");
        return ReadResource(resources, key);
    }

    private static bool ResourceError(Exception error) => error is IOException or UnauthorizedAccessException
        or XmlException or ArgumentException or BadImageFormatException or NotSupportedException;

    internal static ResourceReader? OpenResources(TeklaVersion version, string library = "TeklaStructuresResources")
    {
        if (version.Install.Length == 0) return null;
        var path = Path.Combine(version.Install, "bin", library + ".dll");
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var address = pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress;
        var section = pe.GetSectionData(address);
        foreach (var handle in metadata.ManifestResources)
        {
            var resource = metadata.GetManifestResource(handle);
            if (!resource.Implementation.IsNil ||
                metadata.GetString(resource.Name) != Path.GetFileName(library) + ".g.resources") continue;
            var offset = checked((int)resource.Offset);
            var size = section.GetReader(offset, 4).ReadInt32();
            return new ResourceReader(new MemoryStream(section.GetReader(offset + 4, size).ReadBytes(size)));
        }
        return null;
    }

    internal static XDocument ReadResource(ResourceReader resources, string name)
    {
        resources.GetResourceData(name, out var type, out var data);
        if ((type != "ResourceTypeCode.Stream" && type != "ResourceTypeCode.ByteArray") ||
            data.Length < 4 || BinaryPrimitives.ReadInt32LittleEndian(data) != data.Length - 4)
            throw new InvalidDataException($"Неподдерживаемый ресурс {name}.");
        using var stream = new MemoryStream(data, 4, data.Length - 4);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 20_000_000 });
        return XDocument.Load(reader);
    }
}

