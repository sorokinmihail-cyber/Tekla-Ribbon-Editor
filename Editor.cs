using System.Xml;
using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor : Form
{
    private static readonly Color Navy = Color.FromArgb(24, 37, 55);
    private static readonly Color Blue = Color.FromArgb(24, 91, 163);
    private const int CellWidth = 24;
    private TeklaVisuals visuals = new();
    private const int CellHeight = 25;
    private const string CommandDrag = "RibbonEditor.CommandId";
    private const string ItemDrag = "RibbonEditor.MoveItem";
    private readonly ComboBox versions = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 107 };
    private static readonly string SettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TeklaRibbonEditor");
    private static readonly string InstallSetting = Path.Combine(SettingsFolder, "install.txt");
    private static readonly string HighlightSetting = Path.Combine(SettingsFolder, "highlight.txt");
    private readonly CheckBox highlightRibbon = new() { Text = "Подсвечивать на ленте", AutoSize = true,
        Dock = DockStyle.Right, Checked = true };
    private enum UsageFilter { All, Missing, Repeated }
    private readonly ComboBox usageFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 255, Dock = DockStyle.Right, AccessibleName = "Число вхождений на ленте" };
    private const int UsageWidth = 80;
    private readonly FlowLayoutPanel tabs = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false };
    private readonly Panel preview = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(248, 250, 252) };
    private readonly Panel canvas = new() { Location = new(0, 0), AllowDrop = true, BackColor = Color.FromArgb(248, 250, 252) };
    private readonly ListBox commands = new() { Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34 };
    private readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "Поиск команды или ID" };
    private readonly Label count = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly TableLayoutPanel properties = new() { Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
    private readonly ToolTip tips = new();
    private readonly ContextMenuStrip menu = new() { ImageScalingSize = new Size(24, 24) };
    private readonly ContextMenuStrip locationsMenu = new() { ShowImageMargin = false };
    private readonly Panel fixedTools = new() { Dock = DockStyle.Left, BackColor = Color.White };
    private readonly Panel quickTools = new() { Dock = DockStyle.Right, BackColor = Color.White, Width = 0 };
    private readonly Dictionary<string, string> catalog = new(StringComparer.Ordinal);
    private XDocument document = RibbonFile.Blank("Моя вкладка");
    private XElement? tab;
    private XElement? item;
    private sealed record CommandMatch(XElement Button, XElement Entry);
    private readonly Dictionary<string, List<CommandMatch>> occurrences = new(StringComparer.Ordinal);
    private sealed record MatchCycle(string Id, CommandMatch[] Matches, int Index);
    private MatchCycle? matchCycle;
    private string? sourcePath;
    private bool dirty;
    private string? suggestedName;
    private int generation;

    public Editor(string? path)
    {
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(960, 690);
        Size = new Size(1220, 800);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && ConfirmClose()) LoadFile(files[0]);
        };

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1 };
        foreach (var height in new[] { 42, 46, 46, 126 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        Controls.Add(layout);
        var head = new Label {
            Dock = DockStyle.Fill, Text = "Редактор ленты  /  Tekla Structures", TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 0, 0), BackColor = Navy, ForeColor = Color.White, Font = new Font(Font.FontFamily, 12, FontStyle.Bold)
        };
        head.Margin = Padding.Empty;
        var top = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        quickTools.Dock = DockStyle.Left;
        top.Controls.Add(head);
        top.Controls.Add(HistoryBar());
        top.Controls.Add(quickTools);
        layout.Controls.Add(top, 0, 0);
        var toolbar = Bar();
        toolbar.Controls.AddRange([
            Action("Новая", NewRibbon), Action("Открыть XML", OpenFile), Action("Ленты Tekla", OpenInstalled),
            Action("Экспорт XML", Export), Action("Экспорт вкладки", ExportTab), versions,
            Action("Папка TS…", ChooseInstallation)
        ]);
        layout.Controls.Add(toolbar, 0, 1);
        layout.Controls.Add(tabs, 0, 2);
        var ribbon = new Panel { Dock = DockStyle.Fill };
        ribbon.Controls.Add(preview);
        ribbon.Controls.Add(fixedTools);
        layout.Controls.Add(ribbon, 0, 3);
        preview.Controls.Add(canvas);
        canvas.Paint += (_, e) =>
        {
            PaintDropMarker(e.Graphics, Point.Empty);
            if (canvas.Controls.Count > 0 && moving == null) return;
            using var pen = new Pen(Color.FromArgb(224, 232, 240));
            for (var x = 0; x < canvas.Width; x += CellWidth) e.Graphics.DrawLine(pen, x, 0, x, canvas.Height);
            for (var y = 0; y < canvas.Height; y += CellHeight) e.Graphics.DrawLine(pen, 0, y, canvas.Width, y);
        };
        canvas.DragOver += DragOverCanvas;
        canvas.DragEnter += DragOverCanvas;
        canvas.DragLeave += (_, _) => SetDropMarker(Rectangle.Empty);
        canvas.DragDrop += (_, e) => DropAt(e, canvas.PointToClient(new Point(e.X, e.Y)));
        canvas.Click += (_, _) => SelectItem(null);
        preview.Resize += (_, _) => SizeCanvas();
        var panes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12, 5, 12, 0) };
        panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        layout.Controls.Add(panes, 0, 4);
        var library = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = new Padding(0, 0, 16, 0) };
        foreach (var h in new[] { 32, 34, 25 }) library.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        library.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        library.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var catalogHeading = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        catalogHeading.Controls.Add(Heading("Каталог команд"));
        usageFilter.Items.AddRange(["Все команды", "Только отсутствующие на ленте", "Только повторяющиеся"]);
        usageFilter.SelectedIndex = (int)UsageFilter.All;
        catalogHeading.Controls.Add(usageFilter);
        library.Controls.Add(catalogHeading);
        library.Controls.Add(search);
        var catalogOptions = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        catalogOptions.Controls.Add(count);
        catalogOptions.Controls.Add(highlightRibbon);
        catalogOptions.Controls.Add(new Label { Text = "На ленте", Dock = DockStyle.Right,
            Width = UsageWidth + SystemInformation.VerticalScrollBarWidth, TextAlign = ContentAlignment.MiddleCenter });
        library.Controls.Add(catalogOptions);
        library.Controls.Add(commands);
        var add = Bar();
        add.Padding = Padding.Empty;
        add.AutoSize = true;
        add.WrapContents = true;
        add.Controls.AddRange([Action("Добавить", AddSelected), Action("+ Меню", NewMenu), Action("По ID…", AddManual),
            Action("Разделитель", AddSeparator), Action("Импорт каталога…", ImportCatalog)]);
        library.Controls.Add(add);
        panes.Controls.Add(library, 0, 0);
        var inspector = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        inspector.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        inspector.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        inspector.Controls.Add(Heading("Свойства"));
        var propertyViewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        propertyViewport.Controls.Add(properties);
        inspector.Controls.Add(propertyViewport);
        properties.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        properties.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panes.Controls.Add(inspector, 1, 0);
        status.Padding = new Padding(12, 0, 0, 0);
        layout.Controls.Add(status, 0, 5);
        search.TextChanged += (_, _) => FilterCatalog();
        usageFilter.SelectedIndexChanged += (_, _) => FilterCatalog();
        if (File.Exists(HighlightSetting))
            TryFile(() => highlightRibbon.Checked = !string.Equals(File.ReadAllText(HighlightSetting).Trim(),
                "false", StringComparison.OrdinalIgnoreCase));
        highlightRibbon.CheckedChanged += (_, _) =>
        {
            matchCycle = null;
            if (!highlightRibbon.Checked && menu.Visible) menu.Close();
            TryFile(() =>
            {
                Directory.CreateDirectory(SettingsFolder);
                File.WriteAllText(HighlightSetting, highlightRibbon.Checked.ToString());
            });
        };
        commands.DrawItem += DrawCatalogRow;
        FormClosed += (_, _) =>
        {
            menu.Dispose();
            locationsMenu.Dispose();
            historyMenu.Dispose();
            ClearCustomIcons();
            tips.Dispose();
            visuals.Dispose();
        };
        commands.MouseDoubleClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || commands.IndexFromPoint(e.Location) < 0) return;
            // Windows sends a double-click instead of the second click for quick repeats.
            if (matchCycle is { Matches.Length: > 1 } cycle && commands.SelectedItem is CommandEntry entry && entry.Id == cycle.Id)
                LocateCommand();
            else AddSelected();
        };
        // Navigate only on user input. Filtering and drag initiation also select list rows.
        commands.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && commands.IndexFromPoint(e.Location) >= 0)
                LocateCommand();
        };
        commands.KeyUp += (_, e) =>
        {
            if (e.KeyCode is Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Enter)
                LocateCommand();
        };
        commands.MouseDown += (_, e) =>
        {
            var index = commands.IndexFromPoint(e.Location);
            if (index < 0 || e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
            commands.SelectedIndex = index;
            dragOrigin = e.Location;
        };
        commands.MouseUp += (_, e) =>
        {
            var index = commands.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Right && index >= 0 && index == commands.SelectedIndex)
                ShowLocations((CommandEntry)commands.Items[index], commands.PointToScreen(e.Location));
        };
        commands.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && commands.SelectedItem is CommandEntry entry && DragDistance(e.Location))
                commands.DoDragDrop(new DataObject(CommandDrag, entry.Id), DragDropEffects.Copy);
        };
        FormClosing += (_, e) => e.Cancel = !ConfirmClose();
        versions.SelectedIndexChanged += async (_, _) => await LoadCatalog();
        TeklaVersion? manual = null;
        if (File.Exists(InstallSetting))
            TryFile(() => manual = TeklaVersion.FromFolder(File.ReadAllText(InstallSetting).Trim()));
        SetInstallations(manual);
        if (path != null) LoadFile(path);
        else
        {
            var personal = (versions.SelectedItem as TeklaVersion)?.XmlSources().FirstOrDefault(IsPersonalRibbon);
            if (personal != null) LoadFile(personal);
            else SetDocument(document, null, false);
        }
        if (history.Count == 0) SetDocument(document, null, false);
    }

    private void SetInstallations(TeklaVersion? manual)
    {
        versions.Items.Clear();
        if (manual != null) versions.Items.Add(manual);
        versions.Items.AddRange(TeklaVersion.Find().Where(v => v.Name != manual?.Name)
            .OrderByDescending(v => File.Exists(Path.Combine(v.Install, "bin", "TeklaStructuresResources.dll"))).ToArray());
        if (versions.Items.Count > 0) versions.SelectedIndex = 0;
        else
        {
            generation++;
            ClearMenu();
            visuals.Dispose();
            visuals = new TeklaVisuals();
            catalog.Clear();
            MergeCatalog(Catalog.ReadCommands(document));
            MergeCatalog(imported);
            Render();
            Report("Укажите папку установки через «Папка TS…».");
        }
    }

    private void ChooseInstallation()
    {
        var current = (versions.SelectedItem as TeklaVersion)?.Install;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Выберите папку версии Tekla Structures или её подпапку bin",
            UseDescriptionForTitle = true, ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(current) ? current : ""
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        TryFile(() =>
        {
            var version = TeklaVersion.FromFolder(dialog.SelectedPath);
            if (version == null || Catalog.BuiltInNames(version).Length == 0)
            {
                MessageBox.Show(this, "Выберите папку одной версии TS с файлом bin\\TeklaStructuresResources.dll и штатными лентами.",
                    "Не найдены ресурсы Tekla", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(InstallSetting, version.Install);
            SetInstallations(version);
        });
    }

    private bool IsPersonalRibbon(string path) =>
        versions.SelectedItem is TeklaVersion version && path.StartsWith(version.Profile, StringComparison.OrdinalIgnoreCase)
        && Path.GetFileName(path).EndsWith("--main_menu.xml", StringComparison.OrdinalIgnoreCase);

    private static Label Heading(string title) => new() { Text = title, Dock = DockStyle.Fill, ForeColor = Navy,
        Font = new Font("Segoe UI Semibold", 12), TextAlign = ContentAlignment.MiddleLeft };

    private static FlowLayoutPanel Bar() => new() { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(10, 3, 0, 0) };

    private static Button Action(string label, Action execute, Button? control = null)
    {
        var button = control ?? new Button();
        button.Text = label;
        button.AutoSize = true;
        button.Height = 31;
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = Color.White;
        button.ForeColor = Navy;
        button.FlatAppearance.BorderColor = Color.FromArgb(194, 207, 221);
        button.Click += (_, _) => execute();
        return button;
    }

    private bool ConfirmClose() => !dirty || MessageBox.Show(this, "Закрыть текущую ленту без сохранения изменений?",
        "Несохранённые изменения", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void SetDocument(XDocument next, string? path, bool changed)
    {
        document.Changing -= RememberSelection;
        ClearCustomIcons();
        document = next;
        sourcePath = path;
        dirty = changed;
        suggestedName = path == null ? null : Path.GetFileName(path);
        tab = next.Root?.Name.LocalName == "Tab" ? next.Root : next.Root?.Element("Tab");
        item = null;
        ResetHistory();
        IndexCommands();
        MergeCatalog(Catalog.ReadCommands(next));
        Render();
        Report(path ?? "Новая лента");
    }

    private void Report(string message)
    {
        status.Text = message;
        Text = $"Редактор ленты Tekla Structures v{Application.ProductVersion} — " + (sourcePath == null ? "Новая лента" : Path.GetFileName(sourcePath)) + (dirty ? "  *" : "");
    }

    private void MarkChanged(string description)
    {
        RecordEdit(description);
        RefreshAfterEdit(dirty ? "Есть несохранённые изменения" : "Нет несохранённых изменений");
    }

    private void RefreshAfterEdit(string message)
    {
        IndexCommands();
        if (usageFilter.SelectedIndex != (int)UsageFilter.All || occurrences.Keys.Any(id => !catalog.ContainsKey(id)))
            MergeCatalog(Catalog.ReadCommands(document));
        else commands.Invalidate();
        Report(message);
        Render();
    }

    private void NewRibbon()
    {
        if (ConfirmClose() && Ask("Новая лента", "Название первой вкладки", "Моя вкладка") is { } title)
            SetDocument(RibbonFile.Blank(title), null, true);
    }

    private void OpenFile()
    {
        using var dialog = new OpenFileDialog { Filter = "XML Tekla (*.xml)|*.xml" };
        if (dialog.ShowDialog(this) == DialogResult.OK && ConfirmClose()) LoadFile(dialog.FileName);
    }

    private void LoadFile(string path)
    {
        TryFile(() =>
        {
            var next = RibbonFile.Read(path);
            if (next.Root?.Name.LocalName is not ("Ribbon" or "Tab"))
                throw new InvalidDataException("В файле ожидался корневой элемент Ribbon или Tab.");
            SetDocument(next, path, false);
        });
    }

    private void OpenInstalled()
    {
        if (versions.SelectedItem is not TeklaVersion version) { OpenFile(); return; }
        var builtIn = Catalog.BuiltInNames(version);
        var entries = builtIn.Select(p => "Штатная  |  " + Path.GetFileName(p))
            .Concat(version.XmlSources().Where(p => Path.GetFileName(p).Contains("--")).Order()).ToArray();
        using var dialog = new Form { Text = $"Ленты Tekla {version.Name}", Size = new Size(970, 510),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        list.Items.AddRange(entries);
        var open = Action("Открыть", () =>
        {
            if (list.SelectedIndex >= 0) dialog.DialogResult = DialogResult.OK;
        });
        open.Dock = DockStyle.Bottom;
        list.DoubleClick += (_, _) => open.PerformClick();
        dialog.Controls.Add(list);
        dialog.Controls.Add(open);
        dialog.AcceptButton = open;
        if (dialog.ShowDialog(this) != DialogResult.OK || !ConfirmClose()) return;
        if (list.SelectedIndex >= builtIn.Length) { LoadFile(entries[list.SelectedIndex]); return; }
        TryFile(() =>
        {
            var key = builtIn[list.SelectedIndex];
            SetDocument(Catalog.LoadBuiltIn(version, key), null, false);
            suggestedName = Path.GetFileName(key);
            Report("Штатная лента  •  " + suggestedName);
        });
    }

    private void Export() => Save(document, suggestedName ?? "albl_up_Steel_Detailing--main_menu.xml", true);

    private void ExportTab()
    {
        if (tab?.Name.LocalName != "Tab") { Report("Выберите вкладку для экспорта."); return; }
        Save(new XDocument(new XDeclaration("1.0", "utf-8", "yes"), new XElement(tab)), "CustomTab.xml", false);
    }

    private void Save(XDocument content, string name, bool whole)
    {
        using var dialog = new SaveFileDialog { Filter = "XML Tekla (*.xml)|*.xml", FileName = name,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        TryFile(() =>
        {
            ExportIconsAndSave(content, dialog.FileName);
            if (whole)
            {
                // The active XML retains its original base path for subsequent exports.
                MarkSaved();
            }
            Report("Сохранено  •  " + dialog.FileName);
        });
    }

    private void TryFile(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or XmlException or ArgumentException)
        {
            MessageBox.Show(this, error.Message, "Ошибка файла", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Render()
    {
        matchCycle = null;
        Rebuild(tabs, () =>
        {
            var sections = document.Root?.Name.LocalName == "Tab" ? [document.Root]
                : document.Root!.Elements().Where(e => e.Name.LocalName is "Tab" or "QuickAccessToolbar" or "StaticTab").ToArray();
            foreach (var section in sections)
            {
                var button = Action(TabLabel(section), () => { tab = section; item = null; Render(); });
                button.Tag = section;
                button.FlatAppearance.BorderSize = 0;
                button.Padding = new Padding(6, 0, 6, 0);
                button.Margin = new Padding(1, 1, 1, 0);
                if (section == tab)
                {
                    button.ForeColor = Blue;
                    button.BackColor = canvas.BackColor;
                    button.Paint += (_, e) => e.Graphics.FillRectangle(Brushes.SteelBlue, 0, button.Height - 3, button.Width, 3);
                }
                tabs.Controls.Add(button);
            }
            if (document.Root?.Name.LocalName == "Ribbon") tabs.Controls.Add(Action("+ Вкладка", AddTab));
        });
        RenderSharedTools(fixedTools, "StaticTab");
        RenderSharedTools(quickTools, "QuickAccessToolbar");
        SizeCanvas();
        Rebuild(canvas, () =>
        {
            foreach (var element in tab?.Elements().Where(RibbonFile.IsItem) ?? [])
                DrawItem(element);
        });
        ShowProperties();
    }

    private void RenderSharedTools(Panel panel, string sectionName)
    {
        var section = document.Root?.Element(sectionName);
        var quick = panel == quickTools;
        var unit = quick ? 28 : CellWidth;
        var requiredWidth = 0;
        Rebuild(panel, () =>
        {
            if (section == null || section == tab) return;
            foreach (var child in section.Elements().Where(RibbonFile.IsItem))
            {
                var rect = RibbonFile.Bounds(child);
                if (rect.X < 0 || rect.Y < 0 || rect.Right > 100 || rect.Bottom > 4) continue;
                var button = Action("", () => { tab = section; SelectItem(child); });
                button.AutoSize = false;
                button.FlatAppearance.BorderSize = 0;
                button.Bounds = new Rectangle(rect.X * unit, quick ? 6 : rect.Y * CellHeight,
                    rect.Width * unit, quick ? 30 : rect.Height * CellHeight);
                button.Paint += (_, e) => PaintButton(e.Graphics, button.ClientRectangle, child);
                if (child.HasElements) button.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right) ShowMenu(child, Cursor.Position);
                };
                tips.SetToolTip(button, ButtonLabel(child));
                panel.Controls.Add(button);
                requiredWidth = Math.Min(Math.Max(requiredWidth, button.Right + 3), ClientSize.Width / 3);
            }
        });
        panel.Width = requiredWidth;
    }

    private void SizeCanvas()
    {
        var rectangles = tab?.Elements().Where(RibbonFile.IsItem).Select(RibbonFile.Bounds).ToArray() ?? [];
        canvas.Size = new Size(Math.Max(preview.ClientSize.Width - SystemInformation.VerticalScrollBarWidth,
                rectangles.Select(r => Math.Clamp(r.Right, 0, 2000) + 3).DefaultIfEmpty(0).Max() * CellWidth),
            Math.Max(preview.ClientSize.Height - SystemInformation.HorizontalScrollBarHeight,
                rectangles.Select(r => Math.Clamp(r.Bottom, 0, 2000)).DefaultIfEmpty(0).Max() * CellHeight));
    }

    private static void Rebuild(Control parent, Action fill)
    {
        parent.SuspendLayout();
        try
        {
            foreach (Control control in parent.Controls.Cast<Control>().ToArray()) control.Dispose();
            fill();
        }
        finally { parent.ResumeLayout(); }
    }

    private string TabLabel(XElement section) => section.Name.LocalName switch
    {
        "QuickAccessToolbar" => "Быстрый доступ",
        "StaticTab" => "Постоянные команды",
        _ => visuals.Translate((string?)section.Attribute("Header") ?? "Вкладка")
    };

    private void AddTab()
    {
        if (Ask("Добавить вкладку", "Название вкладки", "Моя вкладка") is not { } name) return;
        tab = RibbonFile.Tab(name);
        document.Root!.Add(tab);
        item = null;
        MarkChanged($"Добавить вкладку «{name}»");
    }

    private void DrawCatalogRow(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ListBox list || e.Index < 0 || e.Index >= list.Items.Count) return;
        var entry = (CommandEntry)list.Items[e.Index];
        int? usage = list == commands ? occurrences.GetValueOrDefault(entry.Id)?.Count ?? 0 : null;
        DrawCommandRow(e, entry.Name, entry.Id, visuals.Icon(entry.Id, "", false), usage);
    }

    private void DrawCommandRow(DrawItemEventArgs e, string caption, string id, Bitmap? image, int? usage = null)
    {
        var selected = e.State.HasFlag(DrawItemState.Selected);
        e.Graphics.FillRectangle(selected ? Brushes.LightSteelBlue : Brushes.White, e.Bounds);
        if (image != null) e.Graphics.DrawImage(image, 8, e.Bounds.Y + (e.Bounds.Height - 20) / 2, 20, 20);
        var line = new Rectangle(36, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 44), e.Bounds.Height);
        if (usage.HasValue)
        {
            line.Width -= UsageWidth;
            var cell = new Rectangle(e.Bounds.Right - UsageWidth, e.Bounds.Top, UsageWidth, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, usage.Value.ToString(), Font, cell, usage == 0 ? Color.DimGray : Blue,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
        var name = new Rectangle(line.X, line.Y, line.Width * 56 / 100, line.Height);
        var code = Rectangle.FromLTRB(name.Right + 5, line.Top, line.Right, line.Bottom);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, caption, Font, id.Length == 0 ? line : name, selected ? Blue : Navy, flags);
        TextRenderer.DrawText(e.Graphics, id, SystemFonts.MessageBoxFont, code, selected ? Navy : Color.SlateGray, flags);
    }

    private string ButtonLabel(XElement element)
    {
        var id = (string?)element.Attribute("Command") ?? "";
        var text = (string?)element.Attribute("Text") ?? "command:ShortText";
        if (!text.StartsWith("command:")) return visuals.Translate(text);
        return visuals.Caption(id, text[8..], catalog.GetValueOrDefault(id, Catalog.Humanize(id)));
    }

    private Bitmap? ButtonImage(XElement element, bool large)
    {
        if ((string?)element.Attribute("ShowIcon") == "false") return null;
        var reference = (string?)element.Attribute("Icon") ?? "";
        return CustomImage(reference) ?? visuals.Icon((string?)element.Attribute("Command") ?? "", reference, large);
    }

    private void PaintButton(Graphics graphics, Rectangle area, XElement element)
    {
        if (element.Name == "Separator")
        {
            if ((string?)element.Attribute("Orientation") == "Horizontal")
                graphics.DrawLine(Pens.LightSlateGray, 3, area.Height / 2, area.Width - 3, area.Height / 2);
            else graphics.DrawLine(Pens.LightSlateGray, area.Width / 2, 4, area.Width / 2, area.Height - 4);
            return;
        }
        bool tall = area.Height >= CellHeight * 3 - 2;
        var image = ButtonImage(element, tall);
        var label = (string?)element.Attribute("ShowText") == "false" && image != null ? "" : ButtonLabel(element);
        if (element.HasElements)
        {
            int x = tall ? area.Width / 2 : area.Right - 9;
            int y = tall ? area.Bottom - 8 : area.Height / 2;
            graphics.FillPolygon(Brushes.SlateGray, new Point[] { new(x - 4, y - 2), new(x + 4, y - 2), new(x, y + 2) });
            if (!tall) area.Width -= 16;
        }
        if (tall) area.Height -= 14;
        if (image != null)
        {
            int size = Math.Min(Math.Min(area.Width - 4, area.Height - 4), tall ? 36 : 24);
            if (size <= 0) return;
            int left = tall || label == "" ? (area.Width - size) / 2 : 5;
            int top = tall && label != "" ? 6 : (area.Height - size) / 2;
            graphics.DrawImage(image, left, top, size, size);
            if (tall) { area.Y = top + size + 3; area.Height -= area.Y; }
            else { area.X = left + size + 4; area.Width -= area.X; }
        }
        if (area.Width < 3 || label.Length == 0) return;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        if (tall || image == null) flags |= TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(graphics, label, SystemFonts.MessageBoxFont, area, Navy, flags);
    }

    private void ClearMenu()
    {
        if (menu.Visible) menu.Close();
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
    }

    private void ShowMenu(XElement element, Point location)
    {
        ClearMenu();
        void Populate(ToolStripItemCollection items, XElement parent)
        {
            foreach (var child in parent.Elements())
            {
                if (child.Name == "Separator") { items.Add(new ToolStripSeparator()); continue; }
                var option = new ToolStripMenuItem(ButtonLabel(child).Replace("&", "&&"), ButtonImage(child, false))
                {
                    Tag = child,
                    Padding = new Padding(3, 5, 8, 5),
                    ToolTipText = (string?)child.Attribute("Command") ?? ""
                };
                if (child.HasElements) Populate(option.DropDownItems, child);
                else option.Click += (_, _) =>
                {
                    SelectCommand(child);
                    Report((string?)child.Attribute("Command") ?? option.Text ?? "");
                };
                items.Add(option);
            }
        }
        Populate(menu.Items, element);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Изменить меню…", null, (_, _) =>
            BeginInvoke(() => EditMenu(element)));
        menu.Show(location);
    }

    private void RevealMenuPath(ResizeButton button, XElement command)
    {
        ShowMenu(button.Element, button.PointToScreen(new Point(0, button.Height)));
        var items = menu.Items;
        foreach (var node in command.AncestorsAndSelf().TakeWhile(e => e != button.Element).Reverse())
        {
            var option = items.OfType<ToolStripMenuItem>().FirstOrDefault(entry => entry.Tag == node);
            if (option == null) return;
            option.BackColor = Color.FromArgb(201, 224, 250);
            option.ForeColor = Navy;
            option.Select();
            if (node == command) return;
            option.ShowDropDown();
            items = option.DropDownItems;
        }
    }

    private void DrawItem(XElement element)
    {
        var bounds = RibbonFile.Bounds(element);
        if (bounds.X < 0 || bounds.Y < 0 || bounds.Right > 2000 || bounds.Bottom > 2000 || bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var id = (string?)element.Attribute("Command") ?? "";
        var button = Action("", () =>
        {
            var point = canvas.PointToClient(Cursor.Position);
            var arrow = bounds.Height >= 3 ? point.Y >= bounds.Bottom * CellHeight - 18
                : point.X >= bounds.Right * CellWidth - 18;
            if (element.HasElements && arrow)
            {
                ShowMenu(element, canvas.PointToScreen(new Point(bounds.Left * CellWidth, bounds.Bottom * CellHeight)));
                return;
            }
            SelectItem(element);
        }, new ResizeButton(this, element));
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(222, 236, 250);
        button.AccessibleName = ButtonLabel(element);
        button.Paint += (_, e) =>
        {
            PaintButton(e.Graphics, button.ClientRectangle, element);
            if (element == item || button.Capture)
                e.Graphics.DrawRectangle(Pens.SteelBlue, 0, 0, button.Width - 1, button.Height - 1);
            PaintDropMarker(e.Graphics, button.Location);
        };
        if (element.HasElements)
        {
            button.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) ShowMenu(element, Cursor.Position);
            };
        }
        button.AutoSize = false;
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.Bounds = new Rectangle(bounds.X * CellWidth + 1, bounds.Y * CellHeight + 1,
            bounds.Width * CellWidth - 2, bounds.Height * CellHeight - 2);
        button.BackColor = element == item ? Color.FromArgb(201, 224, 250) : canvas.BackColor;
        button.AllowDrop = true;
        button.DragEnter += DragOverCanvas;
        button.DragOver += DragOverCanvas;
        button.DragLeave += (_, _) => SetDropMarker(Rectangle.Empty);
        button.DragDrop += (_, e) => DropAt(e, canvas.PointToClient(new Point(e.X, e.Y)));
        button.MouseDown += (_, e) => dragOrigin = e.Location;
        button.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && DragDistance(e.Location))
            {
                moving = new MoveItem(element, new Point(dragOrigin.X / CellWidth, dragOrigin.Y / CellHeight));
                try { button.DoDragDrop(new DataObject(ItemDrag, "move"), DragDropEffects.Move); }
                finally { moving = null; SetDropMarker(Rectangle.Empty); }
            }
        };
        tips.SetToolTip(button, id.Length > 0 ? visuals.Caption(id, "FullText", ButtonLabel(element)) + Environment.NewLine + id : ButtonLabel(element));
        canvas.Controls.Add(button);
    }

    private void SelectItem(XElement? selected)
    {
        item = selected;
        Render();
        if (selected != null) SelectCommand(selected);
    }

    private CommandMatch[] LocationsFor(string id)
    {
        if (matchCycle?.Id == id) return matchCycle.Matches;
        if (!occurrences.TryGetValue(id, out var locations)) return [];
        return locations.OrderByDescending(m => (string?)m.Button.Attribute("Command") == id)
            .ThenByDescending(m => m.Button.Parent == tab).ToArray();
    }

    private void LocateCommand()
    {
        if (!highlightRibbon.Checked || commands.SelectedItem is not CommandEntry command || document.Root == null) return;
        if (menu.Visible) menu.Close();
        var cycle = matchCycle;
        if (cycle == null || cycle.Id != command.Id)
        {
            cycle = new MatchCycle(command.Id, LocationsFor(command.Id), 0);
        }
        else
        {
            cycle = cycle with { Index = (cycle.Index + 1) % cycle.Matches.Length };
        }
        if (cycle.Matches.Length == 0)
        {
            if (item != null) SelectItem(null);
            Report($"Команды «{command.Name}» на ленте нет");
            return;
        }
        GoToLocation(command, cycle);
    }

    private void GoToLocation(CommandEntry command, MatchCycle cycle)
    {
        var (found, entry) = cycle.Matches[cycle.Index];
        if (entry.Document != document) return;
        tab = found.Parent;
        item = found;
        Render();
        // Keep the initial ordering even when the match changes the active tab.
        matchCycle = cycle;
        RevealLocation(cycle.Matches[cycle.Index]);
        var location = TabLabel(tab!);
        if (entry != found)
            foreach (var ancestor in entry.Ancestors().TakeWhile(e => e != tab).Reverse())
                location += "  →  " + ButtonLabel(ancestor);
        var counter = cycle.Matches.Length > 1 ? $"{cycle.Index + 1} из {cycle.Matches.Length}   •   " : "";
        Report($"{counter}{location}  →  {command.Name}");
    }

    private void RevealLocation(CommandMatch match)
    {
        var (found, entry) = match;
        var header = tabs.Controls.Cast<Control>().FirstOrDefault(c => c.Tag == tab);
        if (header != null) tabs.ScrollControlIntoView(header);
        var target = canvas.Controls.OfType<ResizeButton>().FirstOrDefault(b => b.Element == found);
        if (target != null)
        {
            var x = Math.Max(0, target.Left - Math.Max(0, preview.ClientSize.Width - target.Width) / 2);
            preview.AutoScrollPosition = new Point(x, Math.Max(0, target.Bottom - preview.ClientSize.Height));
            if (entry != found) RevealMenuPath(target, entry);
        }
    }

    private void IndexCommands()
    {
        occurrences.Clear();
        var root = document.Root!;
        var sections = root.Name == "Tab" ? new[] { root } :
            root.Elements().Where(e => e.Name.LocalName is "Tab" or "StaticTab" or "QuickAccessToolbar");
        foreach (var button in sections.SelectMany(section => section.Elements().Where(RibbonFile.IsItem)))
        {
            foreach (var entry in button.DescendantsAndSelf())
            {
                var id = (string?)entry.Attribute("Command");
                if (string.IsNullOrWhiteSpace(id)) continue;
                // Count a split button's repeated default command at its menu entry only.
                if (entry == button && button.Descendants().Any(child => (string?)child.Attribute("Command") == id))
                    continue;
                if (!occurrences.TryGetValue(id, out var matches)) occurrences[id] = matches = [];
                matches.Add(new CommandMatch(button, entry));
            }
        }
    }

    private void SelectCommand(XElement button)
    {
        var id = (string?)button.Attribute("Command");
        if (string.IsNullOrWhiteSpace(id))
        {
            commands.ClearSelected();
            return;
        }
        if (!MatchesUsage(id)) usageFilter.SelectedIndex = (int)UsageFilter.All;
        if (catalog.TryAdd(id, Catalog.Humanize(id))) FilterCatalog();
        var match = commands.Items.Cast<CommandEntry>().FirstOrDefault(entry => entry.Id == id);
        if (match == null)
        {
            search.Clear();
            match = commands.Items.Cast<CommandEntry>().First(entry => entry.Id == id);
        }
        commands.SelectedItem = match;
        var visible = Math.Max(1, commands.ClientSize.Height / commands.ItemHeight);
        commands.TopIndex = Math.Max(0, commands.SelectedIndex - visible / 2);
    }

    private Point dragOrigin;
    private bool DragDistance(Point point) => Math.Abs(point.X - dragOrigin.X) >= SystemInformation.DragSize.Width / 2
        || Math.Abs(point.Y - dragOrigin.Y) >= SystemInformation.DragSize.Height / 2;
    private sealed record MoveItem(XElement Element, Point Offset);
    private MoveItem? moving;

    private Rectangle dropMarker;
    private long nextRibbonScroll;

    private void PaintDropMarker(Graphics graphics, Point origin)
    {
        if (dropMarker.IsEmpty) return;
        var marker = dropMarker;
        marker.Offset(-origin.X, -origin.Y);
        if (marker.Width == 4) graphics.FillRectangle(Brushes.DodgerBlue, marker);
        else graphics.DrawRectangle(Pens.DodgerBlue, marker);
    }

    private void SetDropMarker(Rectangle marker)
    {
        if (dropMarker == marker) return;
        if (!dropMarker.IsEmpty) canvas.Invalidate(Rectangle.Inflate(dropMarker, 2, 2), true);
        dropMarker = marker;
        if (!marker.IsEmpty) canvas.Invalidate(Rectangle.Inflate(marker, 2, 2), true);
    }

    private void DragOverCanvas(object? sender, DragEventArgs e)
    {
        e.Effect = tab == null ? DragDropEffects.None
            : e.Data?.GetDataPresent(CommandDrag) == true ? DragDropEffects.Copy
            : moving != null && e.Data?.GetDataPresent(ItemDrag) == true ? DragDropEffects.Move : DragDropEffects.None;
        if (e.Effect == DragDropEffects.None) return;
        var screen = new Point(e.X, e.Y);
        if (preview.HorizontalScroll.Visible && Environment.TickCount64 >= nextRibbonScroll)
        {
            var x = preview.PointToClient(screen).X;
            var direction = x < 14 ? -1 : x > preview.ClientSize.Width - 14 ? 1 : 0;
            if (direction != 0)
            {
                preview.AutoScrollPosition = new Point(Math.Max(0, -preview.AutoScrollPosition.X + direction * CellWidth),
                    -preview.AutoScrollPosition.Y);
                nextRibbonScroll = Environment.TickCount64 + 120;
            }
        }
        var plan = PlanDrop(canvas.PointToClient(screen));
        SetDropMarker(plan?.Marker ?? Rectangle.Empty);
        if (plan == null) e.Effect = DragDropEffects.None;
    }

    private sealed record RibbonDrop(Rectangle Bounds, Rectangle Marker, Dictionary<XElement, int> Positions);

    private Size CommandSize => tab?.Name == "QuickAccessToolbar" ? new Size(1, 1) : new Size(3, 4);

    private RibbonDrop? PlanDrop(Point position)
    {
        if (tab == null || moving != null && moving.Element.Parent != tab) return null;
        var original = moving == null ? Rectangle.Empty : RibbonFile.Bounds(moving.Element);
        var size = moving == null ? CommandSize : original.Size;
        var offset = moving?.Offset ?? Point.Empty;
        var cell = new Point(Math.Max(0, position.X / CellWidth), Math.Max(0, position.Y / CellHeight));
        var rows = tab.Name == "QuickAccessToolbar" ? 1 : 4;
        var bounds = new Rectangle(Math.Max(0, cell.X - offset.X),
            Math.Clamp(cell.Y - offset.Y, 0, Math.Max(0, rows - size.Height)), size.Width, size.Height);
        var items = tab.Elements().Where(RibbonFile.IsItem).Where(e => e != moving?.Element)
            .Select(e => (Element: e, Box: RibbonFile.Bounds(e))).ToArray();
        var target = items.FirstOrDefault(i => i.Box.Contains(cell));
        var positions = new Dictionary<XElement, int>();
        if (target.Element == null && items.All(i => !i.Box.IntersectsWith(bounds)))
        {
            if (bounds.Right > 2000) return null;
            var outline = new Rectangle(bounds.X * CellWidth, bounds.Y * CellHeight,
                bounds.Width * CellWidth - 1, bounds.Height * CellHeight - 1);
            return new RibbonDrop(bounds, outline, positions);
        }
        if (original.Contains(cell)) return null;
        if (target.Element == null)
            target = items.Where(i => i.Box.IntersectsWith(bounds)).MinBy(i => i.Box.Left);
        var hit = target.Box;
        var after = position.X >= (hit.Left + hit.Width / 2.0) * CellWidth;
        var boundary = after ? hit.Right : hit.Left;
        bounds.Y = Math.Clamp(hit.Y, 0, Math.Max(0, rows - size.Height));
        var marker = new Rectangle(Math.Max(0, boundary * CellWidth - 2), bounds.Y * CellHeight,
            4, size.Height * CellHeight);

        // Only collapse an entire vacated column. A stacked neighbour still needs its space.
        bool closeGap = moving != null && !items.Any(i => i.Box.Left < original.Right && i.Box.Right > original.Left);
        int CloseGap(int x) => closeGap && x >= original.Right ? x - original.Width : x;
        bounds.X = CloseGap(boundary);
        if (bounds.Right > 2000) return null;

        // Keep stacked buttons aligned. A wider button crossing the insertion line
        // needs extra room, which must also be carried through to later columns.
        var firstShifted = items.Where(i => i.Box.Right > boundary)
            .Select(i => CloseGap(i.Box.Left)).DefaultIfEmpty(bounds.X).Min();
        var shift = bounds.Width + Math.Max(0, bounds.X - firstShifted);
        foreach (var (element, box) in items)
        {
            var x = CloseGap(box.Left);
            if (box.Right > boundary) x += shift;
            if (x + box.Width > 2000) return null;
            if (x != box.X) positions[element] = x;
        }
        return new RibbonDrop(bounds, marker, positions);
    }

    private void DropAt(DragEventArgs e, Point position)
    {
        SetDropMarker(Rectangle.Empty);
        if (tab == null || PlanDrop(position) is not { } plan) return;
        XElement element;
        if (moving != null && e.Data?.GetDataPresent(ItemDrag) == true)
        {
            element = moving.Element;
            if (plan.Bounds == RibbonFile.Bounds(element) && plan.Positions.Count == 0) return;
        }
        else if (e.Data?.GetData(CommandDrag) is string id && catalog.ContainsKey(id))
            element = CreateCommand(id);
        else return;

        foreach (var (other, x) in plan.Positions) other.SetAttributeValue("X", x);
        bool isMove = element.Parent != null;
        if (isMove) element.Remove();
        RibbonFile.Place(element, plan.Bounds);
        var next = tab.Elements().Where(RibbonFile.IsItem)
            .FirstOrDefault(child => RibbonFile.Bounds(child).X > plan.Bounds.X);
        if (next == null) tab.Add(element);
        else next.AddBeforeSelf(element);
        item = element;
        MarkChanged((isMove ? "Переместить " : "Добавить ") + HistoryLabel(element));
    }

    private void AddSelected()
    {
        if (commands.SelectedItem is CommandEntry command) AddCommand(command.Id);
    }

    private void AddManual()
    {
        if (Ask("Добавить команду", "Точный идентификатор команды Tekla", "") is { } id)
            AddCommand(id);
    }

    private void AddCommand(string id)
    {
        if (tab == null) { Report("Добавьте или выберите вкладку."); return; }
        Insert(CreateCommand(id), CommandSize.Width, CommandSize.Height, null);
    }

    private XElement CreateCommand(string id)
    {
        var compact = tab?.Name == "QuickAccessToolbar";
        return new XElement("SimpleButton", new XAttribute("Command", id),
            new XAttribute("Text", "command:ShortText"), new XAttribute("Icon", "command:ScalableIcon"),
            new XAttribute("ShowText", compact ? "false" : "true"), new XAttribute("ShowIcon", "true"));
    }

    private void AddSeparator()
    {
        Insert(new XElement("Separator", new XAttribute("Orientation", "Vertical"), new XAttribute("Thickness", "1")),
            1, tab?.Name == "QuickAccessToolbar" ? 1 : 4, null);
    }

    private void Insert(XElement element, int width, int height, Point? point)
    {
        if (tab == null) { Report("Добавьте или выберите вкладку."); return; }
        var x = tab.Elements().Where(RibbonFile.IsItem).Select(e => RibbonFile.Bounds(e).Right).DefaultIfEmpty(0).Max();
        var bounds = new Rectangle(point ?? new Point(x, 0), new Size(width, height));
        if (!RibbonFile.Fits(tab, element, bounds)) { Report("Место занято другим элементом."); return; }
        RibbonFile.Place(element, bounds);
        tab.Add(element);
        item = element;
        MarkChanged("Добавить " + HistoryLabel(element));
        if (canvas.Controls.Count > 0) preview.ScrollControlIntoView(canvas.Controls[^1]);
    }

    private void ShowProperties()
    {
        if (properties.Parent is Panel viewport) viewport.AutoScrollPosition = Point.Empty;
        Rebuild(properties, () =>
        {
            properties.RowStyles.Clear();
            properties.RowCount = 0;
            if (item != null) EditItem(item);
            else if (tab?.Name == "Tab") EditTab(tab);
            else Row("", new Label { Text = tab == null ? "Добавьте вкладку." : "Выберите элемент на схеме.", AutoSize = true });
        });
    }

    private void Row(string label, Control field)
    {
        var index = properties.RowCount++;
        properties.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (label.Length > 0)
            properties.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 6, 3, 3) }, 0, index);
        field.Dock = DockStyle.Top;
        properties.Controls.Add(field, label.Length == 0 ? 0 : 1, index);
        if (label.Length == 0) properties.SetColumnSpan(field, 2);
    }

    private TextBox Field(string label, string value)
    {
        var field = new TextBox { Text = value };
        Row(label, field);
        return field;
    }

    private void EditTab(XElement section)
    {
        var initialTitle = TabLabel(section);
        var title = Field("Заголовок", initialTitle);
        var collapsed = new CheckBox { Checked = (string?)section.Attribute("IsCollapsed") == "true", AutoSize = true };
        Row("Свёрнута", collapsed);
        var actions = Bar();
        actions.AutoSize = true;
        actions.Padding = Padding.Empty;
        actions.Controls.Add(Action("Применить", () =>
        {
            if (string.IsNullOrWhiteSpace(title.Text)) { Report("Введите заголовок вкладки."); return; }
            if (title.Text.Trim() != initialTitle) section.SetAttributeValue("Header", title.Text.Trim());
            section.SetAttributeValue("IsCollapsed", collapsed.Checked ? "true" : "false");
            MarkChanged($"Изменить вкладку «{initialTitle}»");
        }));
        if (section.Parent != null)
        {
            actions.Controls.Add(Action("←", () => MoveTab(section, left: true)));
            actions.Controls.Add(Action("→", () => MoveTab(section, left: false)));
            actions.Controls.Add(Action("Удалить", () =>
            {
                if (!ConfirmDelete(TabLabel(section))) return;
                tab = section.ElementsAfterSelf("Tab").FirstOrDefault() ?? section.ElementsBeforeSelf("Tab").LastOrDefault();
                section.Remove();
                MarkChanged($"Удалить вкладку «{TabLabel(section)}»");
            }));
        }
        Row("", actions);
    }

    private void MoveTab(XElement section, bool left)
    {
        var neighbor = left ? section.ElementsBeforeSelf("Tab").LastOrDefault() : section.ElementsAfterSelf("Tab").FirstOrDefault();
        if (neighbor == null) return;
        section.Remove();
        if (left) neighbor.AddBeforeSelf(section);
        else neighbor.AddAfterSelf(section);
        MarkChanged($"Переместить вкладку «{TabLabel(section)}» " + (left ? "влево" : "вправо"));
    }

    private bool ConfirmDelete(string name) => MessageBox.Show(this, $"Удалить «{name}»?", "Удаление",
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void EditItem(XElement element)
    {
        if (element.Name.LocalName is "SimpleButton" or "SplitButton" or "DropdownButton")
        {
            Row("Меню", Action(element.Name == "SimpleButton" ? "Добавить меню…" : "Изменить меню…",
                () => EditMenu(element)));
            Row("Оформление", Action("Выбрать значок…", () =>
            {
                if (ChooseIcon(element)) MarkChanged("Изменить значок — " + HistoryLabel(element));
            }));
        }
        var fields = new Dictionary<string, TextBox>();
        foreach (var (key, label) in new[] { ("Command", "ID команды"), ("Text", "Текст"), ("Icon", "Значок") })
        {
            if (element.Name != "SimpleButton" && element.Attribute(key) == null) continue;
            fields[key] = Field(label, (string?)element.Attribute(key) ?? "");
        }
        var visibility = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        foreach (var (key, label) in new[] { ("ShowText", "Текст"), ("ShowIcon", "Значок") })
        {
            if (element.Name != "SimpleButton" && element.Attribute(key) == null) continue;
            visibility.Controls.Add(new CheckBox { Text = label, Tag = key, AutoSize = true,
                Checked = (string?)element.Attribute(key) != "false" });
        }
        var options = visibility.Controls.OfType<CheckBox>().ToArray();
        if (options.Length > 0) Row("Показывать", visibility);
        else visibility.Dispose();
        void Pair(string label, string first, string secondLabel, string second)
        {
            var pair = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            TextBox NumberField(string key) => fields[key] = new TextBox
                { Text = (string?)element.Attribute(key) ?? "", Dock = DockStyle.Top, AccessibleName = key };
            pair.Controls.Add(NumberField(first));
            pair.Controls.Add(new Label { Text = secondLabel, AutoSize = true, Anchor = AnchorStyles.Left });
            pair.Controls.Add(NumberField(second));
            Row(label, pair);
        }
        Pair("X", "X", "Y", "Y");
        Pair("Ширина", "Width", "Высота", "Height");
        var actions = Bar();
        actions.AutoSize = true;
        actions.Padding = Padding.Empty;
        actions.Controls.AddRange([Action("Применить", () => ApplyFields(element, fields, options)),
            Action("Удалить", () =>
            {
                if (!ConfirmDelete((string?)element.Attribute("Command") ?? element.Name.LocalName)) return;
                element.Remove();
                item = null;
                MarkChanged("Удалить " + HistoryLabel(element));
            })]);
        Row("", actions);
    }

    private void ApplyFields(XElement element, Dictionary<string, TextBox> fields, IEnumerable<CheckBox> visibility)
    {
        var geometry = new[] { "X", "Y", "Width", "Height" };
        var values = new int[4];
        for (var index = 0; index < geometry.Length; index++)
        {
            if (!int.TryParse(fields[geometry[index]].Text, out values[index]) || values[index] < (index < 2 ? 0 : 1) || values[index] > 2000)
            { Report("Введите целочисленные координаты и положительные размеры."); return; }
        }
        var bounds = new Rectangle(values[0], values[1], values[2], values[3]);
        if (bounds.Right > 2000 || bounds.Bottom > 2000) { Report("Элемент выходит за границы сетки."); return; }
        if (bounds != RibbonFile.Bounds(element) && !RibbonFile.Fits(tab!, element, bounds))
        { Report("Место занято другим элементом."); return; }
        if (fields.TryGetValue("Command", out var id) && string.IsNullOrWhiteSpace(id.Text))
        { Report("Введите ID команды."); return; }
        foreach (var checkbox in visibility)
        {
            var key = (string)checkbox.Tag!;
            if (element.Attribute(key) != null || !checkbox.Checked)
                element.SetAttributeValue(key, checkbox.Checked);
        }
        RibbonFile.Place(element, bounds);
        foreach (var (key, field) in fields.Where(pair => !geometry.Contains(pair.Key)))
        {
            var value = field.Text.Trim();
            element.SetAttributeValue(key, value.Length == 0 ? null : value);
        }
        MarkChanged("Изменить свойства — " + HistoryLabel(element));
    }

    private string? Ask(string title, string hint, string initial)
    {
        using var dialog = new Form { Text = title, ClientSize = new Size(430, 115), FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Text = initial, Bounds = new Rectangle(12, 35, 406, 28) };
        var ok = Action("Готово", () => { if (!string.IsNullOrWhiteSpace(box.Text)) dialog.DialogResult = DialogResult.OK; });
        ok.Location = new Point(12, 73);
        dialog.Controls.AddRange([new Label { Text = hint, AutoSize = true, Location = new Point(12, 10) }, box, ok]);
        dialog.AcceptButton = ok;
        dialog.ActiveControl = box;
        return dialog.ShowDialog(this) == DialogResult.OK ? box.Text.Trim() : null;
    }

    private readonly Dictionary<string, string> imported = new(StringComparer.Ordinal);

    private async Task LoadCatalog()
    {
        if (versions.SelectedItem is not TeklaVersion version) return;
        tips.SetToolTip(versions, version.Install.Length > 0 ? version.Install : "Укажите папку установки TS");
        var current = ++generation;
        Report($"Читаю команды Tekla {version.Name}…");
        var (results, loaded) = await Task.Run(() => (Catalog.FromInstallation(version), TeklaVisuals.Load(version)));
        if (IsDisposed || generation != current) { loaded.Dispose(); return; }
        ClearMenu();
        visuals.Dispose();
        visuals = loaded;
        catalog.Clear();
        MergeCatalog(results.Commands.Concat(Catalog.ReadCommands(document)).Concat(imported));
        Render();
        Report(visuals.Warning ?? $"Tekla {version.Name}   •   {catalog.Count} команд из {results.FileCount} файлов   •   {version.Install}");
    }

    private void ImportCatalog()
    {
        using var dialog = new OpenFileDialog { Filter = "Каталог XML или список ID (*.xml;*.txt)|*.xml;*.txt", Multiselect = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in dialog.FileNames) TryFile(() =>
        {
            var entries = Path.GetExtension(path).Equals(".xml", StringComparison.OrdinalIgnoreCase)
                ? Catalog.ReadCommands(RibbonFile.Read(path)) : Catalog.ReadList(path);
            foreach (var (id, name) in entries) imported[id] = name;
        });
        MergeCatalog(imported);
        Report($"Импортировано команд  •  {imported.Count}");
    }

    private void MergeCatalog(IEnumerable<KeyValuePair<string, string>> entries)
    {
        foreach (var (id, name) in entries)
            if (!catalog.ContainsKey(id) || name != Catalog.Humanize(id)) catalog[id] = visuals.Caption(id, "FullText", name);
        FilterCatalog();
    }

    private bool MatchesUsage(string id) => (UsageFilter)usageFilter.SelectedIndex switch
    {
        UsageFilter.Missing => !occurrences.ContainsKey(id),
        UsageFilter.Repeated => occurrences.GetValueOrDefault(id) is { Count: > 1 },
        _ => true
    };

    private void FilterCatalog()
    {
        matchCycle = null;
        var selectedId = (commands.SelectedItem as CommandEntry)?.Id;
        var query = search.Text.Trim();
        var entries = catalog.Where(pair => MatchesUsage(pair.Key))
            .Where(pair => pair.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
            || pair.Value.Contains(query, StringComparison.OrdinalIgnoreCase)
            || visuals.Caption(pair.Key, "ShortText", "").Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Value, StringComparer.CurrentCultureIgnoreCase)
            .Select(pair => new CommandEntry(pair.Key, pair.Value)).ToArray();
        commands.BeginUpdate();
        commands.Items.Clear();
        commands.Items.AddRange(entries);
        if (entries.Length > 0)
            commands.SelectedIndex = Math.Max(0, Array.FindIndex(entries, entry => entry.Id == selectedId));
        commands.EndUpdate();
        count.Text = $"Команд  {entries.Length} / {catalog.Count}";
    }
}






