using System.Resources;
using System.Text;
using System.Xml.Linq;

namespace RibbonEditor;

internal sealed class TeklaVisuals : IDisposable
{
    private readonly Dictionary<string, string> strings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, XElement> definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> brushes = new(StringComparer.OrdinalIgnoreCase);
    private Lazy<VectorIcons>? vectors;
    private readonly HashSet<string> missing = new();
    public IEnumerable<string> Gallery()
    {
        foreach (var name in images.Keys.Where(k => k.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            yield return "gallery:" + name;
        foreach (var name in vectors?.Value.Names ?? [])
            yield return "resource:" + name;
    }

    private readonly Dictionary<string, string> galleryIds = new(StringComparer.OrdinalIgnoreCase);
    public string GalleryLabel(string reference)
    {
        var key = reference[(reference.IndexOf(':') + 1)..];
        return galleryIds.TryGetValue(key, out var id)
            ? Caption(id, "ShortText", Catalog.Humanize(id)) : "";
    }

    public static TeklaVisuals Load(TeklaVersion version)
    {
        var result = new TeklaVisuals { vectors = new(() => new VectorIcons(version)) };
        try
        {
            using var feature = Catalog.OpenResources(version, @"Features\TeklaStructuresWPFFeature");
            if (feature != null)
            {
                foreach (var key in Keys(feature).Where(k => k.EndsWith("/locales/ru-ru.baml")))
                {
                    feature.GetResourceData(key, out _, out var data);
                    result.ReadStrings(data);
                }
            }
            using var resources = Catalog.OpenResources(version);
            if (resources == null) return result;
            foreach (var command in Catalog.ReadResource(resources, "commands/all.xml").Descendants("Command"))
            {
                if (command.Attribute("Id") is not { } id) continue;
                result.definitions[id.Value] = command;
                foreach (var field in new[] { "ScalableIcon", "BigIcon", "SmallIcon" })
                    if (command.Attribute(field) is { } linked) result.galleryIds.TryAdd(linked.Value, id.Value);
                if (command.Attribute("ScalableIcon") is { } brush && command.Attribute("BigIcon") is { } icon)
                    result.brushes[brush.Value] = icon.Value;
            }
            result.ReadAdditionalLabels(version);
            foreach (var key in Keys(resources).Where(k => k.StartsWith("icons/") && k.EndsWith(".png")))
            {
                resources.GetResourceData(key, out _, out var bytes);
                using var stream = new MemoryStream(bytes, 4, bytes.Length - 4);
                using var original = Image.FromStream(stream);
                result.images.Add(key[6..], new Bitmap(original));
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or BadImageFormatException or UnauthorizedAccessException or FormatException)
        {
            result.Warning = ex.Message;
        }
        return result;
    }

    public string? Warning { get; private set; }

    private void ReadAdditionalLabels(TeklaVersion version)
    {
        var path = Path.Combine(version.Install, "bin", "TeklaStructures.aid");
        if (!File.Exists(path)) return;
        var data = File.ReadAllBytes(path);
        // Some command captions live in the multilingual AID table instead of WPF.
        var keys = definitions.Values.SelectMany(command => command.Attributes())
            .Where(a => a.Name.LocalName is "FullText" or "ShortText" && a.Value.StartsWith("translation:"))
            .Select(a => a.Value[12..]).Where(k => !strings.ContainsKey(k)).ToHashSet();
        var offset = 0;
        while (offset < data.Length && keys.Count > 0)
        {
            var end = Array.IndexOf(data, (byte)0, offset);
            if (end < 0) break;
            if (end - offset is > 4 and < 160 && data[offset] is (byte)'a' or (byte)'l' or (byte)'r')
            {
                var key = Encoding.UTF8.GetString(data, offset, end - offset);
                if (keys.Contains(key))
                {
                    var next = Array.IndexOf(data, (byte)0, end + 1);
                    if (next < 0) break;
                    var label = Encoding.UTF8.GetString(data, end + 1, next - end - 1);
                    if (label.Any(c => c is >= 'А' and <= 'я'))
                    {
                        strings[key] = label;
                        keys.Remove(key);
                    }
                }
            }
            offset = end + 1;
        }
    }

    private static IEnumerable<string> Keys(ResourceReader reader)
    {
        var iterator = reader.GetEnumerator();
        while (iterator.MoveNext())
            if (iterator.Key is string key) yield return key;
    }

    // WPF stores dictionary keys as StringInfo records. Each DefAttributeKeyString
    // holds a key ID and an offset relative to the start of the value section.
    private void ReadStrings(byte[] data)
    {
        int start = data.AsSpan().IndexOf(new byte[] { 0x26, 9, 0, 0, 0, 0, 0, 0, 0, 0 });
        if (start < 0) return;
        var values = start;
        while (values + 10 <= data.Length && data[values] == 0x26 && data[values + 1] == 9)
            values += 10;
        using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
        for (int position = 4; position < start - 5; position++)
        {
            if (data[position] != 0x20) continue;
            reader.BaseStream.Position = position + 1;
            var length = reader.Read7BitEncodedInt();
            var end = position + 1 + length;
            if (length < 5 || end > start) continue;
            var index = reader.ReadUInt16();
            var record = start + index * 10;
            if (record >= values || BitConverter.ToUInt16(data, record + 2) != index) continue;
            int size = reader.Read7BitEncodedInt();
            if (size <= 0 || reader.BaseStream.Position + size != end) continue;
            var key = Encoding.UTF8.GetString(reader.ReadBytes(size));
            var offset = values + BitConverter.ToInt32(data, record + 4);
            if (offset < values || offset > data.Length - 7 || data[offset] != 3 || data[offset + 4] != 0x11) continue;
            reader.BaseStream.Position = offset + 5;
            reader.Read7BitEncodedInt();
            strings[key] = reader.ReadString();
            position = end - 1;
        }
    }

    public string Translate(string value) => value.StartsWith("translation:")
        ? strings.GetValueOrDefault(value[12..], value[12..].Replace("ribbon_", "").Replace("albl_", "").Replace('_', ' '))
        : value;

    public string Caption(string id, string field, string fallback)
    {
        if (!definitions.TryGetValue(id, out var command))
            return strings.GetValueOrDefault($"Commands.{id}.{field}", id == "Common.Save" ? "Сохранить" : fallback);
        var name = (string?)command.Attribute(field) ?? (string?)command.Attribute("FullText");
        if (name == null) return fallback;
        return name.StartsWith("translation:") ? strings.GetValueOrDefault(name[12..], fallback) : name;
    }

    private Bitmap? Vector(string key, bool large)
    {
        if (vectors == null || !key.StartsWith("Brush.") || missing.Contains(key)) return null;
        var size = large ? 36 : 24;
        var cacheKey = $"{key}@{size}";
        if (images.TryGetValue(cacheKey, out var cached)) return cached;
        try
        {
            var bitmap = vectors.Value.Render(key, size);
            if (bitmap != null) return images[cacheKey] = bitmap;
            Warning ??= vectors.Value.Warning;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException
            or System.Windows.Markup.XamlParseException or System.Xaml.XamlException)
        {
            Warning ??= error.Message;
        }
        missing.Add(key);
        return null;
    }

    public Bitmap? Icon(string id, string reference, bool large)
    {
        definitions.TryGetValue(id, out var command);
        var key = reference.Replace("resource:", "").Replace("gallery:", "");
        if (reference.StartsWith("command:") || reference == "")
        {
            if (command == null) return id switch
            {
                "Common.Save" => Vector("Brush.CommandGallery.QuickSave", large) ?? ByStem("save", large),
                "Modeling.OpenBuildingHierarchy" => Vector("Brush.CommandGallery.Hierarchy", large),
                "LockManager.ObjectLocks" => Vector("Brush.CommandGallery.ManageLock", large) ?? ByStem("lock", large),
                "Visualizer.VisualizeAll" => Vector("Brush.CommandGallery.TrimBIMvisualizerAll", large),
                _ => null
            };
            var field = reference.Length == 0 ? "" : reference[8..];
            if (field is "SmallIcon" or "BigIcon") large = field == "BigIcon";
            if (field == "ScalableIcon" && command.Attribute(field) is { } scalable
                && Vector(scalable.Value, large) is { } rendered) return rendered;
            key = (string?)command.Attribute(large ? "BigIcon" : "SmallIcon")
                ?? (string?)command.Attribute("BigIcon") ?? (string?)command.Attribute("SmallIcon")
                ?? (string?)command.Attribute("ScalableIcon") ?? "";
        }
        if (images.TryGetValue(key, out var bitmap)) return bitmap;
        if (Vector(key, large) is { } vector) return vector;
        if (command?.Attribute("ScalableIcon") is { } icon && Vector(icon.Value, large) is { } fallback)
            return fallback;
        if (brushes.TryGetValue(key, out var file) && images.TryGetValue(file, out bitmap)) return bitmap;
        var stem = key.Split('.').Last() switch
        {
            "SteelWeld" => "weld",
            "EditSurface" => "surface",
            "EditCompare" => "compare",
            "ViewCreateViewOfModel" => "createviewofmodel",
            "ViewWorkarea" => "workarea",
            "ViewNavigate" => "navigate",
            "ViewZoom" => "zoom",
            "DrawRepDrawingMulti" => "drawingmulti",
            var other => other
        };
        var result = ByStem(stem, large);
        if (result != null || command == null) return result;
        if (reference.StartsWith("resource:")) return Icon(id, "", large);
        return ByStem(id switch
        {
            "Common.Save_Drawing" => "save",
            "Visualizer.VisualizeAll" => "trimbimvisualizer",
            "LockManager.ObjectLocks" => "lock",
            _ => id.Split('.').Last()
        }, large);
    }

    private Bitmap? ByStem(string stem, bool large) =>
        images.GetValueOrDefault(stem + (large ? "_32.png" : "_16.png"))
        ?? images.GetValueOrDefault(stem + "_32.png") ?? images.GetValueOrDefault(stem + "_16.png");

    public void Dispose()
    {
        foreach (var bitmap in images.Values) bitmap.Dispose();
        images.Clear();
    }
}
