global using System.IO;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Media = System.Windows.Media;
using Wpf = System.Windows;

namespace RibbonEditor;

internal sealed class VectorIcons
{
    private readonly Wpf.ResourceDictionary? resources;
    public string? Warning { get; }
    public int Count => resources?.Count ?? 0;
    public IEnumerable<string> Names => resources?.Keys.OfType<string>()
        .Where(key => key.StartsWith("Brush.CommandGallery.")) ?? [];

    public VectorIcons(TeklaVersion version)
    {
        try
        {
            using var library = Catalog.OpenResources(version, "Tekla.Structures.Ui.WpfKit");
            if (library == null) return;
            library.GetResourceData("resources/icons/commandicons.baml", out _, out var data);
            using var stream = new MemoryStream(data, 4, data.Length - 4);
            using var reader = new System.Windows.Baml2006.Baml2006Reader(stream);
            resources = (Wpf.ResourceDictionary)XamlReader.Load(reader);
        }
        catch (Exception error) when (error is XamlParseException or System.Xaml.XamlException or IOException
            or ArgumentException or NotSupportedException or BadImageFormatException or UnauthorizedAccessException)
        {
            Warning = error.GetBaseException().Message;
        }
    }

    public Bitmap? Render(string key, int size)
    {
        if (resources == null || !key.StartsWith("Brush.", StringComparison.Ordinal)) return null;
        if (resources[key] is not Media.Brush brush) return null;
        var visual = new Media.DrawingVisual();
        using (var context = visual.RenderOpen())
            context.DrawRectangle(brush, null, new Wpf.Rect(0, 0, size, size));
        var target = new RenderTargetBitmap(size, size, 96, 96, Media.PixelFormats.Pbgra32);
        target.Render(visual);
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var bits = bitmap.LockBits(new Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try { target.CopyPixels(Wpf.Int32Rect.Empty, bits.Scan0, bits.Stride * size, bits.Stride); }
        finally { bitmap.UnlockBits(bits); }
        return bitmap;
    }
}


