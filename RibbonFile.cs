using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RibbonEditor;

record TeklaVersion(string Name, string Install, string Profile)
{
    private static readonly string Profiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Trimble", "Tekla Structures");

    public static TeklaVersion? FromFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
        var root = new DirectoryInfo(folder);
        if (root.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) && root.Parent != null) root = root.Parent;
        bool HasResources(DirectoryInfo dir) => File.Exists(Path.Combine(dir.FullName, "bin", "TeklaStructuresResources.dll"));
        if (!HasResources(root))
        {
            var candidates = root.EnumerateDirectories("20*").Where(HasResources).Take(2).ToArray();
            if (candidates.Length != 1) return null;
            root = candidates[0];
        }
        var name = root.Name;
        if (!Version.TryParse(name, out _))
        {
            var executable = Path.Combine(root.FullName, "bin", "TeklaStructures.exe");
            if (!File.Exists(executable)) return null;
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable);
            if (version.ProductMajorPart < 2000) return null;
            name = version.ProductMajorPart + ".0";
        }
        return new TeklaVersion(name, root.FullName, Path.Combine(Profiles, name));
    }

    public override string ToString() => Name;

    public static TeklaVersion[] Find()
    {
        using var versions = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Trimble\Tekla Structures");
        var profiles = Profiles;
        return (versions?.GetSubKeyNames() ?? [])
            .Concat(FilesUnder(profiles, "*", directories: true).Select(Path.GetFileName).OfType<string>())
            .Distinct()
            .Where(v => Version.TryParse(v, out _))
            .OrderByDescending(Version.Parse)
            .Select(v =>
            {
                using var setup = versions?.OpenSubKey(v + @"\setup");
                var main = setup?.GetValue("MainDir") as string;
                return new TeklaVersion(v, main is null ? "" : Path.Combine(main, v), Path.Combine(profiles, v));
            }).ToArray();
    }

    public static IEnumerable<string> FilesUnder(string folder, string pattern, bool directories = false)
    {
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = !directories };
        return directories ? Directory.EnumerateDirectories(folder, pattern, options)
            : Directory.EnumerateFiles(folder, pattern, options);
    }

    public IEnumerable<string> XmlSources() =>
        FilesUnder(Path.Combine(Profile, "UI"), "*.xml")
        .Concat(string.IsNullOrEmpty(Install) ? [] : FilesUnder(Path.Combine(Install, "Environments"), "*.xml")
            .Where(s => s.Split(Path.DirectorySeparatorChar).Any(p => p is "Ribbons" or "Commands")));
}

static class RibbonFile
{
    public static XDocument Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 20_000_000
        });
        return XDocument.Load(reader);
    }

    public static XDocument Blank(string title) => new(new XDeclaration("1.0", "utf-8", "yes"),
        new XElement("Ribbon", new XAttribute("Format", "2016i"), new XElement("QuickAccessToolbar"),
            new XElement("StaticTab"), Tab(title)));

    public static XElement Tab(string title) => new("Tab", new XAttribute("Header", title),
        new XAttribute("IsCollapsed", "false"), new XAttribute("IsUserDefined", "true"));

    public static int Number(XElement item, string key, int fallback = 0) =>
        int.TryParse((string?)item.Attribute(key), out var value) ? value : fallback;

    public static Rectangle Bounds(XElement element) => new(
        Number(element, "X"), Number(element, "Y"), Number(element, "Width", 1), Number(element, "Height", 1));

    public static void Place(XElement element, Rectangle bounds)
    {
        element.SetAttributeValue("X", bounds.X);
        element.SetAttributeValue("Y", bounds.Y);
        element.SetAttributeValue("Width", bounds.Width);
        element.SetAttributeValue("Height", bounds.Height);
    }

    public static bool IsItem(XElement element) => element.Attribute("X") != null && element.Attribute("Y") != null;

    public static bool Fits(XElement parent, XElement item, Rectangle bounds) =>
        !parent.Elements().Where(e => e != item && IsItem(e)).Any(e => Bounds(e).IntersectsWith(bounds));

    public static void Save(XDocument document, string target, string? source, ISet<string>? packed = null)
    {
        var folder = Path.GetDirectoryName(target)!;
        var copy = new XDocument(document);
        if (source != null && !string.Equals(folder, Path.GetDirectoryName(source), StringComparison.OrdinalIgnoreCase))
        {
            foreach (var icon in copy.Descendants().Attributes("Icon"))
            {
                if (packed?.Contains(icon.Value) == true || icon.Value.Contains(':') || Path.IsPathRooted(icon.Value) ||
                    !Path.HasExtension(icon.Value)) continue;
                var original = Path.GetFullPath(icon.Value, Path.GetDirectoryName(source)!);
                if (File.Exists(original)) icon.Value = Path.GetRelativePath(folder, original);
            }
        }
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        try
        {
            copy.Save(temporary);
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

