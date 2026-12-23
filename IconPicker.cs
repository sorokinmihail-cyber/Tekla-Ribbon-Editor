using System.Security.Cryptography;
using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private readonly Dictionary<string, Bitmap> customImages = new(StringComparer.OrdinalIgnoreCase);

    private void ClearCustomIcons()
    {
        foreach (var image in customImages.Values) image.Dispose();
        customImages.Clear();
    }

    private static Bitmap ReadIcon(string path)
    {
        using var stream = File.OpenRead(path);
        if (Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            using var icon = new Icon(stream, 64, 64);
            return icon.ToBitmap();
        }
        using var image = Image.FromStream(stream, false, true);
        var side = Math.Clamp(Math.Max(image.Width, image.Height), 16, 256);
        var scale = Math.Min((float)side / image.Width, (float)side / image.Height);
        var bitmap = new Bitmap(side, side);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        var width = image.Width * scale;
        var height = image.Height * scale;
        graphics.DrawImage(image, (side - width) / 2, (side - height) / 2, width, height);
        return bitmap;
    }

    private Bitmap? CustomImage(string reference)
    {
        if (customImages.TryGetValue(reference, out var cached)) return cached;
        if (sourcePath == null || reference.Contains(':') || Path.IsPathRooted(reference)) return null;
        if (Path.GetExtension(reference).ToLowerInvariant() is not (".png" or ".bmp" or ".jpg" or ".jpeg" or ".ico"))
            return null;
        try
        {
            var path = Path.GetFullPath(reference, Path.GetDirectoryName(sourcePath)!);
            if (File.Exists(path)) return customImages[reference] = ReadIcon(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            return null;
        }
        return null;
    }

    private string ImportIcon(string path)
    {
        var image = ReadIcon(path);
        using var bytes = new MemoryStream();
        image.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
        var digest = Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..20];
        var reference = Path.Combine("Icons", digest + ".png");
        if (!customImages.TryAdd(reference, image)) image.Dispose();
        return reference;
    }

    private void ExportIconsAndSave(XDocument content, string path)
    {
        var copy = new XDocument(content);
        var folder = Path.GetDirectoryName(path)!;
        var created = new List<string>();
        var packed = new HashSet<string>();
        try
        {
            foreach (var group in copy.Descendants().Attributes("Icon").GroupBy(a => a.Value).ToArray())
            {
                if (!string.Equals(Path.GetDirectoryName(group.Key), "Icons", StringComparison.OrdinalIgnoreCase)) continue;
                var image = CustomImage(group.Key);
                if (image == null) continue;
                using var bytes = new MemoryStream();
                image.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
                var data = bytes.ToArray();
                var digest = Convert.ToHexString(SHA256.HashData(data))[..20];
                var relative = Path.Combine("Icons", digest + ".png");
                var destination = Path.Combine(folder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if (File.Exists(destination))
                {
                    if (!File.ReadAllBytes(destination).AsSpan().SequenceEqual(data))
                        throw new IOException("Файл значка уже занят другим изображением: " + destination);
                }
                else
                {
                    using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                    created.Add(destination);
                    file.Write(data);
                }
                packed.Add(relative);
                foreach (var attribute in group) attribute.Value = relative;
            }
            RibbonFile.Save(copy, path, sourcePath, packed);
        }
        catch
        {
            foreach (var file in created) File.Delete(file);
            throw;
        }
    }

    private bool ChooseIcon(XElement element)
    {
        using var picker = new Form
        {
            Text = "Значок кнопки", Font = Font, BackColor = Color.White, ClientSize = new Size(830, 555),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent
        };
        var query = new TextBox { PlaceholderText = "Название команды или значка", Bounds = new Rectangle(14, 15, 515, 30) };
        var type = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(540, 15, 275, 30) };
        type.Items.AddRange(["Все встроенные значки", "Векторные", "PNG"]);
        type.SelectedIndex = 0;
        var grid = new TableLayoutPanel { Bounds = new Rectangle(10, 55, 810, 375), ColumnCount = 5, RowCount = 4 };
        for (var i = 0; i < grid.ColumnCount; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));
        for (var i = 0; i < grid.RowCount; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / grid.RowCount));
        var info = new Label { Bounds = new Rectangle(16, 437, 575, 34), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        var pageLabel = new Label { Bounds = new Rectangle(646, 439, 115, 30), TextAlign = ContentAlignment.MiddleCenter };
        var all = visuals.Gallery().Select(key => (Key: key, Caption: visuals.GalleryLabel(key)))
            .OrderBy(i => i.Caption == "").ThenBy(i => i.Caption).ThenBy(i => i.Key).ToArray();
        var matches = all;
        var selection = (string?)element.Attribute("Icon") ?? "";
        int page = 0;
        int pageSize = grid.ColumnCount * grid.RowCount;
        using var hover = new ToolTip();
        Button AddAction(string text, int x, int y, Action action)
        {
            var button = Action(text, action);
            button.Location = new Point(x, y);
            button.Width = 45;
            picker.Controls.Add(button);
            return button;
        }
        void SelectIcon(string key)
        {
            selection = key;
            var caption = visuals.GalleryLabel(key);
            info.Text = caption.Length == 0 ? key : $"{caption}   •   {key}";
            foreach (Button b in grid.Controls)
                b.BackColor = (string?)b.Tag == key ? Color.LightBlue : Color.White;
        }
        void AcceptIcon()
        {
            if (selection.Length == 0) return;
            picker.DialogResult = DialogResult.OK;
        }
        var previous = AddAction("←", 598, 438, () => page--);
        var next = AddAction("→", 767, 438, () => page++);
        previous.Click += (_, _) => Display();
        next.Click += (_, _) => Display();
        void Display()
        {
            var pages = Math.Max(1, (matches.Length + pageSize - 1) / pageSize);
            page = Math.Clamp(page, 0, pages - 1);
            previous.Enabled = page > 0;
            next.Enabled = page + 1 < pages;
            pageLabel.Text = $"{page + 1} / {pages}";
            Rebuild(grid, () =>
            {
                foreach (var entry in matches.Skip(page * pageSize).Take(pageSize))
                {
                    var button = Action("", () => SelectIcon(entry.Key));
                    button.AutoSize = false;
                    button.Dock = DockStyle.Fill;
                    button.Tag = entry.Key;
                    button.AccessibleName = entry.Caption.Length == 0 ? entry.Key : entry.Caption;
                    var image = visuals.Icon("", entry.Key, true);
                    button.Paint += (_, e) =>
                    {
                        var area = button.ClientRectangle;
                        int labelHeight = entry.Caption.Length == 0 ? 0 : area.Height / 2;
                        var iconHeight = area.Height - labelHeight - 10;
                        if (image != null && iconHeight > 0)
                        {
                            var scale = Math.Min(1f, Math.Min((area.Width - 8f) / image.Width, (float)iconHeight / image.Height));
                            int width = (int)(image.Width * scale);
                            int height = (int)(image.Height * scale);
                            e.Graphics.DrawImage(image, (area.Width - width) / 2, 4 + (iconHeight - height) / 2, width, height);
                        }
                        if (labelHeight == 0) return;
                        var label = new Rectangle(5, area.Height - labelHeight - 4, area.Width - 10, labelHeight);
                        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak |
                            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                        var measured = TextRenderer.MeasureText(e.Graphics, entry.Caption, button.Font,
                            new Size(label.Width, int.MaxValue), flags);
                        TextRenderer.DrawText(e.Graphics, entry.Caption, button.Font, label, Navy,
                            measured.Height <= label.Height ? flags : flags | TextFormatFlags.EndEllipsis);
                    };
                    hover.SetToolTip(button, (entry.Caption + Environment.NewLine + entry.Key).Trim());
                    grid.Controls.Add(button);
                }
            });
            SelectIcon(selection);
            if (matches.Length == 0) info.Text = "Значки не найдены";
        }
        void Filter()
        {
            var text = query.Text.Trim();
            matches = all.Where(i => (type.SelectedIndex == 0 || i.Key.StartsWith(type.SelectedIndex == 1 ? "resource:" : "gallery:"))
                && (i.Caption.Contains(text, StringComparison.OrdinalIgnoreCase) || i.Key.Contains(text, StringComparison.OrdinalIgnoreCase))).ToArray();
            page = 0;
            Display();
        }
        void FromFile()
        {
            using var file = new OpenFileDialog { Filter = "Изображения|*.png;*.ico;*.bmp;*.jpg;*.jpeg" };
            if (file.ShowDialog(picker) != DialogResult.OK) return;
            try
            {
                SelectIcon(ImportIcon(file.FileName));
                info.Text = file.FileName;
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or OutOfMemoryException)
            {
                MessageBox.Show(picker, "Не удалось прочитать изображение. Выберите другой файл.", "Значок кнопки");
            }
        }
        picker.Controls.AddRange([query, type, grid, info, pageLabel]);
        var previewIcon = new PictureBox { Bounds = new Rectangle(535, 491, 48, 48), SizeMode = PictureBoxSizeMode.Zoom };
        picker.Controls.Add(previewIcon);
        info.TextChanged += (_, _) => previewIcon.Image = CustomImage(selection)
            ?? visuals.Icon((string?)element.Attribute("Command") ?? "", selection, true);
        query.TextChanged += (_, _) => Filter();
        type.SelectedIndexChanged += (_, _) => Filter();
        AddAction("Из файла…", 14, 499, FromFile);
        AddAction("Значок команды", 153, 499, () => SelectIcon("command:ScalableIcon")).Enabled = element.Attribute("Command") != null;
        AddAction("Применить", 595, 499, AcceptIcon);
        picker.CancelButton = AddAction("Отмена", 725, 499, () => picker.DialogResult = DialogResult.Cancel);
        Display();
        if (picker.ShowDialog(Form.ActiveForm ?? this) != DialogResult.OK) return false;
        element.SetAttributeValue("Icon", selection);
        element.SetAttributeValue("ShowIcon", true);
        return true;
    }
}
