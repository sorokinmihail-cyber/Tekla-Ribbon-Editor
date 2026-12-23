using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private string LocationLabel(CommandMatch match)
    {
        var (button, entry) = match;
        var section = button.Parent!;
        var path = new List<string> { TabLabel(section) };
        foreach (var node in entry.AncestorsAndSelf().TakeWhile(n => n != section).Reverse())
        {
            var caption = ButtonLabel(node);
            if (node != button) caption = $"{node.ElementsBeforeSelf().Count() + 1}. {caption}";
            path.Add(caption);
        }
        var box = RibbonFile.Bounds(button);
        return $"{string.Join("  →  ", path)}     (X {box.X}, Y {box.Y})";
    }

    private void ShowLocations(CommandEntry command, Point position)
    {
        if (menu.Visible) menu.Close();
        if (locationsMenu.Visible) locationsMenu.Close();
        while (locationsMenu.Items.Count > 0) locationsMenu.Items[0].Dispose();
        var matches = LocationsFor(command.Id);
        var title = matches.Length == 0 ? "Команды нет на ленте" : $"На ленте   •   {matches.Length}";
        locationsMenu.Items.Add(new ToolStripMenuItem(title) { Enabled = false });
        for (int index = 0; index < matches.Length; index++)
        {
            var match = matches[index];
            var cycle = new MatchCycle(command.Id, matches, index);
            var label = LocationLabel(match);
            var row = new ToolStripMenuItem($"{index + 1}.   {label.Replace("&", "&&")}")
                { Padding = new Padding(4, 5, 4, 5) };
            row.DropDownItems.Add("Перейти к кнопке", null, (_, _) =>
                BeginInvoke(() => GoToLocation(command, cycle)));
            row.DropDownItems.Add("Удалить с ленты…", null, (_, _) =>
                BeginInvoke(() => ConfirmRemoval(command, match, label)));
            row.DropDownItems.Add("Оставить только здесь", null, (_, _) =>
                BeginInvoke(() => ConfirmKeepOnly(command, match))).Enabled = matches.Length > 1;
            locationsMenu.Items.Add(row);
        }
        locationsMenu.Show(position);
    }

    private void ConfirmKeepOnly(CommandEntry command, CommandMatch keep)
    {
        if (keep.Entry.Document != document || !occurrences.TryGetValue(command.Id, out var matches)
            || matches.Count < 2 || !matches.Contains(keep)) return;
        var message = $"Оставить команду «{command.Name}» только в этом месте?\n\n{LocationLabel(keep)}" +
            $"\n\nДругих вхождений к удалению — {matches.Count - 1}. Пустые меню будут удалены.";
        if (MessageBox.Show(this, message, "Оставить только здесь", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            KeepOnly(keep);
    }

    private void KeepOnly(CommandMatch keep)
    {
        var id = (string?)keep.Entry.Attribute("Command");
        if (id == null || !occurrences.TryGetValue(id, out var matches) || !matches.Contains(keep) || matches.Count < 2)
            return;

        // Match by XML node: deleting earlier siblings changes the remaining menu positions.
        foreach (var match in matches)
            if (match.Entry != keep.Entry) RemoveEntryAndEmptyMenus(match, keep.Entry);

        tab = keep.Button.Parent;
        item = keep.Button;
        MarkChanged($"Удалить дубликаты «{catalog.GetValueOrDefault(id, id)}»");
        RevealLocation(keep);
        Report($"Удалено вхождений — {matches.Count - 1}. Осталось одно — {LocationLabel(keep)}");
    }

    private void ConfirmRemoval(CommandEntry command, CommandMatch match, string label)
    {
        if (match.Entry.Document != document) return;
        var message = $"Удалить команду «{command.Name}» из выбранного места?\n\n{label}";
        if (match.Button.HasElements)
        {
            if ((string?)match.Button.Attribute("Command") == command.Id)
                message += "\n\nКоманда назначена также основной кнопке. Остальные пункты сохранятся в меню.";
            message += "\nПустые меню будут удалены.";
        }
        if (MessageBox.Show(this, message, "Удаление с ленты", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            RemoveLocation(match);
    }

    private static void RemoveMenuChild(XElement child)
    {
        var parent = child.Parent!;
        var bounds = RibbonFile.Bounds(child);
        child.Remove();
        foreach (var next in parent.Elements().Where(RibbonFile.IsItem))
        {
            var other = RibbonFile.Bounds(next);
            if (other.X == bounds.X && other.Width == bounds.Width && other.Top >= bounds.Bottom)
                next.SetAttributeValue("Y", other.Y - bounds.Height);
        }
    }

    private void RemoveLocation(CommandMatch match)
    {
        if (match.Entry.Document != document) return;
        var id = (string)match.Entry.Attribute("Command")!;
        RemoveEntryAndEmptyMenus(match);
        if (item?.Document != document) item = null;
        MarkChanged($"Удалить команду «{catalog.GetValueOrDefault(id, id)}»");
        var remaining = occurrences.GetValueOrDefault(id)?.Count ?? 0;
        Report($"Команда удалена из выбранного места. Осталось на ленте — {remaining}");
    }

    private void RemoveEntryAndEmptyMenus(CommandMatch match, XElement? keep = null)
    {
        var (button, entry) = match;
        if (entry.Document != document) return;
        var id = (string)entry.Attribute("Command")!;
        var section = button.Parent!;
        var current = entry;
        while (current != section)
        {
            var parent = current.Parent!;
            var hasChildren = current.Elements().Any(e => e.Name != "Separator");
            var primary = (string?)current.Attribute("Command");
            if (current != keep && primary == id &&
                (current == entry || !current.Descendants().Any(e => (string?)e.Attribute("Command") == id)))
            {
                var caption = ButtonLabel(current);
                current.SetAttributeValue("Command", null);
                if (hasChildren)
                {
                    current.Name = "DropdownButton";
                    current.SetAttributeValue("Text", caption);
                    current.SetAttributeValue("ShowText", true);
                    if (((string?)current.Attribute("Icon"))?.StartsWith("command:") == true)
                    {
                        current.SetAttributeValue("Icon", null);
                        current.SetAttributeValue("ShowIcon", false);
                    }
                }
            }
            if (!hasChildren)
            {
                if (current.Attribute("Command") != null)
                {
                    current.Elements("Separator").Remove();
                    current.Name = "SimpleButton";
                }
                else if (parent == section) current.Remove();
                else RemoveMenuChild(current);
            }
            current = parent;
        }
    }
}
