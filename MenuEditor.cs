using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private void NewMenu()
    {
        if (tab == null) { Report("Сначала выберите вкладку."); return; }
        EditMenu(null);
    }

    private static XElement MenuEntry(string id) => new("SimpleButton",
        new XAttribute("Command", id), new XAttribute("Text", "command:FullText"),
        new XAttribute("Icon", "command:ScalableIcon"), new XAttribute("ShowIcon", true),
        new XAttribute("ShowText", true));

    private void EditMenu(XElement? original)
    {
        if (original != null && original.Document != document) return;
        var draft = original == null ? new XElement("DropdownButton",
            new XAttribute("Text", "Мои команды"), new XAttribute("ShowText", true),
            new XAttribute("ShowIcon", false), new XAttribute("Icon", "")) : new XElement(original);
        if (draft.Name == "SimpleButton") draft.Name = "SplitButton";
        var mainId = (string?)draft.Attribute("Command") ?? "";
        var initialTitle = ButtonLabel(draft);
        using var dialog = new Form
        {
            Text = original == null ? "Новая кнопка с меню" : "Изменить меню",
            StartPosition = FormStartPosition.CenterParent, Font = Font, BackColor = Color.White,
            MinimumSize = new Size(880, 510), ClientSize = new Size(990, 560), MinimizeBox = false
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 6 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        foreach (var height in new[] { 42, 32, 36, 0, 78, 43 })
            layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        dialog.Controls.Add(layout);
        var kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        kind.Items.AddRange(["Меню без основной команды", "Кнопка с основной командой и меню"]);
        kind.SelectedIndex = draft.Name == "SplitButton" ? 1 : 0;
        var title = new TextBox { Text = initialTitle, Dock = DockStyle.Fill, PlaceholderText = "Подпись кнопки" };
        title.AccessibleName = "Подпись кнопки";
        layout.Controls.Add(kind, 0, 0);
        layout.Controls.Add(title, 1, 0);
        layout.Controls.Add(Heading("Каталог команд"), 0, 1);
        layout.Controls.Add(Heading("Пункты меню"), 1, 1);
        var filter = new TextBox { PlaceholderText = "Поиск по названию или ID", Dock = DockStyle.Fill };
        var primary = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        layout.Controls.Add(filter, 0, 2);
        layout.Controls.Add(primary, 1, 2);
        var source = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = commands.ItemHeight };
        var entries = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AllowDrop = true,
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = commands.ItemHeight };
        source.DrawItem += DrawCatalogRow;
        int insertion = -1;
        entries.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= entries.Items.Count) return;
            var child = (XElement)entries.Items[e.Index];
            var caption = child.Name == "Separator" ? "──────── Разделитель ────────" : ButtonLabel(child);
            if (child.HasElements) caption += "  ▸";
            DrawCommandRow(e, caption, (string?)child.Attribute("Command") ?? "", ButtonImage(child, false));
            if (e.Index == insertion || insertion == entries.Items.Count && e.Index == insertion - 1)
            {
                var y = e.Index == insertion ? e.Bounds.Top : e.Bounds.Bottom - 3;
                e.Graphics.FillRectangle(Brushes.DodgerBlue, 0, y, e.Bounds.Width, 3);
            }
        };
        layout.Controls.Add(source, 0, 3);
        layout.Controls.Add(entries, 1, 3);
        var sourceActions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var entryActions = new FlowLayoutPanel { Dock = DockStyle.Fill };
        layout.Controls.Add(sourceActions, 0, 4);
        layout.Controls.Add(entryActions, 1, 4);
        const string hint = "Перетащите команду вправо или измените порядок пунктов мышью.";
        var notice = new Label { Dock = DockStyle.Fill, Text = hint, ForeColor = Color.SlateGray, TextAlign = ContentAlignment.MiddleLeft };
        notice.TextChanged += (_, _) => notice.ForeColor = notice.Text == hint ? Color.SlateGray : Color.Firebrick;
        layout.Controls.Add(notice, 0, 5);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        layout.Controls.Add(footer, 1, 5);

        void Filter()
        {
            var query = filter.Text.Trim();
            var matches = catalog.Where(c => c.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                || c.Value.Contains(query, StringComparison.OrdinalIgnoreCase)
                || visuals.Caption(c.Key, "ShortText", "").Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.Value).Select(c => new CommandEntry(c.Key, c.Value)).ToArray();
            source.BeginUpdate();
            source.Items.Clear();
            source.Items.AddRange(matches);
            if (matches.Length > 0) source.SelectedIndex = 0;
            source.EndUpdate();
        }
        void RefreshEntries(int index)
        {
            notice.Text = hint;
            entries.BeginUpdate();
            entries.Items.Clear();
            entries.Items.AddRange(draft.Elements().ToArray());
            if (entries.Items.Count > 0) entries.SelectedIndex = Math.Clamp(index, 0, entries.Items.Count - 1);
            entries.EndUpdate();
        }
        XElement? Selected() => entries.SelectedItem as XElement;
        void InsertEntry(XElement child, int index)
        {
            var before = draft.Elements().ElementAtOrDefault(index);
            var anchor = before ?? draft.Elements().LastOrDefault();
            var rect = anchor == null ? new Rectangle(0, 0, 8, 0) : RibbonFile.Bounds(anchor);
            var height = child.Name == "Separator" ? 1 : 2;
            RibbonFile.Place(child, new Rectangle(rect.X, before == null ? rect.Bottom : rect.Top, rect.Width, height));
            if (before == null) draft.Add(child);
            else
            {
                foreach (var next in draft.Elements())
                {
                    var other = RibbonFile.Bounds(next);
                    if (other.X == rect.X && other.Top >= rect.Top) next.SetAttributeValue("Y", other.Y + height);
                }
                before.AddBeforeSelf(child);
            }
            RefreshEntries(index);
        }
        void Append(XElement child) => InsertEntry(child, entries.Items.Count);
        void AddEntry()
        {
            if (source.SelectedItem is CommandEntry command) Append(MenuEntry(command.Id));
        }
        void MoveTo(int index, int destination)
        {
            if (index < 0 || destination < 0 || destination >= entries.Items.Count || index == destination) return;
            var start = Math.Min(index, destination);
            var range = draft.Elements().Skip(start).Take(Math.Abs(destination - index) + 1).ToList();
            var boxes = range.Select(RibbonFile.Bounds).ToArray();
            if (boxes.Any(b => b.X != boxes[0].X || b.Width != boxes[0].Width))
            {
                notice.Text = "Перемещение доступно внутри одного столбца.";
                return;
            }
            var current = range[index - start];
            var neighbor = range[destination - start];
            current.Remove();
            if (destination > index) neighbor.AddAfterSelf(current);
            else neighbor.AddBeforeSelf(current);
            var top = boxes[0].Top;
            var i = 0;
            foreach (var child in draft.Elements().Skip(start).Take(range.Count))
            {
                if (i > 0) top += Math.Max(0, boxes[i].Top - boxes[i - 1].Bottom);
                child.SetAttributeValue("Y", top);
                top += RibbonFile.Bounds(child).Height;
                i++;
            }
            RefreshEntries(destination);
        }
        void MoveEntry(int delta) => MoveTo(entries.SelectedIndex, entries.SelectedIndex + delta);
        void RemoveEntry()
        {
            var index = entries.SelectedIndex;
            if (Selected() is not { } child) return;
            var bounds = RibbonFile.Bounds(child);
            child.Remove();
            foreach (var next in draft.Elements())
            {
                var other = RibbonFile.Bounds(next);
                if (other.X == bounds.X && other.Width == bounds.Width && other.Top >= bounds.Bottom)
                    next.SetAttributeValue("Y", other.Y - bounds.Height);
            }
            RefreshEntries(index);
        }
        void RenameEntry()
        {
            if (Selected() is not { } child || child.Name == "Separator") return;
            if (Ask("Подпись пункта", "Текст на кнопке", ButtonLabel(child)) is not { } text) return;
            child.SetAttributeValue("Text", text);
            child.SetAttributeValue("ShowText", true);
            RefreshEntries(entries.SelectedIndex);
        }
        void ReplaceEntry()
        {
            if (source.SelectedItem is not CommandEntry command || Selected() is not { } child) return;
            if (child.Name != "SimpleButton") { notice.Text = "Выберите обычную команду в правом списке."; return; }
            child.SetAttributeValue("Command", command.Id);
            child.SetAttributeValue("Text", "command:FullText");
            child.SetAttributeValue("Icon", "command:ScalableIcon");
            RefreshEntries(entries.SelectedIndex);
        }
        void UpdatePrimary()
        {
            primary.Text = kind.SelectedIndex == 0 ? "Порядок сверху вниз" :
                mainId == "" ? "Выберите основную команду слева" : "Основная команда — " + catalog.GetValueOrDefault(mainId, mainId);
        }
        void SetPrimary()
        {
            if (source.SelectedItem is not CommandEntry command) return;
            mainId = command.Id;
            kind.SelectedIndex = 1;
            UpdatePrimary();
        }
        void Accept()
        {
            if (!draft.Elements().Any(e => e.Name != "Separator")) { notice.Text = "Добавьте хотя бы одну команду."; return; }
            var split = kind.SelectedIndex == 1;
            if (split && mainId == "") { notice.Text = "Выберите команду слева и нажмите «Сделать основной»."; return; }
            if (string.IsNullOrWhiteSpace(title.Text)) { notice.Text = "Введите подпись кнопки справа вверху."; return; }
            draft.Name = split ? "SplitButton" : "DropdownButton";
            draft.SetAttributeValue("Command", split ? mainId : null);
            if (split && original?.Name != "SplitButton" && original?.Name != "SimpleButton")
            {
                draft.SetAttributeValue("Icon", "command:ScalableIcon");
                draft.SetAttributeValue("ShowIcon", true);
            }
            if (!split && ((string?)draft.Attribute("Icon"))?.StartsWith("command:") == true)
            {
                draft.SetAttributeValue("Icon", "");
                draft.SetAttributeValue("ShowIcon", false);
            }
            if (title.Text != initialTitle || !split && original?.Name != "DropdownButton")
            {
                draft.SetAttributeValue("Text", title.Text.Trim());
                draft.SetAttributeValue("ShowText", true);
            }
            dialog.DialogResult = DialogResult.OK;
        }
        const string moveFormat = "RibbonEditor.MenuIndex";
        using var rowTips = new ToolTip { InitialDelay = 450, ReshowDelay = 100 };
        void SetInsertion(int index)
        {
            if (index == insertion) return;
            insertion = index;
            entries.Invalidate();
        }
        void EnableDrag(ListBox list)
        {
            var origin = Point.Empty;
            var pressed = -1;
            object? hovered = null;
            list.MouseLeave += (_, _) => hovered = null;
            list.MouseDown += (_, e) =>
            {
                origin = e.Location;
                pressed = e.Button == MouseButtons.Left && e.Clicks == 1 ? list.IndexFromPoint(origin) : -1;
            };
            list.MouseUp += (_, _) => pressed = -1;
            list.MouseMove += (_, e) =>
            {
                if (e.Button == MouseButtons.None)
                {
                    var row = list.IndexFromPoint(e.Location);
                    var value = row < 0 ? null : list.Items[row];
                    if (ReferenceEquals(value, hovered)) return;
                    hovered = value;
                    rowTips.SetToolTip(list, value switch
                    {
                        CommandEntry entry => entry.Name + Environment.NewLine + entry.Id,
                        XElement button when button.Name != "Separator" =>
                            (ButtonLabel(button) + Environment.NewLine + (string?)button.Attribute("Command")).Trim(),
                        _ => ""
                    });
                    return;
                }
                if (pressed < 0 || pressed >= list.Items.Count || e.Button != MouseButtons.Left) return;
                var threshold = SystemInformation.DragSize;
                if (Math.Abs(e.X - origin.X) < threshold.Width / 2 && Math.Abs(e.Y - origin.Y) < threshold.Height / 2) return;
                var index = pressed;
                pressed = -1;
                rowTips.Hide(list);
                list.SelectedIndex = index;
                try
                {
                    if (list == source && source.Items[index] is CommandEntry command)
                        list.DoDragDrop(new DataObject(CommandDrag, command.Id), DragDropEffects.Copy);
                    else if (list == entries)
                        list.DoDragDrop(new DataObject(moveFormat, index.ToString()), DragDropEffects.Move);
                }
                finally { SetInsertion(-1); }
            };
        }
        int DropSlot(Point point)
        {
            var hit = entries.IndexFromPoint(point);
            if (hit < 0) return entries.Items.Count;
            var bounds = entries.GetItemRectangle(hit);
            return point.Y < bounds.Top + bounds.Height / 2 ? hit : hit + 1;
        }
        long nextScroll = 0;
        void DragOverEntries(object? sender, DragEventArgs e)
        {
            e.Effect = e.Data?.GetDataPresent(CommandDrag) == true ? DragDropEffects.Copy :
                e.Data?.GetDataPresent(moveFormat) == true ? DragDropEffects.Move : DragDropEffects.None;
            if (e.Effect == DragDropEffects.None) return;
            var point = entries.PointToClient(new Point(e.X, e.Y));
            if (entries.Items.Count > 0 && Environment.TickCount64 >= nextScroll)
            {
                var step = point.Y < 14 ? -1 : point.Y > entries.ClientSize.Height - 14 ? 1 : 0;
                if (step != 0)
                {
                    entries.TopIndex = Math.Clamp(entries.TopIndex + step, 0, entries.Items.Count - 1);
                    nextScroll = Environment.TickCount64 + 120;
                }
            }
            SetInsertion(DropSlot(point));
        }
        EnableDrag(source);
        EnableDrag(entries);
        entries.DragEnter += DragOverEntries;
        entries.DragOver += DragOverEntries;
        entries.DragLeave += (_, _) => SetInsertion(-1);
        entries.DragDrop += (_, e) =>
        {
            var slot = DropSlot(entries.PointToClient(new Point(e.X, e.Y)));
            SetInsertion(-1);
            if (e.Data?.GetData(CommandDrag) is string id && catalog.ContainsKey(id))
                InsertEntry(MenuEntry(id), slot);
            else if (e.Data?.GetData(moveFormat) is string value && int.TryParse(value, out int from)
                && from >= 0 && from < entries.Items.Count)
                MoveTo(from, slot > from ? slot - 1 : slot);
        };
        filter.TextChanged += (_, _) => Filter();
        kind.SelectedIndexChanged += (_, _) => UpdatePrimary();
        source.DoubleClick += (_, _) => AddEntry();
        entries.DoubleClick += (_, _) => RenameEntry();
        sourceActions.Controls.AddRange([Action("Добавить →", AddEntry), Action("Заменить пункт", ReplaceEntry),
            Action("Сделать основной", SetPrimary), Action("+ Разделитель", () => Append(new XElement("Separator",
                new XAttribute("Orientation", "Horizontal"), new XAttribute("Thickness", 1))))]);
        entryActions.Controls.AddRange([Action("↑", () => MoveEntry(-1)), Action("↓", () => MoveEntry(1)),
            Action("Переименовать", RenameEntry), Action("Удалить", RemoveEntry),
            Action("Выбрать значок…", () =>
            {
                if (Selected() is { } child && child.Name != "Separator" && ChooseIcon(child))
                    RefreshEntries(entries.SelectedIndex);
            })]);
        var cancel = Action("Отмена", () => dialog.DialogResult = DialogResult.Cancel);
        dialog.CancelButton = cancel;
        footer.Controls.AddRange([cancel, Action("Готово", Accept)]);
        Filter();
        UpdatePrimary();
        RefreshEntries(0);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (original == null) Insert(draft, 3, 4, null);
        else
        {
            tab = original.Parent;
            original.ReplaceWith(draft);
            item = draft;
            MarkChanged();
        }
    }
}
